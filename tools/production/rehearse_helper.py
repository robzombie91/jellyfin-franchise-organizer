"""Support for rehearse.sh: prepares the disposable instance and compares its state. Never used on production."""
import json, os, sys, time, urllib.parse
import importlib.util

here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(here, "..", "..", "research", "phase0"))
os.environ["JF"] = os.environ["JFU_URL"]
import jf

jf.TOKEN_FILE = os.path.join(os.environ["JFU_OUT"], "admin-token")
spec = importlib.util.spec_from_file_location("jfu_api", os.path.join(here, "jfu-api.py"))
api = importlib.util.module_from_spec(spec)
spec.loader.exec_module(api)


def setup():
    jf.setup()
    prod_like = os.environ.get("JFU_PROD_LIKE") == "1"
    # JFU_PROD_LIKE=1 mirrors the production preflight: the series library has the NFO saver on with
    # SaveLocalMetadata off and real-time monitoring on, and there is no Collections library yet.
    libraries = (("Anime", "tvshows", "/media/tv", ["Nfo"], False, True), ("Movies", "movies", "/media/movies", [], False, True)) if prod_like \
        else (("Shows", "tvshows", "/media/tv", ["Nfo"], True, False), ("Movies", "movies", "/media/movies", ["Nfo"], True, False))
    for name, kind, path, savers, local, realtime in libraries:
        # Otherwise the worst case: Jellyfin allowed to write NFO files beside the media.
        options = {"LibraryOptions": {"PathInfos": [{"Path": path}], "EnableRealtimeMonitor": realtime, "MetadataSavers": savers,
                                      "SaveLocalMetadata": local, "EnableChapterImageExtraction": False,
                                      "ExtractTrickplayImagesDuringLibraryScan": False}}
        jf.call("POST", f"/Library/VirtualFolders?name={name}&collectionType={kind}&refreshLibrary=false", options)
    jf.call("POST", "/Library/Refresh")
    jf.wait_scan()
    jf.call("POST", "/Auth/Keys?app=rehearsal")
    key = jf.call("GET", "/Auth/Keys")[0]["Items"][0]["AccessToken"]
    with open(os.environ["JFU_KEY_FILE"], "w") as f:
        f.write(key)
    user = jf.call("GET", "/Users")[0][0]["Id"]
    config = jf.call("GET", "/System/Configuration/xbmcmetadata")[0]
    jf.call("POST", "/System/Configuration/xbmcmetadata", {**config, "UserId": user})

    # Watch history and a pre-existing collection, as a real server has.
    series = jf.call("GET", "/Items?Recursive=true&IncludeItemTypes=Series")[0]["Items"]
    for s in series:
        episodes = jf.call("GET", f"/Items?Recursive=true&IncludeItemTypes=Episode&ParentId={s['Id']}&Limit=3")[0]["Items"]
        jf.call("POST", f"/UserPlayedItems/{episodes[0]['Id']}")
        jf.call("POST", f"/UserItems/{episodes[1]['Id']}/UserData", {"PlaybackPositionTicks": 10_000_000})
    saga = next(s["Id"] for s in series if s["Name"] == "Saga One")
    if not prod_like:
        box = jf.call("POST", "/Collections?" + urllib.parse.urlencode({"name": "Dragon Ball"}))[0]["Id"]
        for _ in range(5):
            jf.wait_scan()
            jf.call("POST", f"/Collections/{box}/Items?ids={saga}")
            time.sleep(5)
            if jf.call("GET", f"/Items?ParentId={box}")[0]["Items"]:
                break

    # Positive control: the saver really does write NFO files here.
    episode = jf.call("GET", f"/Items?Recursive=true&IncludeItemTypes=Episode&ParentId={saga}&Limit=1&Fields=Path")[0]["Items"][0]
    nfo = os.environ["JFU_R"] + episode["Path"].rsplit(".", 1)[0] + ".nfo"
    before = open(nfo, "rb").read()
    item = jf.call("GET", f"/Items/{episode['Id']}?userId={user}")[0]
    jf.call("POST", f"/Items/{episode['Id']}", {**item, "Taglines": ["saver control"]})
    time.sleep(10)
    if open(nfo, "rb").read() == before:
        raise SystemExit("positive control failed: the NFO saver did not write")
    print("PASS rehearsal positive control: the NFO saver writes to media here")
    time.sleep(20)
    jf.wait_scan()
    if prod_like:
        # A long-running server has been scanned many times; let this library settle the same way, so that the
        # scan caused by the first collection is judged against a settled library.
        for _ in range(3):
            jf.call("POST", "/Library/Refresh")
            jf.wait_scan()
            time.sleep(15)


def wait():
    jf.wait_up()
    time.sleep(10)
    jf.wait_scan()


def same_as_baseline():
    """Items, watch states, playback sources and collections equal the pre-install baseline; plugin absent."""
    wait()
    base = api.load("baseline-preinstall.json")
    now = api.snapshot(base["seriesIds"])
    problems = []
    for key in ("media", "playback", "collections", "counts", "visible"):
        problems += api.differences(key, base[key], now[key])
    for user, states in base["userData"].items():
        problems += api.differences("watch state", states, now["userData"].get(user, {}))
    if any(p[0] == "Franchise Organizer" for p in api.plugins()):
        problems.append("plugin still loaded")
    print("\n".join(problems[:30]) or "identical to the pre-install baseline")
    sys.exit(1 if problems else 0)


{"setup": setup, "wait": wait, "same-as-baseline": same_as_baseline}[sys.argv[1]]()

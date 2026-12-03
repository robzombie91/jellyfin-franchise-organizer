"""Support for rehearse_0312.sh (0.3.1.1 -> 0.3.2.0 on a disposable instance; never used on production)."""
import importlib.util, json, os, sys, time, urllib.request, urllib.error

here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(here, "..", "..", "research", "phase0"))
os.environ["JF"] = os.environ["JFU_URL"]
import jf

jf.TOKEN_FILE = os.path.join(os.environ["JFU_OUT"], "admin-token")
spec = importlib.util.spec_from_file_location("jfu_api", os.path.join(here, "jfu-api.py"))
api = importlib.util.module_from_spec(spec)
spec.loader.exec_module(api)
ADMIN, WEB = api.ADMIN, "/FranchiseOrganizer"
fails = 0


def check(name, ok, detail=""):
    global fails
    fails += not ok
    print(("PASS " if ok else "FAIL ") + "upgrade-rehearsal " + name, "" if ok else detail)


d = lambda x: str(x).replace("-", "").lower()
folders = lambda: {v["Name"]: d(v["ItemId"]) for v in jf.call("GET", "/Library/VirtualFolders")[0]}
f1 = lambda: load()["Franchise"]["Id"]
load = lambda: api.load("created.json")


def session(name, libs):
    users = jf.call("GET", "/Users")[0]
    user = next((u for u in users if u["Name"] == name), None) or jf.call("POST", "/Users/New", {"Name": name, "Password": name})[0]
    jf.call("POST", f"/Users/{user['Id']}/Policy", {**user["Policy"], "EnableAllFolders": False, "EnabledFolders": libs})
    req = urllib.request.Request(jf.BASE + "/Users/AuthenticateByName", method="POST", data=json.dumps({"Username": name, "Pw": name}).encode(),
                                 headers={"Authorization": jf.AUTH, "Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=30) as r:
        return json.load(r)["AccessToken"]


def entries(token):
    req = urllib.request.Request(jf.BASE + WEB + "/LibraryEntries", headers={"Authorization": jf.AUTH + f', Token="{token}"'})
    with urllib.request.urlopen(req, timeout=30) as r:
        return {d(e["FranchiseId"]): e for e in json.load(r)["Franchises"]}


def add_franchise():
    """The second franchise: every series the first one does not hold, so two franchises with different sizes exist."""
    base = api.load("baseline.json")["seriesIds"]
    rest = [s["Id"] for s in api.items(IncludeItemTypes="Series", Recursive="true") if s["Id"] not in base]
    assert rest, "no series left for a second franchise"
    out = api.request("POST", ADMIN + "/Franchises", {"Name": "Second Franchise", "SeriesIds": rest})
    api.save("second.json", out)
    print("second franchise", out["Franchise"]["Id"], len(rest), "series")


def legacy_settings():
    """Non-default legacy settings on the FIRST franchise (hiding, description); the second stays at the defaults."""
    api.request("PUT", f"{ADMIN}/Franchises/{f1()}/Presentation", {"ShowInLibrary": True, "HideOriginals": True, "Description": "Pre-upgrade description (kept)"})


def explicit():
    """After the upgrade: choose Movies (a library that holds none of the members) as the display library of the first franchise."""
    movies = folders()["Movies"]
    r = api.request("PUT", f"{ADMIN}/Franchises/{f1()}/Presentation", {"ShowInLibrary": True, "HideOriginals": True, "DisplayLibraryIds": [movies]})
    check("explicit choice stored (Movies), hiding and description kept", [d(i) for i in r["DisplayLibraryIds"]] == [movies] and r["HideOriginals"] is True and r.get("Description") == "Pre-upgrade description (kept)", r)


def expect_explicit():
    movies, anime = folders()["Movies"], folders()["Anime"]
    p = api.presentation_of(f1())
    check("the explicit display library is still chosen", p["DisplayLibraryIds"] == [movies] and p["HideOriginals"] is True, p)
    second = load_second()
    check("the second franchise is still automatic (nothing chosen for it)", api.presentation_of(second)["DisplayLibraryIds"] == [])
    e = entries(jf.token())
    mine = e.get(d(f1()))
    members = set(d(s["ItemId"]) for s in api.get(f"{ADMIN}/Franchises/{f1()}")["Sources"])
    check("admin: the card is in Movies only, originals in Anime are hidden (cross-library hiding)", mine and sorted(d(i) for i in mine["LibraryIds"]) == [movies] and mine["HideOriginals"] and members <= {d(i) for i in mine["MemberIds"]}, mine)
    auto = e.get(d(second))
    check("the automatic franchise still shows in Anime (where its members are)", auto and anime in [d(i) for i in auto["LibraryIds"]], auto)


def load_second():
    return api.load("second.json")["Franchise"]["Id"]


def restricted():
    anime, movies = folders()["Anime"], folders()["Movies"]
    only_anime = entries(session("animeonly", [anime]))
    check("Anime-only user: no card and NO hiding for a franchise placed in a library they cannot open", d(f1()) not in only_anime, only_anime.get(d(f1())))
    check("Anime-only user: the automatic franchise is still there", d(load_second()) in only_anime)
    both = entries(session("bothlibs", [anime, movies]))
    check("user with both libraries: the card and the hiding", d(f1()) in both and both[d(f1())]["HideOriginals"])
    movies_only = entries(session("moviesonly", [movies]))
    check("Movies-only user (sees none of the members): no card, nothing hidden (LibraryEntries.cs:95)", d(f1()) not in movies_only and d(load_second()) not in movies_only, movies_only)


def native():
    """The native collections stay what they were: same members, reachable, original IDs play."""
    for fid in (f1(), load_second()):
        detail = api.get(f"{ADMIN}/Franchises/{fid}")
        members = api.items(ParentId=detail["CollectionId"])
        src = {s["ItemId"] for s in detail["Sources"]}
        check(f"native collection of {detail['Name']} lists its members and they are the original items", bool(members) and {m["Id"] for m in members} == src, [m["Name"] for m in members])
        eps = api.items(ParentId=members[0]["Id"], Recursive="true", IncludeItemTypes="Episode", Limit="1")
        if eps:
            info = jf.call("POST", f"/Items/{eps[0]['Id']}/PlaybackInfo", {})[0]
            check("playback info of an original episode is served (original ID)", bool(info.get("MediaSources")))


def failopen_corrupt():
    path = os.environ["JFU_R"] + "/config/plugins/configurations/FranchiseOrganizer/settings.json"
    open(path, "w").write("{ this is not json")


def failopen_check():
    e = entries(jf.token())
    mine = e.get(d(f1()))
    check("unreadable settings.json: the server still answers; nothing is hidden (fail open)", mine is None or (not mine["HideOriginals"] and not mine["MemberIds"]), mine)


def wait():
    jf.wait_up(); time.sleep(10); jf.wait_scan()


{"add-franchise": add_franchise, "legacy-settings": legacy_settings, "explicit": explicit, "expect-explicit": expect_explicit, "restricted": restricted,
 "native": native, "failopen-corrupt": failopen_corrupt, "failopen-check": failopen_check, "wait": wait}[sys.argv[1]]()
sys.exit(1 if fails else 0)

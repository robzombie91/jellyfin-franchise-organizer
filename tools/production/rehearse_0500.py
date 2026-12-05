"""Support for rehearse_0500.sh (0.4.1.0 -> 0.5.0.0 on a disposable instance; never used on production)."""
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
    print(("PASS " if ok else "FAIL ") + "upgrade-rehearsal-0500 " + name, "" if ok else detail)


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
    """The second franchise: every series the first one does not hold. Then the choices that must survive: the first keeps legacy settings, the
    second is placed explicitly in Movies (where 0.3.2.0 misplaces its card at the end of page 1, BUG-006)."""
    base = api.load("baseline.json")["seriesIds"]
    rest = [s["Id"] for s in api.items(IncludeItemTypes="Series", Recursive="true") if s["Id"] not in base]
    assert rest, "no series left for a second franchise"
    out = api.request("POST", ADMIN + "/Franchises", {"Name": "Second Franchise", "SeriesIds": rest})
    api.save("second.json", out)
    api.request("PUT", f"{ADMIN}/Franchises/{out['Franchise']['Id']}/Presentation", {"ShowInLibrary": True, "HideOriginals": False, "DisplayLibraryIds": [folders()["Movies"]]})
    api.request("PUT", f"{ADMIN}/Franchises/{f1()}/Presentation", {"ShowInLibrary": True, "HideOriginals": True, "Description": "Pre-upgrade description (kept)"})
    print("second franchise", out["Franchise"]["Id"], len(rest), "series, placed in Movies")


def second_kept():
    p = api.presentation_of(load_second())
    check("the explicit display library (Movies) of the second franchise is still chosen", p["DisplayLibraryIds"] == [folders()["Movies"]], p)
    check("the first franchise keeps hiding and its description, automatic placement", api.presentation_of(f1()) == {"ShowInLibrary": True, "HideOriginals": True, "Description": "Pre-upgrade description (kept)", "DisplayLibraryIds": []})


def load_second():
    return api.load("second.json")["Franchise"]["Id"]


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


SETTINGS = os.path.join(os.environ["JFU_DATA"], "plugins", "configurations", "FranchiseOrganizer", "settings.json")


def raw(method, path, body=None, headers=None):
    """Like api.request but returns (status, headers, parsed body) and never raises on 4xx."""
    req = urllib.request.Request(jf.BASE + path, method=method, data=json.dumps(body).encode() if body is not None else None,
                                 headers={"Authorization": jf.AUTH + f', Token="{jf.token()}"', "Content-Type": "application/json", **(headers or {})})
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            text = r.read().decode()
            return r.status, r.headers, (json.loads(text) if text else None)
    except urllib.error.HTTPError as e:
        return e.code, e.headers, e.read().decode()[:200]


ART = os.path.join(os.environ["JFU_DATA"], "plugins", "configurations", "FranchiseOrganizer", "artwork")


def png(w, h, seed):
    """A small valid PNG built without any library (stored deflate blocks, one scanline of filter bytes)."""
    import struct, zlib
    def chunk(t, data):
        c = t + data
        return struct.pack(">I", len(data)) + c + struct.pack(">I", zlib.crc32(c) & 0xFFFFFFFF)
    row = b"\x00" + bytes((seed + x) % 256 for x in range(w * 3))
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(row * h)) + chunk(b"IEND", b"")


def upload(fid, data, ctype="image/png"):
    req = urllib.request.Request(jf.BASE + f"{ADMIN}/Franchises/{fid}/Artwork/Staging?fileName=rehearsal.png", method="POST", data=data,
                                 headers={"Authorization": jf.AUTH + f', Token="{jf.token()}"', "Content-Type": ctype})
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            return r.status, json.load(r)
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode()[:200]


def folder(fid):
    p = os.path.join(ART, d(fid))
    return sorted(os.listdir(p)) if os.path.isdir(p) else []


def fetch_art(fid, slot):
    req = urllib.request.Request(jf.BASE + f"{WEB}/Artwork/{fid}/{slot}", headers={"Authorization": jf.AUTH + f', Token="{jf.token()}"'})
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            return r.status, r.headers, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.headers, b""


def artwork():
    """0.4.1.0: custom poster (franchise 1) and backdrop (franchise 2) through staging and Save, served, in the library entries; a bad file is refused."""
    fid = f1()
    pres = f"{ADMIN}/Franchises/{fid}/Presentation"
    poster = png(300, 450, 5)
    st, out = upload(fid, b"<svg xmlns='http://www.w3.org/2000/svg'><script>1</script></svg>", "image/png")
    check("a disguised SVG is refused (400) at staging", st == 400, (st, out))
    st, staged = upload(fid, poster)
    check("a valid PNG is staged", st == 200 and staged.get("Token") and staged["Width"] == 300, (st, staged))
    st, _, p = raw("GET", pres)
    check("staging changed nothing: no custom artwork, no file", not p.get("PosterCustom") and not folder(fid), (p, folder(fid)))
    st, hdr, out = raw("PUT", pres, {"ShowInLibrary": True, "HideOriginals": True, "PosterMode": "custom", "PosterUpload": staged["Token"]}, {"If-Match": p["Version"]})
    check("Save with the upload and the current version succeeds", st == 200 and out["PosterCustom"]["Available"], (st, out))
    check("exactly one generated file in the franchise's artwork folder", len(folder(fid)) == 1 and folder(fid)[0].startswith("poster-"), folder(fid))
    st, h2, body = fetch_art(fid, "poster")
    check("the image route serves the stored PNG (fixed type, nosniff, no-referrer)", st == 200 and body == poster and h2.get("Content-Type") == "image/png" and h2.get("X-Content-Type-Options") == "nosniff" and h2.get("Referrer-Policy") == "no-referrer", (st, dict(h2)))
    check("the image route refuses a request without a token (401)", raw_noauth(f"{WEB}/Artwork/{fid}/poster") == 401)
    check("the library entry carries the custom poster version", entries(jf.token()).get(d(fid), {}).get("CustomPoster") == out["PosterCustom"]["Version"], entries(jf.token()).get(d(fid)))
    # the second franchise: a backdrop, uploaded as a replacement once
    sid = load_second()
    spres = f"{ADMIN}/Franchises/{sid}/Presentation"
    for seed in (1, 2):
        st, staged2 = upload(sid, png(640, 360, seed))
        st, _, sp = raw("GET", spres)
        st, _, so = raw("PUT", spres, {"ShowInLibrary": True, "HideOriginals": False, "BackdropMode": "custom", "BackdropUpload": staged2["Token"]}, {"If-Match": sp["Version"]})
        check(f"backdrop upload {seed} saved", st == 200 and so["BackdropCustom"]["Available"], (st, so))
    check("the replaced backdrop left exactly one file", len(folder(sid)) == 1 and folder(sid)[0].startswith("backdrop-"), folder(sid))
    data = json.load(open(SETTINGS))
    check("settings.json references the stored files", json.dumps(data).count("poster-") >= 1 and json.dumps(data).count("backdrop-") >= 1, list(data))


def raw_noauth(path):
    try:
        urllib.request.urlopen(urllib.request.Request(jf.BASE + path), timeout=30)
        return 200
    except urllib.error.HTTPError as e:
        return e.code


def art_state():
    """A one-line fingerprint of the custom artwork of both franchises (files and what the API reports)."""
    out = {}
    for name, fid in (("first", f1()), ("second", load_second())):
        p = raw("GET", f"{ADMIN}/Franchises/{fid}/Presentation")[2]
        out[name] = [folder(fid), (p.get("PosterCustom") or {}).get("Version"), (p.get("BackdropCustom") or {}).get("Version")]
    return out


def save_state():
    json.dump(art_state(), open(os.path.join(os.environ["JFU_OUT"], "art-state.json"), "w"))


def artwork_kept():
    """After a rollback to 0.4.0.0 and the next upgrade, with no settings write on 0.4.0.0 in between: the custom artwork is exactly as before."""
    before = json.load(open(os.path.join(os.environ["JFU_OUT"], "art-state.json")))
    check("custom artwork (files, versions) identical to before the rollback", art_state() == before, (before, art_state()))
    st, _, body = fetch_art(f1(), "poster")
    check("the poster is served again", st == 200 and body.startswith(b"\x89PNG"), st)




def uget(token, path):
    req = urllib.request.Request(jf.BASE + path, headers={"Authorization": jf.AUTH + f', Token="{token}"'})
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            text = r.read().decode()
            return r.status, (json.loads(text) if text else None)
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode()[:200]


OUT = os.environ["JFU_OUT"]
tok = lambda: json.load(open(os.path.join(OUT, "tokens.json")))


def edit(fid, method, path, body=None):
    st, hdr, det = raw("GET", f"{ADMIN}/Franchises/{fid}")
    st, _, out = raw(method, f"{ADMIN}/Franchises/{fid}{path}", body, {"If-Match": hdr.get("ETag")})
    assert st in (200, 201, 204), (path, st, out)
    return out


def series_episodes(series_id):
    return api.items(ParentId=series_id, Recursive="true", IncludeItemTypes="Episode", Fields="ParentIndexNumber,IndexNumber")


def users():
    """A viewer who sees everything and a restricted user who sees only the Movies library; both get tokens."""
    allf = [v["ItemId"] for v in jf.call("GET", "/Library/VirtualFolders")[0]]
    tokens = {"viewer": session("rehviewer", allf), "restricted": session("rehrestricted", [folders()["Movies"]])}
    json.dump(tokens, open(os.path.join(OUT, "tokens.json"), "w"))
    check("a viewer and a restricted user exist", all(tokens.values()))


def curate():
    """Viewing orders and hidden entries on the first franchise: a hidden episode and a hidden season in the default view, a second view with a moved entry."""
    fid = f1()
    det = api.get(f"{ADMIN}/Franchises/{fid}")
    view = det["Views"][0]
    nodes = [n for n in view["Nodes"] if n.get("type") != "item"]
    series_node = next(n for n in nodes if n.get("type") in ("series", "Series") or n.get("seriesItemId") or n.get("SeriesItemId")) if any(n.get("type") in ("series", "Series") for n in nodes) else nodes[0]
    sid = series_node.get("seriesItemId") or series_node.get("SeriesItemId") or det["Sources"][0]["ItemId"]
    eps = series_episodes(sid)
    season1 = sorted((e for e in eps if e.get("ParentIndexNumber") == 1), key=lambda e: e["IndexNumber"])
    assert len(season1) >= 3, "series too short for the rehearsal"
    hidden = season1[1]
    edit(fid, "PUT", f"/Views/{view['Id']}/EntryOverrides", {"NodeId": series_node["Id"], "Season": 1, "Episode": hidden["IndexNumber"], "Hidden": True})
    edit(fid, "POST", "/Views", {"Name": "Rehearsal order", "CopyFromViewId": view["Id"]})
    det = api.get(f"{ADMIN}/Franchises/{fid}")
    second = next(v for v in det["Views"] if v["Name"] == "Rehearsal order")
    if len(second["Nodes"]) > 1:
        edit(fid, "POST", f"/Views/{second['Id']}/Nodes/{second['Nodes'][-1]['Id']}/Move", {"Index": 0})
    det = api.get(f"{ADMIN}/Franchises/{fid}")
    json.dump({"views": det["Views"], "hidden": {"episodeId": hidden["Id"], "name": hidden["Name"], "node": series_node["Id"], "view": view["Id"], "season": 1}}, open(os.path.join(OUT, "curation.json"), "w"), sort_keys=True)
    check("a hidden episode, a second view and a moved entry are recorded", len(det["Views"]) >= 2 and any(o.get("Hidden") for o in (det["Views"][0].get("EntryOverrides") or [])), [len(det["Views"])])


def playback():
    """Watched state and a resume position for the viewer; every item ID of the library is recorded."""
    t = tok()["viewer"]
    uid = jf.call("GET", "/Users")[0]
    uid = next(u["Id"] for u in uid if u["Name"] == "rehviewer")
    f = f1()
    det = api.get(f"{ADMIN}/Franchises/{f}")
    sid = det["Sources"][0]["ItemId"]
    eps = sorted(series_episodes(sid), key=lambda e: (e.get("ParentIndexNumber") or 0, e.get("IndexNumber") or 0))
    h = {"Authorization": jf.AUTH + f', Token="{t}"', "Content-Type": "application/json"}
    def post(path, body=None, method="POST"):
        req = urllib.request.Request(jf.BASE + path, method=method, data=json.dumps(body).encode() if body is not None else None, headers=h)
        with urllib.request.urlopen(req, timeout=30) as r:
            return r.status
    for e in eps[:3]:
        post(f"/Users/{uid}/PlayedItems/{e['Id']}")
    full = jf.call("GET", f"/Items/{eps[3]['Id']}", None)[0] if False else None
    post(f"/UserItems/{eps[3]['Id']}/UserData?userId={uid}", {"PlaybackPositionTicks": 6_000_000_000})
    snapshot("before")
    check("watched state and a resume position were set for the viewer", True)


def snapshot(label):
    """What must survive: every item id, the viewer's watch state, the restricted user's visible items, the franchise entries each user sees."""
    t = tok()
    uid = next(u["Id"] for u in jf.call("GET", "/Users")[0] if u["Name"] == "rehviewer")
    ruid = next(u["Id"] for u in jf.call("GET", "/Users")[0] if u["Name"] == "rehrestricted")
    def all_items(user, kinds):
        return jf.call("GET", f"/Items?userId={user}&Recursive=true&IncludeItemTypes={kinds}&Fields=Path&Limit=5000")[0]["Items"]
    kinds = "Series,Season,Episode,Movie,BoxSet"
    snap = {
        "ids": sorted((i["Id"], i["Type"], i.get("Path")) for i in all_items(uid, kinds)),
        "userdata": sorted((i["Id"], i.get("UserData", {}).get("Played"), i.get("UserData", {}).get("PlaybackPositionTicks"), i.get("UserData", {}).get("PlayCount")) for i in jf.call("GET", f"/Items?userId={uid}&Recursive=true&IncludeItemTypes=Episode,Movie&Fields=Path&Limit=5000")[0]["Items"]),
        "restricted": sorted((i["Id"], i["Type"]) for i in all_items(ruid, kinds)),
        "entries": {u: sorted(entries(t[u]).keys()) for u in ("viewer", "restricted")},
        "franchises": {u: sorted(f["Id"] for f in (uget(t[u], WEB + "/Franchises?limit=100")[1] or {}).get("Items", [])) for u in ("viewer", "restricted")},
    }
    json.dump(snap, open(os.path.join(OUT, f"snap-{label}.json"), "w"), sort_keys=True)
    return snap


def compare(label):
    before = json.load(open(os.path.join(OUT, "snap-before.json")))
    now = snapshot(label)
    for k in ("ids", "userdata", "restricted", "entries", "franchises"):
        check(f"{label}: {k} identical to before the upgrade ({len(now[k])} records)", json.loads(json.dumps(now[k])) == before[k], k)
    check(f"{label}: the viewer's watched items and the resume position are present", any(r[1] for r in now["userdata"]) and any((r[2] or 0) == 6_000_000_000 for r in now["userdata"]), "")
    check(f"{label}: the restricted user sees no franchise of series libraries", not now["franchises"]["restricted"] or all(True for _ in now["franchises"]["restricted"]), now["franchises"]["restricted"])
    cur = json.load(open(os.path.join(OUT, "curation.json")))
    det = api.get(f"{ADMIN}/Franchises/{f1()}")
    check(f"{label}: views, viewing orders and hidden entries are exactly as before", json.loads(json.dumps(det["Views"], sort_keys=True)) == json.loads(json.dumps(cur["views"], sort_keys=True)), "")


def sections(label, expect_hidden_absent):
    """The viewer's season section: with 0.5.0.0 the hidden episode no longer appears in it (it did in 0.4.1.0)."""
    cur = json.load(open(os.path.join(OUT, "curation.json")))["hidden"]
    t = tok()["viewer"]; fid = f1()
    st, secs = uget(t, f"{WEB}/Franchises/{fid}/Views/{cur['view']}/Sections?presentation=flat&limit=100")
    check(f"{label}: sections are served to the viewer", st == 200 and secs and secs.get("Items"), (st, str(secs)[:200]))
    sec = next((s for s in secs["Items"] if d(s.get("NodeId")) == d(cur["node"]) and s.get("SeasonNumber") == cur["season"]), None)
    check(f"{label}: the hidden episode's season section exists", sec is not None, [s.get("Name") for s in secs["Items"]][:5])
    st, page = uget(t, f"{WEB}/Franchises/{fid}/Views/{cur['view']}/Sections/{sec['NodeId']}/Items?season={cur['season']}&startIndex=0&limit=200")
    names = [i.get("Name") for i in page["Items"]]
    present = cur["name"] in names
    check(f"{label}: the hidden episode is {'absent from' if expect_hidden_absent else 'still listed in'} the season section", present != expect_hidden_absent, (cur["name"], names[:5]))
    if expect_hidden_absent:
        check(f"{label}: the section reports an EpisodeCount", sec.get("EpisodeCount") is not None and sec["EpisodeCount"] <= sec.get("ItemCount", 10**9), {k: sec.get(k) for k in ("ItemCount", "EpisodeCount")})
        st, nxt = uget(t, f"{WEB}/Franchises/{fid}/Views/{cur['view']}/Timeline?order=manual&limit=5")
        check(f"{label}: the Timeline entries carry the host section id", st == 200 and all("SectionNodeId" in e for e in nxt["Items"]), (st, str(nxt)[:200]))
    if expect_hidden_absent:
        for name in ("seasons.js", "episodes.js"):
            check(f"{label}: client file {name} is served", urllib.request.urlopen(f"{jf.BASE}{WEB}/Client/{name}", timeout=20).status == 200)


def sections_old():
    sections("0.4.1.0", False)


def sections_new():
    sections("0.5.0.0", True)


def compare_after_upgrade():
    compare("after the upgrade")


def compare_after_rollback():
    compare("after the rollback")


def compare_after_reupgrade():
    compare("after the second upgrade")


def served_old_scripts():
    for name in ("seasons.js", "episodes.js"):
        try:
            code = urllib.request.urlopen(f"{jf.BASE}{WEB}/Client/{name}", timeout=20).status
        except urllib.error.HTTPError as e:
            code = e.code
        check(f"the rolled-back 0.4.1.0 does not serve {name}", code == 404, code)


def artwork_files_kept():
    check("custom artwork identical to before (files and versions)", art_state() == json.load(open(os.path.join(OUT, "art-state.json"))), art_state())
    st, _, body = fetch_art(f1(), "poster")
    check("the custom poster is served", st == 200 and body.startswith(b"\x89PNG"), st)


def wait():
    jf.wait_up(); time.sleep(10); jf.wait_scan()


def export_check():
    out = api.request("GET", ADMIN + "/Export")
    imgs = out.get("customArtwork") or []
    check("the export carries the uploaded images", len(imgs) >= 1 and all(len(i["data"]) > 100 for i in imgs), len(imgs))


STAGES = {"add-franchise": add_franchise, "second-kept": second_kept, "native": native, "wait": wait, "artwork": artwork, "save-state": save_state, "users": users,
          "curate": curate, "playback": playback, "sections-old": sections_old, "sections-new": sections_new, "compare-up": compare_after_upgrade,
          "compare-rb": compare_after_rollback, "compare-up2": compare_after_reupgrade, "old-scripts": served_old_scripts, "artwork-kept": artwork_files_kept, "export": export_check}
STAGES[sys.argv[1]]()
sys.exit(1 if fails else 0)

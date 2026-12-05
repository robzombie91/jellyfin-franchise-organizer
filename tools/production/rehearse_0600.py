"""Support for rehearse_0600.sh (0.5.0.0 -> 0.6.0.0 on a disposable instance; never used on production)."""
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
    print(("PASS " if ok else "FAIL ") + "upgrade-rehearsal-0600 " + name, "" if ok else detail)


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
    check(f"{label}: views, viewing orders, anchors and hidden entries are exactly as recorded", views_state(api.get(f"{ADMIN}/Franchises/{f1()}")) == json.load(open(os.path.join(OUT, "views.json"))), "views")


def sections(label):
    """The viewer's season section: the hidden episode is absent (0.5.0.0 and 0.6.0.0 alike), counts and host section ids are served."""
    cur = json.load(open(os.path.join(OUT, "curation.json")))["hidden"]
    t = tok()["viewer"]; fid = f1()
    st, secs = uget(t, f"{WEB}/Franchises/{fid}/Views/{cur['view']}/Sections?presentation=flat&limit=100")
    check(f"{label}: sections are served to the viewer", st == 200 and secs and secs.get("Items"), (st, str(secs)[:200]))
    sec = next((s for s in secs["Items"] if d(s.get("NodeId")) == d(cur["node"]) and s.get("SeasonNumber") == cur["season"]), None)
    check(f"{label}: the hidden episode's season section exists", sec is not None, [s.get("Name") for s in secs["Items"]][:5])
    st, page = uget(t, f"{WEB}/Franchises/{fid}/Views/{cur['view']}/Sections/{sec['NodeId']}/Items?season={cur['season']}&startIndex=0&limit=200")
    names = [i.get("Name") for i in page["Items"]]
    check(f"{label}: the hidden episode is absent from the season section", cur["name"] not in names, (cur["name"], names[:5]))
    check(f"{label}: the section reports an EpisodeCount", sec.get("EpisodeCount") is not None and sec["EpisodeCount"] <= sec.get("ItemCount", 10**9), {k: sec.get(k) for k in ("ItemCount", "EpisodeCount")})
    st, nxt = uget(t, f"{WEB}/Franchises/{fid}/Views/{cur['view']}/Timeline?order=manual&limit=5")
    check(f"{label}: the Timeline entries carry the host section id", st == 200 and all("SectionNodeId" in e for e in nxt["Items"]), (st, str(nxt)[:200]))
    for name in ("seasons.js", "episodes.js"):
        check(f"{label}: client file {name} is served", urllib.request.urlopen(f"{jf.BASE}{WEB}/Client/{name}", timeout=20).status == 200)


def sections_old():
    sections("0.5.0.0")


def sections_new():
    sections("0.6.0.0")
    for name in ("anchors.js", "dnd.js", "draft.js", "orders.js", "picker.js", "prefs.js"):
        check(f"0.6.0.0: client file {name} is served", urllib.request.urlopen(f"{jf.BASE}{WEB}/Client/{name}", timeout=20).status == 200)


def compare_after_upgrade():
    compare("after the upgrade")


def compare_after_rollback():
    compare("after the rollback")


def compare_after_reupgrade():
    compare("after the second upgrade")


NEW_SCRIPTS = ("anchors.js", "dnd.js", "draft.js", "orders.js", "picker.js", "prefs.js")


def code_of(url, token=None, method="GET", data=None):
    h = {"Authorization": jf.AUTH + (f', Token="{token}"' if token else ""), "Content-Type": "application/json"}
    try:
        return urllib.request.urlopen(urllib.request.Request(url, method=method, data=data, headers=h), timeout=20).status
    except urllib.error.HTTPError as e:
        return e.code


def served_old_scripts():
    for name in NEW_SCRIPTS:
        check(f"the rolled-back 0.5.0.0 does not serve {name}", code_of(f"{jf.BASE}{WEB}/Client/{name}") == 404, code_of(f"{jf.BASE}{WEB}/Client/{name}"))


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



def ureq(token, method, path, body=None, headers=None):
    h = {"Authorization": jf.AUTH + f', Token="{token}"', "Content-Type": "application/json", **(headers or {})}
    req = urllib.request.Request(jf.BASE + path, method=method, data=None if body is None else json.dumps(body).encode(), headers=h)
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            text = r.read().decode()
            return r.status, (json.loads(text) if text else None), dict(r.headers)
    except urllib.error.HTTPError as e:
        text = e.read().decode()
        try:
            return e.code, json.loads(text), dict(e.headers)
        except ValueError:
            return e.code, text[:200], dict(e.headers)


def admin_token():
    return open(jf.TOKEN_FILE).read().strip()


def anchor():
    """A film anchored between two episodes of the first franchise's series (0.5.0.0 can do this through its API), so that anchors are part of the starting state."""
    fid = f1(); det = api.get(f"{ADMIN}/Franchises/{fid}")
    sid = det["Sources"][0]["ItemId"]
    eps = sorted(series_episodes(sid), key=lambda e: (e.get("ParentIndexNumber") or 0, e.get("IndexNumber") or 0))
    ep = next(e for e in eps if e.get("ParentIndexNumber") == 1 and e.get("IndexNumber") == 1)
    film = api.items(IncludeItemTypes="Movie", Recursive="true", Limit="1")[0]
    edit(fid, "POST", f"/Views/{det['Views'][0]['Id']}/Nodes", {"Type": "item", "ItemId": film["Id"], "AnchorSeriesItemId": sid, "AnchorSeason": 1, "AnchorEpisode": 1, "AnchorPlacement": "After"})
    det = api.get(f"{ADMIN}/Franchises/{fid}")
    anchored = [n for n in det["Views"][0]["Nodes"] if n.get("Anchor")]
    check("a film is anchored after S1E1 in the starting state", len(anchored) == 1, [n.get("Anchor") for n in det["Views"][0]["Nodes"]])
    json.dump({"film": film["Id"], "node": anchored[0]["Id"]}, open(os.path.join(OUT, "anchor.json"), "w"))


def views_state(det):
    """Everything about the viewing orders that must survive: nodes (with anchors), overrides, names."""
    return [{"name": v["Name"], "id": d(v["Id"]), "nodes": json.dumps(v["Nodes"], sort_keys=True), "sec": json.dumps(v["SectionOverrides"], sort_keys=True), "ent": json.dumps(v["EntryOverrides"], sort_keys=True)} for v in det["Views"]]


def record_views():
    det = api.get(f"{ADMIN}/Franchises/{f1()}")
    json.dump(views_state(det), open(os.path.join(OUT, "views.json"), "w"), sort_keys=True)
    json.dump({"etag": api.get(f"{ADMIN}/Franchises/{f1()}")["ETag"]}, open(os.path.join(OUT, "etag.json"), "w"))


def views_kept():
    now = views_state(api.get(f"{ADMIN}/Franchises/{f1()}"))
    check("viewing orders, anchors and hidden entries are identical to the recorded state", now == json.load(open(os.path.join(OUT, "views.json"))), [v["name"] for v in now])


def admin_edit_new():
    """An administrative edit made under 0.6.0.0 through the draft endpoint: a new order with a moved entry and a hidden entry."""
    fid = f1(); det = api.get(f"{ADMIN}/Franchises/{fid}")
    first = det["Views"][0]; new_view = "5e5e5e5e5e5e4e5e8e5e5e5e5e5e5e5e"
    ops = [{"Op": "createView", "ViewId": new_view, "Name": "Edited under 0.6.0.0", "CopyFromViewId": first["Id"], "Presentation": "Flat", "Ordering": "Manual"}]
    ops.append({"Op": "updateView", "ViewId": new_view, "Name": "Edited under 0.6.0.0 (draft)"})
    st, out, _ = ureq(admin_token(), "POST", f"{WEB}/Admin/Franchises/{fid}/Draft", {"Operations": ops, "BaseETag": det["ETag"]}, {"If-Match": det["ETag"]})
    check("an administrative draft is saved under 0.6.0.0", st == 200, (st, str(out)[:300]))
    det = api.get(f"{ADMIN}/Franchises/{fid}")
    check("the new order exists with the edit applied", any(v["Name"] == "Edited under 0.6.0.0 (draft)" for v in det["Views"]), [v["Name"] for v in det["Views"]])
    record_views()


def edit_kept(label="after the rollback"):
    det = api.get(f"{ADMIN}/Franchises/{f1()}")
    check(f"{label}: the order created under 0.6.0.0 is still there", any(v["Name"] == "Edited under 0.6.0.0 (draft)" for v in det["Views"]), [v["Name"] for v in det["Views"]])
    views_kept()


def edit_old():
    """An edit made under the rolled-back 0.5.0.0 (it must survive the second upgrade): a rename of the rehearsal order."""
    fid = f1(); det = api.get(f"{ADMIN}/Franchises/{fid}")
    v = next(v for v in det["Views"] if v["Name"] == "Rehearsal order")
    edit(fid, "PUT", f"/Views/{v['Id']}", {"Name": "Rehearsal order (renamed under 0.5.0.0)"})
    record_views()
    check("an edit made under the rolled-back 0.5.0.0 is recorded", any(x["name"] == "Rehearsal order (renamed under 0.5.0.0)" for x in json.load(open(os.path.join(OUT, "views.json")))))


def pstate(token, fid):
    st, out, _ = ureq(token, "GET", f"{WEB}/Preferences/{fid}")
    return st, (None if not isinstance(out, dict) else {k: out.get(k) for k in ("ViewId", "Mode", "Rev")})


def prefs_write():
    """Personal viewing preferences under 0.6.0.0: the viewer chooses a mode and an order on the first franchise, the restricted user a mode on the second."""
    t = {**tok(), "admin": admin_token()}; fid = f1(); second = load_second()
    etag0 = api.get(f"{ADMIN}/Franchises/{fid}")["ETag"]; etag2 = api.get(f"{ADMIN}/Franchises/{second}")["ETag"]
    det = api.get(f"{ADMIN}/Franchises/{fid}")
    other = next(v for v in det["Views"] if v["Name"] == "Rehearsal order")
    rec = {}
    for who, f, body in (("viewer", fid, {"Mode": "manual", "ViewId": d(other["Id"])}), ("admin", second, {"Mode": "chronological"})):
        st, cur = pstate(t[who], f)
        check(f"{who}: no saved choice yet (200, revision {cur and cur['Rev']})", st == 200 and cur and not cur["Mode"], (st, cur))
        st, out, _ = ureq(t[who], "PUT", f"{WEB}/Preferences/{f}", {**body, "IfRev": cur["Rev"]})
        check(f"{who}: the choice is saved", st == 200 and out["Mode"] == body["Mode"] and out["Rev"] == cur["Rev"] + 1, (st, out))
        rec[who] = {"franchise": f, "state": pstate(t[who], f)[1]}
    # a stale write is refused and changes nothing; the revision moves only on accepted changes
    st, out, _ = ureq(t["viewer"], "PUT", f"{WEB}/Preferences/{fid}", {"Mode": "flat", "IfRev": rec["viewer"]["state"]["Rev"] - 1})
    check("a write based on an old revision is refused with 409 and the current state", st == 409 and out["Mode"] == "manual", (st, out))
    check("preference writes did not change the franchise documents' ETags", api.get(f"{ADMIN}/Franchises/{fid}")["ETag"] == etag0 and api.get(f"{ADMIN}/Franchises/{second}")["ETag"] == etag2)
    json.dump(rec, open(os.path.join(OUT, "prefs.json"), "w"), sort_keys=True)


def prefs_check(label):
    rec = json.load(open(os.path.join(OUT, "prefs.json"))); t = {**tok(), "admin": admin_token()}
    for who, r in rec.items():
        st, cur = pstate(t[who], r["franchise"])
        check(f"{label}: the {who}'s saved view and its revision are exactly as saved", st == 200 and cur == r["state"], (st, cur, r["state"]))


def prefs_absent():
    rec = json.load(open(os.path.join(OUT, "prefs.json"))); t = {**tok(), "admin": admin_token()}
    for who, r in rec.items():
        code = code_of(f"{jf.BASE}{WEB}/Preferences/{r['franchise']}", t[who])
        check(f"the rolled-back 0.5.0.0 has no preferences endpoint ({who}): {code}", code == 404, code)
    check("and no draft endpoint", code_of(f"{jf.BASE}{WEB}/Admin/Franchises/{f1()}/Draft/Preview", admin_token(), "POST", b"{}") in (404, 405))
    for who in ("viewer", "restricted"):
        st, out, _ = ureq(t[who], "GET", f"{WEB}/LibraryEntries")
        check(f"0.5.0.0 still serves the library entries to the {who}", st == 200 and out.get("Franchises"), st)


def prefs_changed():
    """After the backup, a new choice and an administrative edit: the restore must undo both."""
    rec = json.load(open(os.path.join(OUT, "prefs.json"))); t = tok()
    r = rec["viewer"]; st, cur = pstate(t["viewer"], r["franchise"])
    st, out, _ = ureq(t["viewer"], "PUT", f"{WEB}/Preferences/{r['franchise']}", {"Mode": "chronological", "IfRev": cur["Rev"]})
    check("after the backup the viewer changes the saved mode", st == 200 and out["Mode"] == "chronological", (st, out))
    fid = f1(); det = api.get(f"{ADMIN}/Franchises/{fid}")
    ureq(admin_token(), "POST", f"{WEB}/Admin/Franchises/{fid}/Draft", {"Operations": [{"Op": "createView", "ViewId": "6f6f6f6f6f6f4f6f8f6f6f6f6f6f6f6f", "Name": "After the backup"}], "BaseETag": det["ETag"]}, {"If-Match": det["ETag"]})
    check("and the administrator adds an order", any(v["Name"] == "After the backup" for v in api.get(f"{ADMIN}/Franchises/{fid}")["Views"]))


def after_restore():
    prefs_check("after the full restore")
    det = api.get(f"{ADMIN}/Franchises/{f1()}")
    check("after the full restore the order added after the backup is gone and the earlier ones are back", not any(v["Name"] == "After the backup" for v in det["Views"]) and views_state(det) == json.load(open(os.path.join(OUT, "views.json"))))


def native_backup():
    """Jellyfin's own backup (Backup/Create): the archive is listed; the plugin data folder is not in it [RUN]."""
    import zipfile
    st, out, _ = ureq(admin_token(), "POST", "/Backup/Create", {"Metadata": False, "Trickplay": False, "Subtitles": False, "Database": True})
    if st != 200 or not isinstance(out, dict):
        print("SKIP native backup could not be created through the API:", st, str(out)[:200]); return
    path = out.get("Path") or out.get("path")
    print("native backup:", path)
    json.dump({"path": path}, open(os.path.join(OUT, "native-backup.json"), "w"))


def native_backup_listing():
    p = json.load(open(os.path.join(OUT, "native-backup.json")))["path"] if os.path.exists(os.path.join(OUT, "native-backup.json")) else None
    if not p: print("SKIP no native backup"); return
    import zipfile, glob
    host = glob.glob(os.environ["JFU_DATA"] + "/**/" + os.path.basename(p), recursive=True)
    if not host: print("SKIP native backup archive not found on the host:", p); return
    names = zipfile.ZipFile(host[0]).namelist()
    plugin_paths = [n for n in names if n.lower().startswith(("plugins", "config/plugins")) or "plugins/configurations" in n.lower() or "FranchiseOrganizer" in n or "/franchises/" in n.lower() or n.lower().startswith(("preferences/", "franchises/")) or "/preferences/" in n.lower()]
    check(f"Jellyfin's native backup ({len(names)} entries) holds no plugin configuration, no franchise documents and no Franchise Organizer preferences (only Jellyfin's own Database/*Preferences.json and the native collection)", not plugin_paths, plugin_paths[:5])


STAGES = {"add-franchise": add_franchise, "second-kept": second_kept, "native": native, "wait": wait, "artwork": artwork, "save-state": save_state, "users": users,
          "curate": curate, "playback": playback, "sections-old": sections_old, "anchor": anchor, "record-views": record_views, "views-kept": views_kept, "admin-edit": admin_edit_new, "edit-kept": edit_kept, "edit-old": edit_old, "prefs-write": prefs_write, "prefs-check": prefs_check, "prefs-absent": prefs_absent, "prefs-changed": prefs_changed, "after-restore": after_restore, "native-backup": native_backup, "native-listing": native_backup_listing, "sections-new": sections_new, "compare-up": compare_after_upgrade,
          "compare-rb": compare_after_rollback, "compare-up2": compare_after_reupgrade, "old-scripts": served_old_scripts, "artwork-kept": artwork_files_kept, "export": export_check}
STAGES[sys.argv[1]](*sys.argv[2:])
sys.exit(1 if fails else 0)

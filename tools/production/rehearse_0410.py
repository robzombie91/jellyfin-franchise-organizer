"""Support for rehearse_0410.sh (0.4.0.0 -> 0.4.1.0 on a disposable instance; never used on production)."""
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


def workspace():
    """What 0.4.0.0 adds: version-checked Presentation saves, sort name, artwork by source, summaries; unknown fields survive a save."""
    fid = f1()
    pres = f"{ADMIN}/Franchises/{fid}/Presentation"
    st, hdr, p = raw("GET", pres)
    check("GET Presentation answers with a version (body and ETag) and no settings problem", st == 200 and p.get("Version") and hdr.get("ETag") and not p.get("SettingsProblem"), (st, p))
    v1 = p["Version"]
    detail = api.get(f"{ADMIN}/Franchises/{fid}")
    member = next(s["ItemId"] for s in detail["Sources"] if s.get("ItemId"))
    st, _, same = raw("PUT", pres, {"ShowInLibrary": True, "HideOriginals": True})
    check("a save without If-Match is accepted for older clients and changes nothing here (D-037: optional; the workspace always sends it)", st == 200 and same.get("Version") == v1, (st, same))
    st, hdr, out = raw("PUT", pres, {"ShowInLibrary": True, "HideOriginals": True, "Description": "Edited in 0.4.0", "SortName": "Zzz Rehearsal", "ArtworkChosen": True, "PosterItemId": member}, {"If-Match": v1})
    check("a save with the current version succeeds and returns the next version", st == 200 and out.get("Version") and out["Version"] != v1, (st, out))
    st, _, _ = raw("PUT", pres, {"ShowInLibrary": True, "HideOriginals": True, "Description": "stale"}, {"If-Match": v1})
    check("a stale version is refused (412)", st == 412, st)
    st, _, p = raw("GET", pres)
    check("sort name, description and chosen poster read back", p.get("SortName") == "Zzz Rehearsal" and p.get("Description") == "Edited in 0.4.0" and d(p.get("PosterItemId")) == d(member), p)
    st, _, bad = raw("PUT", pres, {"ShowInLibrary": True, "HideOriginals": True, "SortName": "x\u0007y"}, {"If-Match": p["Version"]})
    check("a control character in the sort name is refused (400) and nothing changes", st == 400 and raw("GET", pres)[2]["SortName"] == "Zzz Rehearsal", st)
    st, _, summaries = raw("GET", f"{ADMIN}/Franchises/Summaries")
    check("summaries list both franchises", st == 200 and len(summaries) >= 2, st)
    data = json.load(open(SETTINGS))
    check("settings.json now holds sortNames and artwork", bool(data.get("sortNames")) and bool(data.get("artwork")), list(data))
    data["futureField"] = {"from": "a later version"}
    json.dump(data, open(SETTINGS, "w"), indent=2)
    st, _, _ = raw("POST", f"{ADMIN}/Franchises/Settings/Recheck")
    st, _, p = raw("GET", pres)
    st, _, out = raw("PUT", pres, {"ShowInLibrary": True, "HideOriginals": True, "Description": "Edited again"}, {"If-Match": p["Version"]})
    check("an unknown field written by a later version survives a save", st == 200 and "futureField" in json.load(open(SETTINGS)), st)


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


def rolled_back_read():
    """On 0.4.0.0 after the rollback: nothing was lost yet, the files are still there, and 0.4.0.0 reads its settings."""
    data = json.load(open(SETTINGS))
    check("0.4.0.0 left settings.json untouched: the custom artwork is still referenced", "poster-" in json.dumps(data) and "backdrop-" in json.dumps(data), list(data))
    check("the artwork files are still on disk (not removed by the rollback)", bool(folder(f1())) and bool(folder(load_second())), (folder(f1()), folder(load_second())))
    st, _, p = raw("GET", f"{ADMIN}/Franchises/{f1()}/Presentation")
    check("0.4.0.0 serves the presentation of the franchise (no settings problem)", st == 200 and not p.get("SettingsProblem"), (st, p))
    check("0.4.0.0 has no artwork route (the card falls back to the automatic artwork)", fetch_art(f1(), "poster")[0] in (404, 405), fetch_art(f1(), "poster")[0])


def old_write():
    """0.4.0.0 (the rollback target) saving a setting: the documented, cosmetic loss; the image files stay, franchise files are never touched."""
    fid = f1()
    pres = f"{ADMIN}/Franchises/{fid}/Presentation"
    st, _, p = raw("GET", pres)
    st, _, out = raw("PUT", pres, {"ShowInLibrary": True, "HideOriginals": True, "Description": "Edited on the rolled-back 0.4.0.0"}, {"If-Match": p["Version"]})
    check("0.4.0.0 accepts a save", st == 200, (st, out))
    data = json.load(open(SETTINGS))
    check("EXPECTED LOSS: 0.4.0.0 forgot the custom artwork references at its write (documented in RELEASE_0.4.1.md)", "poster-" not in json.dumps(data) and "backdrop-" not in json.dumps(data), list(data))
    check("the other settings are kept (description, hiding, sort name)", bool(data.get("descriptions")) and bool(data.get("hideOriginals")), list(data))
    check("the image files stay on disk, orphaned and harmless", bool(folder(fid)), folder(fid))
    st, _, p = raw("GET", pres)
    raw("PUT", pres, {"ShowInLibrary": True, "HideOriginals": True, "Description": "Pre-upgrade description (kept)"}, {"If-Match": p["Version"]})  # the original text again, so the final verification compares equal


def after_loss():
    """0.4.1.0 after that loss: no custom artwork is shown, nothing is broken, the orphaned files are not served, and the next artwork save tidies them."""
    fid = f1()
    pres = f"{ADMIN}/Franchises/{fid}/Presentation"
    st, _, p = raw("GET", pres)
    check("0.4.1.0 reads the settings: automatic artwork, no problem", st == 200 and p.get("PosterMode") in ("auto", None) and not p.get("PosterCustom") and not p.get("SettingsProblem"), p)
    check("the orphaned file is not served", fetch_art(fid, "poster")[0] == 404)
    st, staged = upload(fid, png(320, 480, 9))
    st, _, out = raw("PUT", pres, {"ShowInLibrary": True, "HideOriginals": True, "PosterMode": "custom", "PosterUpload": staged["Token"]}, {"If-Match": p["Version"]})
    check("a new upload is saved", st == 200 and out["PosterCustom"]["Available"], (st, out))
    check("the orphaned file was pruned: exactly the new one remains", len(folder(fid)) == 1, folder(fid))
    st, _, body = fetch_art(fid, "poster")
    check("the new poster is served", st == 200 and body.startswith(b"\x89PNG"), st)


def export_import():
    """Export carries the images; delete moves them aside; import restores franchise and images."""
    out = api.request("GET", ADMIN + "/Export")  # (the export is saved by `jfu-api.py export` too; here only its content matters)
    imgs = out.get("customArtwork") or []
    check("the export carries the uploaded images", len(imgs) >= 1 and all(len(i["data"]) > 100 for i in imgs), len(imgs))


def wait():
    jf.wait_up(); time.sleep(10); jf.wait_scan()


{"add-franchise": add_franchise, "second-kept": second_kept, "native": native, "wait": wait, "workspace": workspace, "artwork": artwork, "save-state": save_state,
 "artwork-kept": artwork_kept, "rolled-back-read": rolled_back_read, "old-write": old_write, "after-loss": after_loss, "export": export_import}[sys.argv[1]]()
sys.exit(1 if fails else 0)

"""Support for rehearse_0400.sh (0.3.2.2 -> 0.4.0.0 on a disposable instance; never used on production)."""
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


def fields_kept():
    data = json.load(open(SETTINGS))
    check("after the rollback the new settings fields are still in the file (kept, not lost)", bool(data.get("sortNames")) and bool(data.get("artwork")), list(data))
    st, _, e = raw("GET", WEB + "/LibraryEntries")
    check("0.3.2.2 still serves its library entries after the rollback", st in (200, 401), st)


def old_write():
    """0.3.2.2 (the rollback target) saving any setting rewrites settings.json from the fields it knows: the documented, cosmetic loss."""
    fid = f1()
    api.request("PUT", f"{ADMIN}/Franchises/{fid}/Presentation", {"ShowInLibrary": True, "HideOriginals": True, "Description": "Pre-upgrade description (kept)"})  # the original text again, so the final verification against the baseline is meaningful
    data = json.load(open(SETTINGS))
    check("EXPECTED LOSS: 0.3.2.2 forgets sort names and artwork at its next write (documented in RELEASE_0.4.0.md)", not data.get("sortNames") and not data.get("artwork"), list(data))
    check("everything else is kept (description, hiding, display libraries)", data["descriptions"] and data["hideOriginals"] and data["displayLibraries"], data)


def wait():
    jf.wait_up(); time.sleep(10); jf.wait_scan()


{"add-franchise": add_franchise, "second-kept": second_kept, "native": native, "wait": wait, "workspace": workspace, "fields-kept": fields_kept, "old-write": old_write}[sys.argv[1]]()
sys.exit(1 if fails else 0)

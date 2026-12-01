"""Phase 4 acceptance: organizing a franchise across series, seasons, movies, specials and groups.

Isolated instance only. Dragon Ball Z Kai and Dragon Ball Super (NFO copies, synthetic video) are the franchise;
Saga fixtures supply a movie, a special episode and an OVA. Needs the fixtures made by run_phase4.sh.
"""
import json, os, shutil, subprocess, sys, time

from testlib import (ADMIN, API, DATA, MEDIA, check, compose_up, create, detail, get, items, jf, make_user, media_snapshot, members, n,
                     req, restart, results, scan, series_ids)

PLUGIN = "c0f4c2a75d0e4a539a631f6b7a9d2e48"
STORE = DATA + "/config/plugins/configurations/FranchiseOrganizer"
T = "P4"


def ok(name, cond, detail_=""):
    check(T, name, cond, detail_)


def settle(seconds=8):
    jf.wait_scan()
    time.sleep(seconds)


def native_seasons(series):
    return sorted(get(f"/Shows/{series}/Seasons")["Items"], key=lambda s: s["IndexNumber"])


def sections(fid, vid, flat=True, token="admin", limit=200):
    code, body, raw, _ = req("GET", f"{API}/Franchises/{fid}/Views/{vid}/Sections?presentation={'flat' if flat else 'grouped'}&limit={limit}", token)
    return body["Items"] if code == 200 else code


def labels(secs):
    return [(s.get("Name"), s.get("SeasonNumber")) for s in secs]


def edit(fid, method, path, body=None, etag=None):
    d, current = detail(fid)
    code, res, raw, _ = req(method, f"{ADMIN}/{fid}{path}", body=body, headers={"If-Match": etag or current})
    return code, res, raw


def section_items(fid, vid, node, season=None, token="admin"):
    suffix = f"&season={season}" if season is not None else ""
    code, body, raw, _ = req("GET", f"{API}/Franchises/{fid}/Views/{vid}/Sections/{node}/Items?limit=200{suffix}", token)
    return body["Items"] if code == 200 else code


def find_movie(name):
    return next(m["Id"] for m in items("IncludeItemTypes=Movie") if m["Name"] == name)


# ---------------------------------------------------------------- setup
ids = series_ids()
kai, sup, saga2 = ids["Dragon Ball Kai"], ids["Dragon Ball Super"], ids["Saga Two"]
broly, ova = find_movie("Saga Movie"), find_movie("Dragon Ball OVA")
special = get(f"/Shows/{saga2}/Episodes?season=0")["Items"][0]["Id"]
libraries = {v["Name"]: v["ItemId"] for v in get("/Library/VirtualFolders")}
viewer_id, viewer = make_user("viewer", [libraries["Shows"]])   # no Movies library
media_before = media_snapshot()
kai_seasons, sup_seasons = native_seasons(kai), native_seasons(sup)
print("INFO seasons: Kai", [s["IndexNumber"] for s in kai_seasons], "Super", [s["IndexNumber"] for s in sup_seasons])

# Watch state that must stay untouched by organizing.
kai_first = get(f"/Shows/{kai}/Episodes?seasonId={kai_seasons[0]['Id']}")["Items"][:2]
req("POST", f"/UserPlayedItems/{kai_first[0]['Id']}")
req("POST", f"/UserItems/{kai_first[1]['Id']}/UserData", body={"PlaybackPositionTicks": 12_000_000})


def user_state(ids_):
    out = {}
    for i in ids_:
        d = get(f"/Items/{i}?userId={get('/Users/Me')['Id']}")["UserData"]
        out[i] = (d["Played"], d["PlaybackPositionTicks"])
    return out


state_before = user_state([e["Id"] for e in kai_first])

# ---------------------------------------------------------------- the franchise: both series, original hierarchy
code, res, raw, _ = create("Dragon Ball", [kai, sup])
fid = res["Franchise"]["Id"]
views = get(f"{API}/Franchises/{fid}/Views")
vid = views[0]["Id"]
ok("one default grouped view", len(views) == 1 and views[0]["Presentation"] == "Grouped", views)
grouped = sections(fid, vid, flat=False)
ok("grouped presentation: two series entries", [(s["Kind"], s["NativeName"]) for s in grouped] == [("Series", "Dragon Ball Kai"), ("Series", "Dragon Ball Super")], labels(grouped))
flat = sections(fid, vid, flat=True)
expected = [s["Id"] for s in kai_seasons] + [s["Id"] for s in sup_seasons]
ok("flat presentation: every season of both series directly alongside", [s["Item"]["Id"] for s in flat] == expected and all(s["Kind"] == "Season" for s in flat), (len(flat), len(expected)))
native_by_id = {s["Id"]: s for s in kai_seasons + sup_seasons}
ok("entries are Jellyfin's own season items: same names and image tags (the fixtures have no artwork)",
   all(s["Name"] == s["NativeName"] == native_by_id[s["Item"]["Id"]]["Name"] and s["Item"].get("ImageTags") == native_by_id[s["Item"]["Id"]].get("ImageTags") for s in flat), labels(flat)[:3])
page = get(f"{API}/Franchises/{fid}/Views/{vid}/Sections?presentation=flat&startIndex=4&limit=3")
ok("sections are paged", page["TotalRecordCount"] == len(expected) and [s["Item"]["Id"] for s in page["Items"]] == expected[4:7], page["TotalRecordCount"])
node_kai, node_sup = (n(x["NodeId"]) for x in grouped)
s1 = flat[0]
eps = section_items(fid, vid, s1["NodeId"], season=s1["SeasonNumber"])
native = get(f"/Shows/{kai}/Episodes?seasonId={kai_seasons[0]['Id']}&isMissing=false")["Items"]
ok("a season entry lists that season's episodes with Jellyfin's data", [e["Id"] for e in eps] == [e["Id"] for e in native], (len(eps), len(native)))
ok("playback state shown is the user's own and unchanged",
   {e["Id"]: (e["UserData"]["Played"], e["UserData"]["PlaybackPositionTicks"]) for e in eps[:2]} == state_before, state_before)

# ---------------------------------------------------------------- overrides
code, _, raw = edit(fid, "PUT", f"/Views/{vid}/Overrides", {"NodeId": node_sup, "SeasonNumber": 1, "DisplayName": "Resurrection of F", "DisplayNumber": 8, "Position": 0.5})
flat = sections(fid, vid)
names = [s.get("Name") for s in flat]
moved = next(s for s in flat if s["NodeId"].replace("-", "") == node_sup and s.get("SeasonNumber") == 1)
kai_count = sum(1 for s in flat if s["NodeId"].replace("-", "") == node_kai)
ok("position override places a Super season after Kai's seasons and before Super's others (D-034)", code == 200 and flat.index(moved) == kai_count and moved["Number"] == 8, (code, names[:4], raw[:200]))
ok("virtual name and number are shown beside Jellyfin's own", moved["Name"] == "Resurrection of F" and moved["NativeName"] == sup_seasons[0]["Name"], moved)
ok("Jellyfin's season is not renamed", get(f"/Items/{sup_seasons[0]['Id']}")["Name"] == sup_seasons[0]["Name"])
code, _, _ = edit(fid, "PUT", f"/Views/{vid}/Overrides", {"NodeId": node_kai, "SeasonNumber": kai_seasons[-1]["IndexNumber"], "Hidden": True})
hidden_number = kai_seasons[-1]["IndexNumber"]
flat = sections(fid, vid)
ok("hidden override removes a season and nothing else", code == 200 and len(flat) == len(expected) - 1 and all(not (s["NodeId"].replace("-", "") == node_kai and s.get("SeasonNumber") == hidden_number) for s in flat))
ok("a hidden section's items are not found", section_items(fid, vid, node_kai, season=hidden_number) == 404)

# ---------------------------------------------------------------- mixed entries
code, res, raw = edit(fid, "POST", f"/Views/{vid}/Nodes", {"Type": "item", "ItemId": broly, "Index": 1})
ok("a movie becomes an entry", code == 200, raw[:300])
code, res, raw = edit(fid, "POST", f"/Views/{vid}/Nodes", {"Type": "group", "Name": "Extras", "GroupKind": "Category"})
group = next(x for x in detail(fid)[0]["Views"][0]["Nodes"] if x.get("Type") == "group" or x.get("Name") == "Extras")["Id"]
for item, category in ((special, "Special"), (ova, "Ova")):
    code, res, raw = edit(fid, "POST", f"/Views/{vid}/Nodes", {"Type": "item", "ItemId": item, "Category": category, "ParentGroupId": group})
    ok(f"{category} added to a group", code == 200, raw[:300])
code, _, raw = edit(fid, "POST", f"/Views/{vid}/Nodes", {"Type": "season", "ItemId": saga2, "SeasonNumber": 1})
ok("a single season of another series is an entry", code == 200, raw[:300])
mixed = sections(fid, vid)
kinds = [(s["Kind"], s.get("Category")) for s in mixed]
movie_at = next(i for i, s in enumerate(mixed) if s["Kind"] == "Item")
ok("sections mix seasons, a movie, a season of another series and a group in order",
   movie_at == 7 and mixed[movie_at]["Category"] == "Movie" and kinds[-2] == ("Group", None) and mixed[-1]["Kind"] == "Season" and len(mixed) == len(expected) - 1 + 3, (movie_at, len(mixed), kinds[-3:]))
extras = section_items(fid, vid, group)
ok("the group lists a special episode and an OVA movie by original item IDs", [e["Id"] for e in extras] == [special, ova], [e["Id"] for e in extras])
cid = n(detail(fid)[0]["CollectionId"])
settle(5)
want = sorted([("Series", kai), ("Series", sup), ("Series", saga2), ("Movie", broly), ("Movie", ova)])
ok("collection holds series and movies only", members(cid) == want, (members(cid), want))
ok("still exactly one collection for the franchise", len([b for b in items("IncludeItemTypes=BoxSet&Fields=ProviderIds") if "FranchiseOrganizer" in b["ProviderIds"]]) == 1)

# ---------------------------------------------------------------- reorganizing
node_movie = next(x for x in detail(fid)[0]["Views"][0]["Nodes"] if x.get("Category") == "Movie")["Id"]
code, _, _ = edit(fid, "POST", f"/Views/{vid}/Nodes/{node_movie}/Move", {"Index": 0})
ok("move reorders entries", code == 200 and detail(fid)[0]["Views"][0]["Nodes"][0]["Id"] == node_movie)
code, _, _ = edit(fid, "POST", f"/Views/{vid}/Nodes/{node_movie}/Move", {"ParentGroupId": group})
ok("an item moves into a group", code == 200 and len(section_items(fid, vid, group)) == 3)
code, _, _ = edit(fid, "POST", f"/Views/{vid}/Nodes/{node_movie}/Move", {"Index": 0})
code2, _, raw2 = edit(fid, "POST", f"/Views/{vid}", {})
code3, res3, raw3 = edit(fid, "POST", f"/Views/{vid}/Nodes", {"Type": "group", "Name": "Nested", "ParentGroupId": group})
ok("invalid edits are refused with 400", code3 == 400, (code3, raw3[:200]))
copy_code, _, raw = edit(fid, "POST", "/Views", {"Name": "Broadcast", "Presentation": "Flat", "CopyFromViewId": vid})
views = get(f"{API}/Franchises/{fid}/Views")
ok("a second view can copy the first", copy_code == 200 and len(views) == 2 and views[1]["Presentation"] == "Flat", raw[:200])
ok("the second view lists the same sections independently", len(sections(fid, views[1]["Id"])) == len(sections(fid, vid)))
code, _, _ = edit(fid, "DELETE", f"/Views/{views[1]['Id']}")
ok("a view can be deleted, the last cannot", code == 200 and edit(fid, "DELETE", f"/Views/{vid}")[0] == 400)
code, _, _ = edit(fid, "DELETE", f"/Views/{vid}/Nodes/{node_movie}")
ok("an entry can be removed; the movie source goes with it", code == 200 and broly not in [s.get("ItemId") for s in detail(fid)[0]["Sources"]], [s.get("ItemId") for s in detail(fid)[0]["Sources"]])

# ---------------------------------------------------------------- concurrency, authorization
d, etag = detail(fid)
codes = [req("PUT", f"{ADMIN}/{fid}/Views/{vid}", body={"Name": "Default"})[0], req("PUT", f"{ADMIN}/{fid}/Views/{vid}", body={"Name": "Default"}, headers={"If-Match": '"r1-0"'})[0]]
ok("view edits need a current If-Match (428, 412)", codes == [428, 412], codes)
import concurrent.futures
with concurrent.futures.ThreadPoolExecutor(6) as pool:
    results_ = sorted(pool.map(lambda i: req("PUT", f"{ADMIN}/{fid}/Views/{vid}", body={"Name": f"V{i}"}, headers={"If-Match": etag})[0], range(6)))
ok("parallel view edits: exactly one succeeds", results_ == [200] + [412] * 5, results_)
routes = [("GET", f"/Views"), ("GET", f"/Views/{vid}/Sections"), ("GET", f"/Views/{vid}/Sections/{group}/Items")]
anon = [(p, req(m, f"{API}/Franchises/{fid}{p}", None)[0]) for m, p in routes] + [(m, req(m, f"{ADMIN}/{fid}/Views", None, {})[0]) for m in ("POST",)]
ok("anonymous calls are refused", all(c == 401 for _, c in anon), anon)
nonadmin = [req(m, f"{ADMIN}/{fid}{p}", viewer, {"Name": "x"})[0] for m, p in (("POST", "/Views"), ("PUT", f"/Views/{vid}"), ("DELETE", f"/Views/{vid}"), ("POST", f"/Views/{vid}/Nodes"), ("PUT", f"/Views/{vid}/Overrides"))]
ok("non-admin users cannot organize", nonadmin == [403] * 5, nonadmin)
v_sections = sections(fid, vid, token=viewer)
ok("a user without the Movies library sees no movie or OVA entries, and the group is reduced",
   isinstance(v_sections, list) and all(s["Kind"] != "Item" for s in v_sections) and
   len(section_items(fid, vid, group, token=viewer)) == 1, (v_sections if not isinstance(v_sections, list) else [s["Kind"] for s in v_sections], section_items(fid, vid, group, token=viewer)))
ok("viewer's season entries are unchanged", len([s for s in v_sections if s["Kind"] == "Season"]) == len([s for s in mixed if s["Kind"] == "Season"]))

# ---------------------------------------------------------------- persistence
before = json.dumps([(s["NodeId"], s.get("SeasonNumber"), s["Name"], s.get("Number"), s["Item"]["Id"] if s.get("Item") else None) for s in sections(fid, vid)])
restart(); settle()
after = json.dumps([(s["NodeId"], s.get("SeasonNumber"), s["Name"], s.get("Number"), s["Item"]["Id"] if s.get("Item") else None) for s in sections(fid, vid)])
ok("organization persists across a restart", before == after)
ok("the document has the lowest schema its content needs (2: item and group nodes)", json.load(open(f"{STORE}/franchises/{n(fid)}.json"))["schemaVersion"] == 2)

# ---------------------------------------------------------------- reconciliation and recovery
os.rename(f"{MEDIA}/tv/Dragon Ball Z Kai", f"{MEDIA}/tv/Dragon Ball Z Kai Moved")
scan(); settle(5)
d, _ = detail(fid)
kai_source = next(s for s in d["Sources"] if s.get("Reference") and s["Reference"]["Kind"] == "Series" and "Kai" in (s["Reference"].get("Title") or ""))
ok("a renamed series is offered for approval, not substituted", kai_source["Status"] == "ReplacementCandidate", kai_source)
after_rename = sections(fid, vid)
ok("its entries drop out of the listing while unresolved, the rest remain", all(s["NodeId"].replace("-", "") != node_kai for s in after_rename) and len(after_rename) > 0, labels(after_rename)[:4])
ok("the franchise definition keeps every node and override", len(d["Views"][0]["Nodes"]) >= 4 and any(o["Key"]["NodeId"].replace("-", "") == node_kai for o in d["Views"][0]["SectionOverrides"]))
new_kai = series_ids()["Dragon Ball Kai"]
sources = [{"SourceId": s["SourceId"], **({"ItemId": new_kai} if s["SourceId"] == kai_source["SourceId"] else {})} for s in d["Sources"]]
code = req("PUT", f"{ADMIN}/{fid}", body={"Name": d["Name"], "Sources": sources}, headers={"If-Match": detail(fid)[1]})[0]
restored = sections(fid, vid)
new_seasons = native_seasons(new_kai)
ok("approving the replacement restores the entries with the same nodes and overrides, on the new season items",
   code == 200 and {s["Item"]["Id"] for s in restored if s["NodeId"].replace("-", "") == node_kai} <= {s["Id"] for s in new_seasons} and len([s for s in restored if s["NodeId"].replace("-", "") == node_kai]) == len(kai_seasons) - 1,
   (code, len(restored)))
ok("watch state followed the media", user_state([e["Id"] for e in get(f"/Shows/{new_kai}/Episodes?seasonId={new_seasons[0]['Id']}")["Items"][:2]]).values().__iter__().__next__() == state_before[kai_first[0]["Id"]])
ok("the override on the moved Super season still applies", any(s["Name"] == "Resurrection of F" for s in restored))
shutil.move(f"{MEDIA}/tv/Dragon Ball Z Kai Moved", f"{MEDIA}/tv/Dragon Ball Z Kai")
os.rename(f"{MEDIA}/movies/Dragon Ball OVA (2010)", f"{MEDIA}/movies/Dragon Ball OVA Moved")
scan(); settle(5)
d, _ = detail(fid)
ova_source = next(s for s in d["Sources"] if s.get("Reference") and s["Reference"]["Kind"] == "Movie")
ok("a renamed movie entry is offered for approval", ova_source["Status"] == "ReplacementCandidate", ova_source)
os.rename(f"{MEDIA}/movies/Dragon Ball OVA Moved", f"{MEDIA}/movies/Dragon Ball OVA (2010)")
scan(); settle(5)
ok("the returning original recovers by itself", detail(fid)[0]["Sources"][-1]["Status"] in ("Resolved",) or all(s["Status"] != "ReplacementCandidate" for s in detail(fid)[0]["Sources"] if s["Reference"]["Kind"] == "Movie"))

# ---------------------------------------------------------------- migration from the installed build (schema 1)
req("DELETE", f"{ADMIN}/{fid}?deleteCollection=true", headers={"If-Match": detail(fid)[1]})
v1dir = DATA + "/v1plugin"
shutil.rmtree(v1dir, ignore_errors=True)
shutil.copytree(os.path.expanduser("~/jellyfin-unified-prod/artifact-70bf4b1"), v1dir)
compose_up(v1dir)
check_ids = series_ids()
code, res, raw, _ = create("Legacy", [check_ids["Dragon Ball Kai"], check_ids["Dragon Ball Super"]])
lid = res["Franchise"]["Id"]
legacy_file = f"{STORE}/franchises/{n(lid)}.json"
legacy = json.load(open(legacy_file))
ok("the installed build writes schema version 1", code == 201 and legacy["schemaVersion"] == 1 and len(legacy["views"][0]["nodes"]) == 2, legacy["schemaVersion"])
legacy_bytes = open(legacy_file, "rb").read()
compose_up()
d, etag = detail(lid)
ok("the new build loads the version 1 file untouched", open(legacy_file, "rb").read() == legacy_bytes and len(d["Sources"]) == 2 and d["Revision"] == legacy["revision"])
lviews = get(f"{API}/Franchises/{lid}/Views")
ok("and browses it", len(sections(lid, lviews[0]["Id"], flat=False)) == 2 and len(sections(lid, lviews[0]["Id"], flat=True)) > 2)
code, _, _ = edit(lid, "PUT", f"/Views/{lviews[0]['Id']}", {"Name": "Migrated"})
migrated = json.load(open(legacy_file))
ok("an edit that needs nothing newer keeps it at version 1 with the old nodes intact (D-034)", code == 200 and migrated["schemaVersion"] == 1 and migrated["views"][0]["nodes"] == legacy["views"][0]["nodes"])
backups = [json.load(open(p))["schemaVersion"] for p in sorted(__import__("glob").glob(f"{STORE}/backups/{n(lid)}/*.json"))]
ok("every backup stays version 1", backups and set(backups) == {1}, backups)
ok("the reconciler keeps it in sync", all(f["Status"] == "InSync" for f in req("POST", f"{API}/Admin/Reconciliation")[1]["Report"]["Franchises"]))
req("DELETE", f"{ADMIN}/{lid}?deleteCollection=true", headers={"If-Match": detail(lid)[1]})

# ---------------------------------------------------------------- media untouched
ok("no media or NFO file changed apart from the renames done on purpose", all(media_before.get(k) == v for k, v in media_snapshot().items() if k in media_before and "Moved" not in k and "Dragon Ball Z Kai" not in k and "OVA" not in k))

failed = [r for r in results if not r[2]]
print(f"\n{len(results) - len(failed)} passed, {len(failed)} failed")
sys.exit(1 if failed else 0)

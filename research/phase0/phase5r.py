"""Remediation acceptance for the Phase 4-5 review (P5-R, D-034). Isolated instance only, synthetic media.

Needs run_phase5r.sh. Check names carry the finding they cover.
"""
import json, sys, time

from testlib import ADMIN, API, STORE, check, create, detail, get, items, jf, make_user, media_snapshot, box, members, n, req, results, series_ids

T = "P5R"


def ok(name, cond, detail_=""):
    check(T, name, cond, detail_)


def tl(fid, vid, order="manual", start=0, limit=200, token="admin", if_revision=None):
    q = f"?startIndex={start}&limit={limit}&order={order}" + (f"&ifRevision={if_revision}" if if_revision else "")
    code, body, raw, _ = req("GET", f"{API}/Franchises/{fid}/Views/{vid}/Timeline{q}", token)
    return body if code == 200 else code


def timeline(fid, vid, order="manual", token="admin"):
    page = tl(fid, vid, order, token=token)
    return page["Items"] if isinstance(page, dict) else page


def ids_of(entries):
    return [n(e["Item"]["Id"]) for e in entries]


def edit(fid, method, path, body=None):
    d, etag = detail(fid)
    code, res, raw, _ = req(method, f"{ADMIN}/{fid}{path}", body=body, headers={"If-Match": etag})
    return code, res, raw


def new_franchise(name, series_names):
    ids = series_ids()
    code, res, raw, _ = create(name, [ids[s] for s in series_names])
    assert code == 201, raw[:300]
    fid = res["Franchise"]["Id"]
    return fid, get(f"{API}/Franchises/{fid}/Views")[0]["Id"]


def sections(fid, vid, token="admin"):
    return get(f"{API}/Franchises/{fid}/Views/{vid}/Sections?presentation=flat&limit=200", token)["Items"]


def native_eps(series, token="admin"):
    return items(f"IncludeItemTypes=Episode&ParentId={series}&SortBy=ParentIndexNumber,IndexNumber&Fields=PremiereDate")


def add_item(fid, vid, item, anchor=None):
    body = {"Type": "item", "ItemId": item}
    if anchor:
        body.update(anchor)
    return edit(fid, "POST", f"/Views/{vid}/Nodes", body)


def schema_of(fid):
    with open(f"{STORE}/franchises/{n(fid)}.json") as f:
        raw = f.read()
    return json.loads(raw)["schemaVersion"], '"ordering"' in raw or '"entryOverrides"' in raw


ids = series_ids()
movies = {m["Name"]: m["Id"] for m in items("IncludeItemTypes=Movie")}
movie_a, movie_b = movies["Fixture Movie A"], movies["Fixture Movie B"]
libraries = {v["Name"]: v["ItemId"] for v in get("/Library/VirtualFolders")}
media_before = media_snapshot()
yearly, multi, twin_a, twin_b = ids["Year Seasons"], ids["Multi File"], ids["Twin A"], ids["Twin B"]

# ---------------------------------------------------------------- P5-H-1 seasons numbered by year
fid, vid = new_franchise("Years", ["Year Seasons", "Twin A"])
ye, te = native_eps(yearly), native_eps(twin_a)
ok("Jellyfin numbers the seasons 2019 and 2020", sorted({e["ParentIndexNumber"] for e in ye}) == [2019, 2020], [e.get("ParentIndexNumber") for e in ye])
flat = sections(fid, vid)
ok("flat sections: the year seasons keep their own node's place, before the next node", [s.get("SeasonNumber") for s in flat] == [2019, 2020, 1], [s.get("SeasonNumber") for s in flat])
expect = [n(e["Id"]) for e in ye] + [n(e["Id"]) for e in te]
ok("manual timeline: year seasons then the next series", ids_of(timeline(fid, vid)) == expect)
ok("chronological timeline holds the same entries", sorted(ids_of(timeline(fid, vid, "chronological"))) == sorted(expect))
code, _, raw = add_item(fid, vid, movie_a, {"AnchorSeriesItemId": yearly, "AnchorSeason": 2020, "AnchorEpisode": 1, "AnchorPlacement": "Before"})
order = ids_of(timeline(fid, vid))
ok("an anchor accepts a year season: the movie sits before 2020 episode 1", code == 200 and order.index(n(movie_a)) == order.index(n(ye[2]["Id"])) - 1, (code, raw[:200]))
node = n(detail(fid)[0]["Views"][0]["Nodes"][0]["Id"])
code, _, raw = edit(fid, "PUT", f"/Views/{vid}/Overrides", {"NodeId": node, "SeasonNumber": 2019, "DisplayName": "Nineteen", "Position": 0.5})
ok("a section override accepts a year season", code == 200 and any(s.get("Name") == "Nineteen" for s in sections(fid, vid)), (code, raw[:200]))
code, _, raw = edit(fid, "PUT", f"/Views/{vid}/EntryOverrides", {"NodeId": node, "Season": 2020, "Episode": 2, "Hidden": True})
ok("an entry override accepts a year season", code == 200 and n(ye[3]["Id"]) not in ids_of(timeline(fid, vid)), (code, raw[:200]))
code, _, raw = edit(fid, "POST", f"/Views/{vid}/Nodes", {"Type": "season", "ItemId": yearly, "SeasonNumber": 2019})
ok("a season node accepts a year season", code == 200, (code, raw[:200]))

# ---------------------------------------------------------------- P5-M-1 multi-episode file
mf = native_eps(multi)
file_ep = next(e for e in mf if e.get("IndexNumber") == 5)
print(f"INFO multi file: IndexNumber {file_ep.get('IndexNumber')} IndexNumberEnd {file_ep.get('IndexNumberEnd')} name {file_ep.get('Name')}")
ok("Jellyfin reads the file as episodes 5 to 6", file_ep.get("IndexNumberEnd") == 6, file_ep.get("IndexNumberEnd"))
mfid, mvid = new_franchise("Multi", ["Multi File"])
add_item(mfid, mvid, movie_a, {"AnchorSeriesItemId": multi, "AnchorSeason": 1, "AnchorEpisode": 6, "AnchorPlacement": "Before"})
add_item(mfid, mvid, movie_b, {"AnchorSeriesItemId": multi, "AnchorSeason": 1, "AnchorEpisode": 6, "AnchorPlacement": "After"})
order = ids_of(timeline(mfid, mvid))
fi = order.index(n(file_ep["Id"]))
ok("'before episode 6' lands before the file, 'after 6' after it", order[fi - 1] == n(movie_a) and order[fi + 1] == n(movie_b) and len(order) == 7, [order.index(n(movie_a)), fi, order.index(n(movie_b))])
mnode = n(detail(mfid)[0]["Views"][0]["Nodes"][0]["Id"])
code, _, raw = edit(mfid, "PUT", f"/Views/{mvid}/EntryOverrides", {"NodeId": mnode, "Season": 1, "Episode": 6, "Hidden": True})
ok("an override on episode 6 addresses the file", code == 200 and n(file_ep["Id"]) not in ids_of(timeline(mfid, mvid)), (code, raw[:200]))
edit(mfid, "PUT", f"/Views/{mvid}/EntryOverrides", {"NodeId": mnode, "Season": 1, "Episode": 6})

# ---------------------------------------------------------------- P5-M-2 hiding a whole series
hid, hvid = new_franchise("Hide", ["Twin A", "Twin B"])
hnode = n(detail(hid)[0]["Views"][0]["Nodes"][0]["Id"])
code, _, _ = edit(hid, "PUT", f"/Views/{hvid}/Overrides", {"NodeId": hnode, "Hidden": True})
flat = sections(hid, hvid)
grouped = get(f"{API}/Franchises/{hid}/Views/{hvid}/Sections?presentation=grouped&limit=50")["Items"]
code404 = req("GET", f"{API}/Franchises/{hid}/Views/{hvid}/Sections/{hnode}/Items?season=1")[0]
tids = ids_of(timeline(hid, hvid))
ok("a series hidden as a whole is gone from flat sections, grouped sections, its season list and the timeline",
   code == 200 and all(n(s["NodeId"]) != hnode for s in flat) and all(n(s["NodeId"]) != hnode for s in grouped) and code404 == 404 and not set(tids) & {n(e["Id"]) for e in te}, (len(flat), len(grouped), code404))

# ---------------------------------------------------------------- P5-M-3 hosts by real state
anc, avid = new_franchise("Anchors", ["Twin A"])
add_item(anc, avid, movie_a, {"AnchorSeriesItemId": twin_a, "AnchorSeason": 9, "AnchorEpisode": 1})
ok("an anchor to a season that does not exist leaves the movie in a section", any(s["Kind"] == "Item" for s in sections(anc, avid)))
ok("and at the end of the timeline", ids_of(timeline(anc, avid))[-1] == n(movie_a))
code, _, _ = edit(anc, "PUT", f"/Views/{avid}/Nodes/{n(detail(anc)[0]['Views'][0]['Nodes'][-1]['Id'])}/Anchor", {"SeriesItemId": twin_a, "Season": 1, "Episode": 1, "Placement": "After"})
goer_id, goer = make_user("moviegoer", [libraries["Movies"]])
secs = sections(anc, avid, goer)
ok("a user without the series library still gets the movie as a section and a timeline entry",
   code == 200 and [s["Kind"] for s in secs] == ["Item"] and ids_of(timeline(anc, avid, token=goer)) == [n(movie_a)], [s["Kind"] for s in secs])

# ---------------------------------------------------------------- P5-M-4 schema stays put
sid, svid = new_franchise("Schema", ["Twin B"])
before = schema_of(sid)
ok("a franchise of series only is schema 1 and has no schema 3 members", before == (1, False), before)
cid = n(detail(sid)[0]["CollectionId"])
req("DELETE", f"/Items/{cid}")
rev_before = detail(sid)[0]["Revision"]
for _ in range(60):
    time.sleep(1)
    if box(cid):
        break
ok("the deleted collection is recreated by reconciliation (same planned ID)", bool(box(cid)), cid)
time.sleep(3)
ok("reconciliation recreated it without migrating the file", schema_of(sid) == (1, False), schema_of(sid))
req("PUT", f"{ADMIN}/{sid}", body={"Name": "Schema Renamed", "Sources": [{"SourceId": s["SourceId"]} for s in detail(sid)[0]["Sources"]]}, headers={"If-Match": detail(sid)[1]})
ok("a plain edit keeps schema 1", schema_of(sid) == (1, False), schema_of(sid))
add_item(sid, svid, movie_b)
ok("adding an item raises it to schema 2 only", schema_of(sid) == (2, False), schema_of(sid))

# ---------------------------------------------------------------- P5-M-5 unnumbered seasons
code1, _, raw1 = edit(fid, "POST", f"/Views/{vid}/Nodes", {"Type": "season", "ItemId": yearly, "SeasonNumber": -1})
code2, _, raw2 = edit(fid, "PUT", f"/Views/{vid}/Overrides", {"NodeId": node, "SeasonNumber": -1, "Position": 1.0})
ok("new references to an unnumbered season are refused with a reason", code1 == 400 and code2 == 400 and "Unnumbered" in raw1, (code1, code2, raw1[:160]))

# ---------------------------------------------------------------- P5-L-7 partial anchors
code, _, raw = add_item(fid, vid, movie_b, {"AnchorSeason": 1})
ok("a partial anchor is refused, not ignored", code == 400 and "anchor" in raw.lower(), (code, raw[:200]))

# ---------------------------------------------------------------- P5-Q-1 anchor-only series
qid, qvid = new_franchise("AnchorOnly", ["Twin A"])
add_item(qid, qvid, movie_a, {"AnchorSeriesItemId": twin_b, "AnchorSeason": 1, "AnchorEpisode": 1})
req("POST", f"{ADMIN}/{qid}/Sync")
cid_q = n(detail(qid)[0]["CollectionId"])
got = {i for _, i in members(cid_q)}
ok("a series that is only an anchor target is not a member of the collection", got == {n(twin_a), n(movie_a)}, got)

# ---------------------------------------------------------------- P5-M-6 / P5-L-2 revisions and permission changes
first = tl(fid, vid)
rev = first["Revision"]
ok("a page reports a revision and accepts it back", bool(rev) and isinstance(tl(fid, vid, if_revision=rev), dict))
edit(fid, "PUT", f"/Views/{vid}", {"Name": "Years renamed"})
ok("after an edit the old revision answers 412", tl(fid, vid, if_revision=rev) == 412)
ok("and the new revision is accepted", isinstance(tl(fid, vid, if_revision=tl(fid, vid)["Revision"]), dict))

viewer_id, viewer = make_user("viewer", [libraries["Shows"]])
lab, lvid = new_franchise("Lab", ["Twin A", "Twin B"])
cached = tl(lab, lvid, token=viewer)
want_a = [n(e["Id"]) for e in te]
ok("the viewer sees every Twin A episode first", isinstance(cached, dict) and set(want_a) <= set(ids_of(cached["Items"])))
policy = next(u for u in get("/Users") if u["Id"] == viewer_id)["Policy"]
req("POST", f"/Users/{viewer_id}/Policy", body={**policy, "BlockedTags": ["blockme"]})
after_policy = tl(lab, lvid, token=viewer)
ok("a policy change shows at once: the blocked episode is gone with no waiting", isinstance(after_policy, dict) and want_a[2] not in ids_of(after_policy["Items"]) and all(e["Item"] for e in after_policy["Items"]), after_policy if isinstance(after_policy, int) else len(after_policy["Items"]))
ok("and the viewer's old revision is stale", tl(lab, lvid, token=viewer, if_revision=cached["Revision"]) == 412)
nxt = req("GET", f"{API}/Franchises/{lab}/Views/{lvid}/Timeline/Next", viewer)
ok("Next carries a revision and an item", nxt[0] == 200 and nxt[1].get("Revision") and nxt[1]["Item"], nxt[2][:160])

# ---------------------------------------------------------------- media untouched
changed = [k for k, v in media_snapshot().items() if k in media_before and media_before[k] != v]
ok("no media or NFO file changed", not changed, changed[:3])

failed = [r for r in results if not r[2]]
print(f"\n{len(results) - len(failed)} passed, {len(failed)} failed")
sys.exit(1 if failed else 0)

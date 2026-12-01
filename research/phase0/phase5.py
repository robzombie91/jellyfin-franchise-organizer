"""Phase 5 acceptance: ordering and chronological timelines. Isolated instance only.

Dragon Ball Z Kai and Super (NFO copies, synthetic video) are the main franchise; synthetic fixtures give identical
dates, missing dates, 3,120 dated episodes, 250+ seasons and an unnumbered season. Needs run_phase5.sh.
"""
import concurrent.futures, os, shutil, statistics, sys, time

from testlib import (ADMIN, API, DATA, MEDIA, check, create, detail, get, items, jf, make_user, media_snapshot, n, req, restart, results,
                     scan, series_ids)

T = "P5"


def ok(name, cond, detail_=""):
    check(T, name, cond, detail_)


def settle(seconds=8):
    jf.wait_scan()
    time.sleep(seconds)


def tl(fid, vid, order=None, start=0, limit=50, token="admin"):
    q = f"?startIndex={start}&limit={limit}" + (f"&order={order}" if order else "")
    code, body, raw, _ = req("GET", f"{API}/Franchises/{fid}/Views/{vid}/Timeline{q}", token)
    return body if code == 200 else code


def timeline(fid, vid, order=None, size=200, token="admin", stop=None):
    out, start = [], 0
    while True:
        page = tl(fid, vid, order, start, size, token)
        if isinstance(page, int):
            return page
        out += page["Items"]
        start += size
        if start >= page["TotalRecordCount"] or (stop and start >= stop):
            return out


def ids_of(entries):
    return [n(e["Item"]["Id"]) for e in entries]


def edit(fid, method, path, body=None):
    d, etag = detail(fid)
    code, res, raw, _ = req(method, f"{ADMIN}/{fid}{path}", body=body, headers={"If-Match": etag})
    return code, res, raw


def native_eps(series):
    return items(f"IncludeItemTypes=Episode&ParentId={series}&SortBy=ParentIndexNumber,IndexNumber&Fields=PremiereDate")


def day(entry):
    return (entry.get("Date") or "")[:10]


def dated_sorted(entries):
    days = [day(e) for e in entries if e.get("Date")]
    return days == sorted(days)


def new_franchise(name, series_names):
    ids = series_ids()
    code, res, raw, _ = create(name, [ids[s] for s in series_names])
    assert code == 201, raw[:300]
    fid = res["Franchise"]["Id"]
    return fid, get(f"{API}/Franchises/{fid}/Views")[0]["Id"]


def add_item(fid, vid, item):
    code, _, raw = edit(fid, "POST", f"/Views/{vid}/Nodes", {"Type": "item", "ItemId": item})
    assert code == 200, raw[:300]
    d = detail(fid)[0]
    return n(d["Views"][0]["Nodes"][-1]["Id"])


def node_ids(fid):
    return [(n(x["Id"]), x.get("Type"), x) for x in detail(fid)[0]["Views"][0]["Nodes"]]


# ---------------------------------------------------------------- setup
ids = series_ids()
kai, sup = ids["Dragon Ball Kai"], ids["Dragon Ball Super"]
movies = {m["Name"]: m["Id"] for m in items("IncludeItemTypes=Movie")}
movie_a, movie_b = movies["Fixture Movie A"], movies["Fixture Movie B"]
libraries = {v["Name"]: v["ItemId"] for v in get("/Library/VirtualFolders")}
viewer_id, viewer = make_user("viewer", [libraries["Shows"]])
media_before = media_snapshot()
kai_eps, sup_eps = native_eps(kai), native_eps(sup)
print(f"INFO episodes: Kai {len(kai_eps)}, Super {len(sup_eps)}; wrestling and fixtures present: {sorted(k for k in ids if k.startswith(('Wrestle', 'Twin', 'Undated', 'Never', 'Many')))}")

# ---------------------------------------------------------------- Dragon Ball: manual and chronological
fid, vid = new_franchise("Dragon Ball", ["Dragon Ball Kai", "Dragon Ball Super"])
node_a, node_b = add_item(fid, vid, movie_a), add_item(fid, vid, movie_b)
manual = timeline(fid, vid, "manual")
expect = [n(e["Id"]) for e in kai_eps] + [n(e["Id"]) for e in sup_eps] + [n(movie_a), n(movie_b)]
ok("manual timeline: every episode of both series in season and episode order, then the movies", ids_of(manual) == expect, (len(manual), len(expect)))
ok("entries are Jellyfin's own items with the user's watch state", all(e["Item"].get("UserData") is not None for e in manual[:20]))

played = [kai_eps[0]["Id"], kai_eps[1]["Id"]]
for p in played:
    req("POST", f"/UserPlayedItems/{p}")
nxt = req("GET", f"{API}/Franchises/{fid}/Views/{vid}/Timeline/Next?order=manual")
ok("next entry is the first unplayed one in the chosen order", nxt[0] == 200 and n(nxt[1]["Item"]["Id"]) == n(kai_eps[2]["Id"]) and nxt[1]["Index"] == 2, nxt[2][:200])

chrono = timeline(fid, vid, "chronological")
ok("chronological timeline holds the same entries", sorted(ids_of(chrono)) == sorted(expect))
ok("dates never go backwards", dated_sorted(chrono))
at = ids_of(chrono).index(n(movie_a))
ok("a movie lands between individual episodes by its date",
   chrono[at - 1]["Kind"] == "Episode" and chrono[at + 1]["Kind"] == "Episode" and day(chrono[at - 1]) <= "2013-03-30" <= day(chrono[at + 1]), (day(chrono[at - 1]), day(chrono[at + 1])))
ok("date sources are reported", {e["DateSource"] for e in chrono} <= {"Jellyfin", "Inherited", "Override", "None"} and chrono[at]["DateSource"] == "Jellyfin")

# anchors: movie B between two Kai episodes in the manual order
season_eps = {}
for e in kai_eps:
    season_eps.setdefault(e["ParentIndexNumber"], []).append(e)
season = next(s for s, v in sorted(season_eps.items()) if s >= 1 and len(v) >= 3)
after = season_eps[season][1]
code, _, raw = edit(fid, "PUT", f"/Views/{vid}/Nodes/{node_b}/Anchor", {"SeriesItemId": kai, "Season": season, "Episode": after["IndexNumber"], "Placement": "After"})
manual = timeline(fid, vid, "manual")
mi = ids_of(manual).index(n(movie_b))
ok("an anchored movie sits right after its episode", code == 200 and n(manual[mi - 1]["Item"]["Id"]) == n(after["Id"]) and n(manual[mi + 1]["Item"]["Id"]) == n(season_eps[season][2]["Id"]), (code, raw[:200]))
ok("the total is unchanged and nothing repeats", len(manual) == len(expect) and len(set(ids_of(manual))) == len(manual))
for start, want in ((mi - 1, n(after["Id"])), (mi, n(movie_b)), (mi + 1, n(season_eps[season][2]["Id"]))):
    page = tl(fid, vid, "manual", start, 1)
    ok(f"page boundary at {start} returns exactly that entry", [n(e["Item"]["Id"]) for e in page["Items"]] == [want] and page["Items"][0]["Index"] == start)
trio = tl(fid, vid, "manual", mi - 1, 3)
ok("a page spanning the inserted movie keeps order", [n(e["Item"]["Id"]) for e in trio["Items"]] == [n(after["Id"]), n(movie_b), n(season_eps[season][2]["Id"])])
secs = get(f"{API}/Franchises/{fid}/Views/{vid}/Sections?presentation=flat&limit=200")["Items"]
ok("the anchored movie is not a separate section", all(s["Kind"] != "Item" or n(s["Item"]["Id"]) != n(movie_b) for s in secs))
kai_node = next(x for x in node_ids(fid) if x[1] == "series" or x[2].get("SourceId"))[0] if False else n(detail(fid)[0]["Views"][0]["Nodes"][0]["Id"])
listing = get(f"{API}/Franchises/{fid}/Views/{vid}/Sections/{kai_node}/Items?season={season}&limit=200")["Items"]
ok("the season's listing shows it among the episodes", [n(e["Id"]) for e in listing][:3] == [n(season_eps[season][0]["Id"]), n(after["Id"]), n(movie_b)] or n(movie_b) in [n(e["Id"]) for e in listing])
chrono = timeline(fid, vid, "chronological")
cb = ids_of(chrono).index(n(movie_b))
ok("in chronological order the movie's own date wins over its anchor", day(chrono[cb]) == "2015-04-18" and chrono[cb]["DateSource"] == "Jellyfin" and day(chrono[cb - 1]) <= "2015-04-18" <= day(chrono[cb + 1]))

# date corrections and hidden entries
first = kai_eps[0]
fs, fe = first["ParentIndexNumber"], first["IndexNumber"]
code, _, _ = edit(fid, "PUT", f"/Views/{vid}/EntryOverrides", {"NodeId": kai_node, "Season": fs, "Episode": fe, "Date": "2020-01-01T00:00:00Z"})
corrected = timeline(fid, vid, "chronological")
ci = ids_of(corrected).index(n(first["Id"]))
ok("a date correction moves one entry and marks it", code == 200 and corrected[ci]["DateSource"] == "Override" and day(corrected[ci - 1]) <= "2020-01-01" <= day(corrected[ci + 1] if ci + 1 < len(corrected) else corrected[ci]) and ci > len(corrected) - 400, (ci, len(corrected)))
ok("Jellyfin's own date is untouched", get(f"/Items/{first['Id']}")["PremiereDate"][:10] == first["PremiereDate"][:10])
ok("the manual order ignores dates", ids_of(timeline(fid, vid, "manual")) == ids_of(manual))
edit(fid, "PUT", f"/Views/{vid}/EntryOverrides", {"NodeId": kai_node, "Season": fs, "Episode": fe})
ok("clearing the correction restores the position", ids_of(timeline(fid, vid, "chronological")) == ids_of(chrono))
code, _, _ = edit(fid, "PUT", f"/Views/{vid}/EntryOverrides", {"NodeId": kai_node, "Season": fs, "Episode": fe, "Hidden": True})
ok("a hidden episode leaves both orders", code == 200 and n(first["Id"]) not in ids_of(timeline(fid, vid, "manual")) and n(first["Id"]) not in ids_of(timeline(fid, vid, "chronological")))
edit(fid, "PUT", f"/Views/{vid}/EntryOverrides", {"NodeId": kai_node, "Season": fs, "Episode": fe})
ok("and returns when cleared", len(timeline(fid, vid, "manual")) == len(expect))
# A correction that must survive reference recovery below.
edit(fid, "PUT", f"/Views/{vid}/EntryOverrides", {"NodeId": kai_node, "Season": fs, "Episode": fe, "Date": "2020-01-01T00:00:00Z"})

# ---------------------------------------------------------------- the chronology lab: ties, missing dates, conflicting positions
lab, lvid = new_franchise("Lab", ["Twin A", "Twin B", "Undated Show", "Never Dated"])


def eps(name):
    return [n(e["Id"]) for e in native_eps(series_ids()[name])]


a, b, u, nd = eps("Twin A"), eps("Twin B"), eps("Undated Show"), eps("Never Dated")
lab_chrono = timeline(lab, lvid, "chronological")
want = [u[0], u[1], u[2], a[0], b[0], a[1], b[1], a[2], b[2], u[3], nd[0], nd[1]]
ok("missing dates inherit from the previous episode; identical dates break by node order; undated entries come last", ids_of(lab_chrono) == want, [(day(e), e["DateSource"]) for e in lab_chrono])
ok("inherited and missing dates are labelled", [e["DateSource"] for e in lab_chrono[:3]] == ["Jellyfin", "Inherited", "Inherited"] and all(e["DateSource"] == "None" for e in lab_chrono[-2:]))
repeat = [ids_of(timeline(lab, lvid, "chronological")) for _ in range(3)]
ok("repeated requests give the identical order", all(r == want for r in repeat))
lab_nodes = [x[0] for x in node_ids(lab)]
edit(lab, "POST", f"/Views/{lvid}/Nodes/{lab_nodes[1]}/Move", {"Index": 0})
swapped = ids_of(timeline(lab, lvid, "chronological"))
ok("moving a node swaps identical-date ties and nothing else", swapped == [u[0], u[1], u[2], b[0], a[0], b[1], a[1], b[2], a[2], u[3], nd[0], nd[1]], swapped[:6])
edit(lab, "POST", f"/Views/{lvid}/Nodes/{lab_nodes[1]}/Move", {"Index": 1})
man = ids_of(timeline(lab, lvid, "manual"))
ok("manual order follows the view", man == a + b + u + nd)
# Conflicting positions: 0.1 + 0.2 and 0.3 are the same position, so the earlier node wins.
node_b_id = lab_nodes[1]
node_u_id = lab_nodes[2]
edit(lab, "PUT", f"/Views/{lvid}/Overrides", {"NodeId": node_b_id, "SeasonNumber": 1, "Position": 0.1 + 0.2})
edit(lab, "PUT", f"/Views/{lvid}/Overrides", {"NodeId": node_u_id, "SeasonNumber": 1, "Position": 0.3})
tie = ids_of(timeline(lab, lvid, "manual"))
ok("equal positions (0.1+0.2 vs 0.3) tie by node order, not by floating-point noise", tie == a + b + u + nd, tie[:3])
edit(lab, "PUT", f"/Views/{lvid}/Overrides", {"NodeId": node_b_id, "SeasonNumber": 1, "Position": 0.3000001})
later = ids_of(timeline(lab, lvid, "manual"))
ok("a position a hair larger orders after", later == a + u + b + nd, later[:3])

# ---------------------------------------------------------------- scale: thousands of entries
big, bvid = new_franchise("Wrestling", ["Wrestle Weekly", "Wrestle Friday"])
t0 = time.perf_counter()
first_page = tl(big, bvid, "chronological", 0, 50)
cold = (time.perf_counter() - t0) * 1000
total = first_page["TotalRecordCount"]
ok("the wrestling franchise holds thousands of entries", total == 3120, total)
for order in ("chronological", "manual"):
    everything = timeline(big, bvid, order, 200)
    ok(f"{order}: every page of 200 together gives each entry exactly once", len(everything) == total and len(set(ids_of(everything))) == total)
    ok(f"{order}: positions run 0..{total - 1} without gaps", [e["Index"] for e in everything] == list(range(total)))
    if order == "chronological":
        ok("chronological: dates never go backwards over 3,120 entries", dated_sorted(everything))
    for size in (50, 7, 1):
        stop = 3120 if size == 50 else 300
        pages = timeline(big, bvid, order, size, stop=stop)
        ok(f"{order}: pages of {size} reproduce the same sequence", ids_of(pages) == ids_of(everything)[:len(pages)] and len(pages) >= min(stop, total))
    reference = ids_of(everything)
warm = []
for i in range(40):
    start = (i * 773) % (total - 50)
    t0 = time.perf_counter()
    tl(big, bvid, "chronological", start, 50)
    warm.append((time.perf_counter() - t0) * 1000)
print(f"INFO timeline of {total}: cold first page {cold:.0f} ms; warm pages median {statistics.median(warm):.0f} ms, p95 {sorted(warm)[int(len(warm) * .95)]:.0f} ms, max {max(warm):.0f} ms")
ok("S-1: a page of 50 over 3,120 entries takes under 300 ms warm", sorted(warm)[int(len(warm) * .95)] < 300, max(warm))
t0 = time.perf_counter()
req("GET", f"{API}/Franchises/{big}/Views/{bvid}/Timeline/Next")
print(f"INFO next-entry over {total}: {(time.perf_counter() - t0) * 1000:.0f} ms")
with concurrent.futures.ThreadPoolExecutor(8) as pool:
    concurrent_pages = list(pool.map(lambda s: ids_of(tl(big, bvid, "chronological", s, 50)["Items"]), range(0, 400, 50)))
ok("parallel requests agree with the sequential ones", [x for p in concurrent_pages for x in p] == ids_of(timeline(big, bvid, "chronological", 200))[:400])

# ---------------------------------------------------------------- phase 4 follow-ups: many seasons, unnumbered season
many, mvid = new_franchise("Many", ["Many Seasons"])
many_id = series_ids()["Many Seasons"]
native_seasons = get(f"/Shows/{many_id}/Seasons")["Items"]
flat = get(f"{API}/Franchises/{many}/Views/{mvid}/Sections?presentation=flat&limit=200&startIndex=0")
ok("more than 200 seasons: the flat list holds every one", flat["TotalRecordCount"] == len(native_seasons) and len(native_seasons) > 200, (flat["TotalRecordCount"], len(native_seasons)))
tail = get(f"{API}/Franchises/{many}/Views/{mvid}/Sections?presentation=flat&limit=200&startIndex=200")["Items"]
ok("the second page continues without gaps", len(tail) == len(native_seasons) - 200)
unknown = [s for s in native_seasons if s.get("IndexNumber") is None]
print(f"INFO native seasons {len(native_seasons)}; unnumbered {len(unknown)}")
if unknown:
    keyed = [s for s in tail if s.get("SeasonNumber", 0) < 0]
    ok("an unnumbered season is kept, after the numbered ones", len(keyed) == len(unknown) and flat["Items"][0].get("SeasonNumber") is not None, keyed)
    many_node = n(detail(many)[0]["Views"][0]["Nodes"][0]["Id"])
    loose = get(f"{API}/Franchises/{many}/Views/{mvid}/Sections/{many_node}/Items?season=-1&limit=10")
    ok("its episode is listed", loose["TotalRecordCount"] == 1)
man_many = timeline(many, mvid, "manual")
ok("the timeline includes every episode, the unnumbered one too", len(man_many) == len(native_eps(many_id)) == 251, (len(man_many), len(native_eps(many_id))))

# ---------------------------------------------------------------- permissions
vt = timeline(fid, vid, "manual", token=viewer)
ok("a user without the Movies library gets the timeline without the movies", isinstance(vt, list) and len(vt) == len(expect) - 2 and all(e["Kind"] == "Episode" for e in vt), (len(vt) if isinstance(vt, list) else vt))
policy = next(u_ for u_ in get("/Users") if u_["Id"] == viewer_id)["Policy"]
req("POST", f"/Users/{viewer_id}/Policy", body={**policy, "BlockedTags": ["blockme"]})
lab_view = timeline(lab, lvid, "chronological", token=viewer)
native_a = {n(e["Id"]) for e in get(f"/Items?userId={viewer_id}&Recursive=true&IncludeItemTypes=Episode&ParentId={series_ids()['Twin A']}", viewer)["Items"]}
ok("a blocked-tag episode is left out exactly as natively", isinstance(lab_view, list) and a[2] not in ids_of(lab_view) and a[2] not in native_a and len(lab_view) == len(want) - 1, (len(lab_view) if isinstance(lab_view, list) else lab_view))
ok("hidden items are not counted for the user", tl(fid, vid, "manual", 0, 1, viewer)["TotalRecordCount"] == len(expect) - 2)

# ---------------------------------------------------------------- persistence
keep = {"dbz_m": ids_of(timeline(fid, vid, "manual")), "dbz_c": ids_of(timeline(fid, vid, "chronological")), "lab": ids_of(timeline(lab, lvid, "chronological")),
        "big": ids_of(timeline(big, bvid, "chronological", 200))}
restart(); settle()
ok("every ordering is identical after a restart", keep == {"dbz_m": ids_of(timeline(fid, vid, "manual")), "dbz_c": ids_of(timeline(fid, vid, "chronological")), "lab": ids_of(timeline(lab, lvid, "chronological")),
                                                            "big": ids_of(timeline(big, bvid, "chronological", 200))})

# ---------------------------------------------------------------- reference recovery
before_pairs = [(e.get("SeasonNumber"), e.get("Episode"), e["Kind"], e["NodeId"]) for e in timeline(fid, vid, "manual")]
os.rename(f"{MEDIA}/tv/Dragon Ball Z Kai", f"{MEDIA}/tv/Dragon Ball Z Kai Moved")
scan(); settle(5)
d, _ = detail(fid)
kai_source = next(s for s in d["Sources"] if s.get("Reference") and (s["Reference"].get("Title") or "").startswith("Dragon Ball Kai"))
ok("a renamed series is a replacement candidate", kai_source["Status"] == "ReplacementCandidate", kai_source["Status"])
during = timeline(fid, vid, "manual")
ok("its episodes leave the timeline; the anchored movie stands at its own position", len(during) == len(sup_eps) + 2 and n(movie_b) in ids_of(during), len(during))
new_kai = series_ids()["Dragon Ball Kai"]
sources = [{"SourceId": s["SourceId"], **({"ItemId": new_kai} if s["SourceId"] == kai_source["SourceId"] else {})} for s in d["Sources"]]
code = req("PUT", f"{ADMIN}/{fid}", body={"Name": d["Name"], "Sources": sources}, headers={"If-Match": detail(fid)[1]})[0]
after_pairs = [(e.get("SeasonNumber"), e.get("Episode"), e["Kind"], e["NodeId"]) for e in timeline(fid, vid, "manual")]
ok("after approval the same structure returns on the new items: same nodes, seasons, episodes and order", code == 200 and after_pairs == before_pairs)
restored = timeline(fid, vid, "manual")
mi = ids_of(restored).index(n(movie_b))
ok("the anchor is back in place", n(restored[mi - 1]["Item"]["Id"]) in [n(e["Id"]) for e in native_eps(new_kai)] and restored[mi - 1]["Episode"] == after["IndexNumber"])
ok("the date correction survived", any(e["DateSource"] == "Override" for e in timeline(fid, vid, "chronological")))
ok("watch state followed the media", timeline(fid, vid, "manual")[0]["Item"]["UserData"]["Played"] is True)

# ---------------------------------------------------------------- media untouched
changed = [k for k, v in media_snapshot().items() if k in media_before and media_before[k] != v and "Moved" not in k and "Dragon Ball Z Kai" not in k]
ok("no media or NFO file changed apart from the deliberate rename", not changed, changed[:3])

failed = [r for r in results if not r[2]]
print(f"\n{len(results) - len(failed)} passed, {len(failed)} failed")
sys.exit(1 if failed else 0)

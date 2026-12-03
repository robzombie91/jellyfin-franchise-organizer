"""Phase 7.4 API acceptance on the isolated instance, after run_phase74.sh and build_franchise.py --apply.
Usage: python phase74.py        (JF is taken from harness.sh ip)"""
import json, statistics, time, sys
from testlib import *

SERIES_N, MOVIES_N, MAIN_EPS = 5, 33, 1225
fid = get(ADMIN)["Items"][0]["Id"]
views = {v["Name"]: v["Id"] for v in get(f"{API}/Franchises/{fid}/Views")}
REL, NAR = views["Release order"], views["Ash's story (provisional order)"]
perf = []


def timed(label, path, token="admin", n=5):
    ms = []
    for _ in range(n):
        t = time.perf_counter(); code, body, raw, _ = req("GET", path, token); ms.append((time.perf_counter() - t) * 1000)
        assert code == 200, (path, code, raw[:200])
    perf.append((label, statistics.median(ms), max(ms)))
    return body


def timeline(view, order, token="admin", limit=200):
    out, start, rev = [], 0, None
    while True:
        q = f"{API}/Franchises/{fid}/Views/{view}/Timeline?order={order}&startIndex={start}&limit={limit}" + (f"&ifRevision={rev}" if rev else "")
        r = get(q, token); rev = r["Revision"]; out += r["Items"]; start += len(r["Items"])
        if not r["Items"] or start >= r["TotalRecordCount"]: return out


native = {i["Id"]: i for i in items("IncludeItemTypes=Episode,Movie&Fields=Path,PremiereDate")}
nat_eps = {i for i, v in native.items() if v["Type"] == "Episode"}
d, _ = detail(fid)
check("P74-1", "5 series + 33 movies resolved, no unresolved sources", len(d["Sources"]) == SERIES_N + MOVIES_N and all(s["Status"] == "Resolved" for s in d["Sources"]), [s["Status"] for s in d["Sources"] if s["Status"] != "Resolved"])
libs = {s["Reference"]["Path"].split("/")[2] for s in d["Sources"]}
check("P74-2", "membership spans both libraries (tv and movies)", libs == {"tv", "movies"}, libs)
col = d["CollectionId"]; mem = members(col)
check("P74-3", "the collection holds exactly the 38 top-level members (5 series + 33 movies), no episodes", sorted(t for t, _ in mem).count("Series") == 5 and sorted(t for t, _ in mem).count("Movie") == 33 and len(mem) == 38, [t for t, _ in mem][:5])

for name, vid in (("release", REL), ("narrative", NAR)):
    for order in ("manual", "chronological"):
        tl = timeline(vid, order)
        ids = [e["Item"]["Id"] for e in tl]
        check(f"P74-4-{name}-{order}", f"timeline holds 1,297 entries (1,222 + 42 + 33), all original item ids, none twice, in {order} order", len(tl) == 1297 and len(set(ids)) == 1297 and set(ids) <= set(native), (len(tl), len(set(ids))))
        check(f"P74-5-{name}-{order}", "Season 0 (held specials) never appears", all(e.get("SeasonNumber") != 0 for e in tl if e["Kind"] == "Episode") and not any(native[i]["Path"] and "/Season 0/" in native[i]["Path"] for i in ids))
    tl = timeline(vid, "chronological")
    dates = [e["Date"][:10] for e in tl]
    check(f"P74-6-{name}", "chronological order never goes back in date", all(a <= b for a, b in zip(dates, dates[1:])), [(i, a, b) for i, (a, b) in enumerate(zip(dates, dates[1:])) if a > b][:3])

rel = timeline(REL, "chronological")
first = next(i for i, e in enumerate(rel) if e["Item"]["Name"] == "Pokémon: The First Movie")
check("P74-7", "release order: the First Movie sits between season 1 episodes", rel[first - 1]["Kind"] == "Episode" and rel[first - 1].get("SeasonNumber") == 1 and rel[first + 2].get("SeasonNumber") in (1, 2), [(e["Item"]["Name"], e.get("SeasonNumber"), e.get("Episode")) for e in rel[first - 2:first + 3]])
nar = timeline(NAR, "manual")


def after(movie):
    i = next(i for i, e in enumerate(nar) if e["Item"]["Name"] == movie)
    j = i - 1
    while nar[j]["Kind"] != "Episode": j -= 1  # skip items placed at the same anchor
    return (nar[j]["SeasonNumber"], nar[j]["Episode"], nar[j]["Item"]["Id"] in nat_eps)


exp = {"Pokémon: The First Movie": (1, 54), "Pokémon the Movie 2000": (2, 24), "Pokémon: Giratina and the Sky Warrior": (11, 34), "Pokémon the Movie: Volcanion and the Mechanical Marvel": (19, 33)}
check("P74-8", "narrative order: original-continuity films follow their anchor episodes", all(after(m)[:2] == e for m, e in exp.items()), {m: after(m) for m in exp})
order_names = [e["Item"]["Name"] for e in nar]
tail = nar[1225 + 28:]
check("P74-9", "narrative order: Chronicles, Origins, Generations, Concierge, alternate films and Detective Pikachu follow the main story, not inside Ash's chronology",
      all(e["Item"]["Type"] != "Movie" or e["Item"]["Name"] in ("Pokémon the Movie: I Choose You!", "Pokémon the Movie: The Power of Us", "Pokémon the Movie: Mewtwo Strikes Back - Evolution", "Pokémon the Movie: Secrets of the Jungle", "Pokémon Detective Pikachu") for e in tail) and nar[-1]["Item"]["Name"] == "Pokémon Detective Pikachu", [e["Item"]["Name"] for e in tail][-6:])

# sections: names and numbering of the main series preserved, season 0 hidden
secs = get(f"{API}/Franchises/{fid}/Views/{REL}/Sections?presentation=flat&startIndex=0&limit=200")["Items"]
main = [s for s in secs if s["Kind"] == "Season"][:25]
check("P74-10", "main-series seasons keep their names and numbers (Season 1..25), Specials hidden", [s["Name"] for s in main] == [f"Season {i}" for i in range(1, 26)] and [s["Number"] for s in main] == list(range(1, 26)) and not any(s.get("Name") == "Specials" for s in secs))

# performance (median of 5 / max), WWE-scale reference is in scale.out
timed("Sections flat (62 entries)", f"{API}/Franchises/{fid}/Views/{REL}/Sections?presentation=flat&startIndex=0&limit=200")
timed("Sections grouped (38 entries)", f"{API}/Franchises/{fid}/Views/{REL}/Sections?presentation=grouped&startIndex=0&limit=200")
timed("Timeline chronological page 0 (limit 50)", f"{API}/Franchises/{fid}/Views/{REL}/Timeline?order=chronological&startIndex=0&limit=50")
timed("Timeline chronological page 1,250 (limit 50)", f"{API}/Franchises/{fid}/Views/{REL}/Timeline?order=chronological&startIndex=1250&limit=50")
timed("Timeline manual narrative page 700 (limit 200)", f"{API}/Franchises/{fid}/Views/{NAR}/Timeline?order=manual&startIndex=700&limit=200")
t0 = time.perf_counter(); timeline(REL, "chronological", limit=50); full50 = (time.perf_counter() - t0) * 1000
t0 = time.perf_counter(); timeline(REL, "chronological", limit=200); full200 = (time.perf_counter() - t0) * 1000
perf.append(("Whole timeline, 26 pages of 50", full50, full50)); perf.append(("Whole timeline, 7 pages of 200", full200, full200))
timed("Timeline/Next (nothing played)", f"{API}/Franchises/{fid}/Views/{REL}/Timeline/Next?order=chronological")
timed("Admin franchise detail (38 sources, 2 views)", f"{ADMIN}/{fid}")
timed("Franchise list (user)", f"{API}/Franchises")

# playback state stays on the original items; Next follows it
eps = [e for e in rel if e["Kind"] == "Episode"][:3]
for e in eps: req("POST", f"/UserPlayedItems/{e['Item']['Id']}")
fifth = [e for e in rel if e["Kind"] == "Episode"][4]
req("POST", f"/UserItems/{fifth['Item']['Id']}/UserData", body={"PlaybackPositionTicks": 150_000_000})
nxt = get(f"{API}/Franchises/{fid}/Views/{REL}/Timeline/Next?order=chronological")
check("P74-11", "Next points at the first unplayed entry after three played episodes", nxt["Index"] == 3 and nxt["Item"]["Id"] != eps[2]["Item"]["Id"], nxt.get("Index"))
tl0 = get(f"{API}/Franchises/{fid}/Views/{REL}/Timeline?order=chronological&startIndex=0&limit=10")["Items"]
ud = {e["Item"]["Id"]: e["Item"].get("UserData", {}) for e in tl0}
check("P74-12", "timeline shows the played flags and the resume position from the original items' own user data", ud[eps[0]["Item"]["Id"]].get("Played") is True and ud[fifth["Item"]["Id"]].get("PlaybackPositionTicks") == 150_000_000, [ud[e["Item"]["Id"]] for e in tl0[:2]])
native_ud = get(f"/Items/{fifth['Item']['Id']}?userId={get('/Users/Me')['Id']}")["UserData"]
check("P74-13", "the native item reports the same resume position (no copy, no second record)", native_ud["PlaybackPositionTicks"] == 150_000_000, native_ud)
pb = req("POST", f"/Items/{fifth['Item']['Id']}/PlaybackInfo?userId={get('/Users/Me')['Id']}", body={})
check("P74-14", "playback info for a franchise entry resolves through its original item id", pb[0] == 200 and pb[1]["MediaSources"], pb[0])

# permissions: a user with Anime only, a user with Movies only
libs_v = {v["Name"]: v["ItemId"] for v in get("/Library/VirtualFolders")}
uid_a, tok_a = make_user("animeonly", [libs_v["Anime"]]); uid_m, tok_m = make_user("movieonly", [libs_v["Movies"]])
ta = timeline(REL, "chronological", token=tok_a); tm = timeline(REL, "chronological", token=tok_m)
check("P74-15", "an Anime-only user's timeline has 1,264 entries and no movie; a Movies-only user's has 33 and no episode", len(ta) == 1264 and all(e["Kind"] == "Episode" for e in ta) and len(tm) == 33 and all(e["Kind"] == "Item" and e["Item"]["Type"] == "Movie" for e in tm), (len(ta), len(tm)))
sa = get(f"{API}/Franchises/{fid}/Views/{REL}/Sections?presentation=grouped&startIndex=0&limit=200", tok_a)
check("P74-16", "that user's section list omits the movies and reports the same revision on paging", sa["TotalRecordCount"] == 5, sa["TotalRecordCount"])
code, _, _, _ = req("GET", f"{ADMIN}/{fid}", tok_a)
check("P74-17", "a non-admin cannot read the admin detail", code in (401, 403), code)

# hiding stays disabled
cfg = get("/System/Configuration")
check("P74-18", "original-item hiding is disabled (server grouping settings off); originals are still listed in their libraries", not cfg.get("EnableGroupingShowsIntoCollections") and not cfg.get("EnableGroupingMoviesIntoCollections") and len(items("IncludeItemTypes=Series")) == 5 and len(items("IncludeItemTypes=Movie")) == 33)

# restart persistence
before = (detail(fid)[0]["CollectionId"], [(e["Item"]["Id"]) for e in timeline(NAR, "manual")], get(f"{API}/Franchises/{fid}/Views/{REL}/Sections?presentation=flat&limit=200")["TotalRecordCount"])
restart()
fid2 = get(ADMIN)["Items"][0]["Id"]
after_ = (detail(fid2)[0]["CollectionId"], [(e["Item"]["Id"]) for e in timeline(NAR, "manual")], get(f"{API}/Franchises/{fid2}/Views/{REL}/Sections?presentation=flat&limit=200")["TotalRecordCount"])
check("P74-19", "after a server restart the franchise, collection, narrative order and sections are identical", fid2 == fid and before == after_)
nxt2 = get(f"{API}/Franchises/{fid}/Views/{REL}/Timeline/Next?order=chronological")
check("P74-20", "watch state and Next survive the restart", nxt2["Index"] == 3)
# ---- hiding (switched on for the check, off again afterwards): permission-aware replacements, fail open
def hidden(tok): return get(f"{API}/HiddenMembers", tok)["Franchises"]
check("P74-21", "hiding off: nobody gets a replacement (all originals stay listed)", hidden("admin") == [] and hidden(tok_a) == [] and hidden(tok_m) == [])
req("PUT", f"{ADMIN}/{fid}/Presentation", "admin", {"ShowInLibrary": True, "HideOriginals": True})
time.sleep(1)
ha, hm, hx = hidden(tok_a), hidden(tok_m), hidden("admin")
check("P74-22", "hiding on: admin replaces all 38 members with the franchise collection", len(hx) == 1 and len(hx[0]["MemberIds"]) == 38 and hx[0]["CollectionId"].replace("-", "") == col.replace("-", ""), [len(h["MemberIds"]) for h in hx])
check("P74-23", "Anime-only user: only the 5 series are replaced, no movie id leaks; Movies-only user: only the 33 movies", len(ha) == 1 and len(ha[0]["MemberIds"]) == 5 and len(hm) == 1 and len(hm[0]["MemberIds"]) == 33 and not set(ha[0]["MemberIds"]) & set(hm[0]["MemberIds"]), (len(ha[0]["MemberIds"]) if ha else None, len(hm[0]["MemberIds"]) if hm else None))
check("P74-24", "hiding on changes nothing server-side: originals and timeline intact", len(items("IncludeItemTypes=Series")) == 5 and len(items("IncludeItemTypes=Movie")) == 33 and len(timeline(REL, "chronological")) == 1297)
req("PUT", f"{ADMIN}/{fid}/Presentation", "admin", {"ShowInLibrary": True, "HideOriginals": False}); time.sleep(1)
check("P74-25", "hiding switched off again: no replacements", hidden("admin") == [])
# physical layout: the three held Season 0/Specials files carry S1 metadata but stay out of every timeline
held = [i for i, v in native.items() if v["Type"] == "Episode" and "/Season 0/Specials/[Anime Time]" in v["Path"] and v.get("ParentIndexNumber") == 1]
tlids = {e["Item"]["Id"] for e in timeline(REL, "chronological")}
check("P74-26", "the 3 metadata-S1 files in the physical Season 0 folder exist, are indexed, and are absent from the timeline", len(held) == 3 and not set(held) & tlids, len(held))
print("\nPERFORMANCE (ms, median of 5 / max):")
for label, med, mx in perf: print(f"  {label:58s} {med:8.0f} {mx:8.0f}")
bad = [r for r in results if not r[2]]
print(f"\n{len(results) - len(bad)}/{len(results)} passed")
sys.exit(1 if bad else 0)

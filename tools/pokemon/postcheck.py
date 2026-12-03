#!/usr/bin/env python3
"""Read-only post-migration check against Jellyfin (GET only), run after the supervised scan. Prints PASS/FAIL per check, exit 1 on any FAIL.

 1. every migrated destination exists in Jellyfin exactly once, with the intended type (Movie / Episode) and TMDb id
    (movies: the item's own id; episodes: the series' id), and for episodes the intended season and episode numbers
 2. no item remains at a migrated source path (finalized) and no TMDb id appears twice among the migrated movies (no duplicate indexing)
 3. the held files are still indexed where they were (same path, nothing moved)
 4. the playback records captured in the pre-migration export are unchanged (Played, PlayCount, PlaybackPositionTicks) for the same item ids

usage: postcheck.py --plan PLANDIR --mapping mapping.csv --export ~/pokemon-export/pokemon_items.json [--url http://localhost:8096] [--sources-removed]
Key file as for the export script (~/.config/jfu/jellyfin-key).
"""
import argparse, csv, json, os, re, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from export_pokemon_items import Client, load_key


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--plan", required=True); ap.add_argument("--mapping", required=True); ap.add_argument("--export", required=True)
    ap.add_argument("--url", default="http://localhost:8096"); ap.add_argument("--key-file", default="~/.config/jfu/jellyfin-key")
    ap.add_argument("--sources-removed", action="store_true", help="finalize was run: expect no item at any migrated source path")
    a = ap.parse_args()
    c = Client(a.url, load_key(a.key_file))
    plan = json.load(open(os.path.join(a.plan, "plan.json"), encoding="utf-8"))
    old = json.load(open(a.export, encoding="utf-8"))
    uid = next(iter(old["users"]))
    items = {}
    for kind in ("Movie", "Episode", "Series"):
        for it in c.items(uid, Recursive="true", IncludeItemTypes=kind):
            items.setdefault(it.get("Path"), []).append(it)
    series = {it["Id"]: it for v in items.values() for it in v if it["Type"] == "Series"}
    fails = 0

    def check(ok, msg):
        nonlocal fails
        print(("PASS " if ok else "FAIL ") + msg); fails += (not ok)

    if not any(items.get(r["dest"]) for r in plan["rows"]) and all(items.get(r["source"]) for r in plan["rows"] if r["source"] in {i.get("Path") for i in old["users"][uid]["items"]}):
        print("NOTE  the index is identical to the pre-migration state: no library scan has processed the changes yet (scan the Anime and Movies libraries, then run this again)")
    tmdb_movies = []
    for r in plan["rows"]:
        found = items.get(r["dest"], [])
        if len(found) != 1:
            check(False, f"{len(found)} items at {r['dest']}"); continue
        it = found[0]; pid = it.get("ProviderIds") or {}
        if r["tmdb_type"] == "movie":
            tmdb_movies.append(r["tmdb_id"])
            check(it["Type"] == "Movie" and pid.get("Tmdb") == r["tmdb_id"], f"movie {os.path.basename(r['dest'])}: type={it['Type']} tmdb={pid.get('Tmdb')} (want {r['tmdb_id']})")
        else:
            m = re.search(r"S(\d+)E(\d+)", r["dest"]); sp = (series.get(it.get("SeriesId")) or {}).get("ProviderIds", {})
            ok = (it["Type"] == "Episode" and sp.get("Tmdb") == r["tmdb_id"] and it.get("ParentIndexNumber") == int(m.group(1)) and it.get("IndexNumber") == int(m.group(2)))
            check(ok, f"episode {os.path.basename(r['dest'])}: season/episode={it.get('ParentIndexNumber')}/{it.get('IndexNumber')} series tmdb={sp.get('Tmdb')} (want S{m.group(1)}E{m.group(2)}, {r['tmdb_id']})")
    check(len(tmdb_movies) == len(set(tmdb_movies)), "no TMDb id used twice among the migrated movies")
    if a.sources_removed:
        left = [r["source"] for r in plan["rows"] if items.get(r["source"])]
        check(not left, f"no item remains at a migrated source path ({len(left)} left)")
    oldmap = {i["Id"]: i for i in old["users"][uid]["items"]}
    oldpaths = {i.get("Path") for i in oldmap.values()}
    # Files in a folder named "Shorts" are treated by Jellyfin as extras and were never indexed as episodes; only files that WERE indexed
    # before the migration are expected to be indexed now.
    held = [(r, os.path.join(plan["source_root"], r["source"])) for r in csv.DictReader(open(a.mapping, encoding="utf-8")) if r["action"] == "hold"]
    expected = [(r, p) for r, p in held if p in oldpaths]
    miss = [r["source"] for r, p in expected if not items.get(p)]
    check(not miss, f"all {len(expected)} held files that were indexed before are still indexed in place" + (f" (missing: {miss[:3]})" if miss else ""))
    print(f"INFO  {len(held) - len(expected)} held files were not in the index before the migration either (not expected now)")
    for item_id, o in oldmap.items():
        ud = o.get("UserData") or {}
        if not (ud.get("Played") or ud.get("PlaybackPositionTicks")): continue
        now = next((x for v in items.values() for x in v if x["Id"] == item_id), None)
        nu = (now or {}).get("UserData") or {}
        same = now is not None and all(nu.get(k) == ud.get(k) for k in ("Played", "PlayCount", "PlaybackPositionTicks"))
        check(same, f"playback record unchanged: {o.get('Name')} (played={ud.get('Played')}, position={ud.get('PlaybackPositionTicks')})")
    print("RESULT:", "ALL CHECKS PASSED" if not fails else f"{fails} CHECK(S) FAILED")
    sys.exit(1 if fails else 0)


if __name__ == "__main__":
    main()

#!/usr/bin/env python3
"""Classifies the exported watched/resume state (from export_pokemon_items.py) as recoverable or ambiguous. Offline; reads files only.

Why: Jellyfin keys an episode's playback state by series + season number + episode number. Files that share a (season, episode)
pair share ONE record, so an item reporting "played" may only mean that another item with the same numbers was played.
  nothing   no user has any state on the item: nothing to restore
  unique    its (season, episode) pair is used by one item only: the state really belongs to this item, restorable by identity
  ambiguous the pair is shared and at least one sharer has state: the owner cannot be determined from Jellyfin's data
  genuine   a real main-series episode (S1E44/45/48 ...) that other files collided with: keep its state where it is, it never moves
Movies have their own key (provider ID or path) and are classified "unique" unless two share a TMDb ID.

usage: analyze_state.py EXPORT/pokemon_items.json --mapping tools/pokemon/mapping.csv --out EXPORT/state_classification.csv
"""
import argparse, collections, csv, json, os


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("export"); ap.add_argument("--mapping", required=True); ap.add_argument("--out", required=True)
    ap.add_argument("--series-root", default="/mnt/disk1/Anime/Pokemon/")
    a = ap.parse_args()
    data = json.load(open(a.export, encoding="utf-8"))
    moved = {os.path.join(a.series_root, r["source"]): r for r in csv.DictReader(open(a.mapping, encoding="utf-8"))}
    rows = []
    for uid, u in data["users"].items():
        eps = [i for i in u["items"] if i["Type"] in ("Episode", "Video") and (i.get("Path") or "").startswith(a.series_root)]
        groups = collections.defaultdict(list)
        for i in eps:
            if i.get("ParentIndexNumber") is not None and i.get("IndexNumber") is not None:
                groups[(i["ParentIndexNumber"], i["IndexNumber"])].append(i)
        has_state = lambda i: bool((i.get("UserData") or {}).get("Played") or (i.get("UserData") or {}).get("PlaybackPositionTicks"))
        for i in u["items"]:
            if i["Type"] not in ("Episode", "Video", "Movie"):
                continue
            path = i.get("Path") or ""
            key = (i.get("ParentIndexNumber"), i.get("IndexNumber"))
            g = groups.get(key, []) if i["Type"] != "Movie" else []
            m = moved.get(path)
            ud = i.get("UserData") or {}
            if not has_state(i) and not any(has_state(x) for x in g):
                cls = "nothing"
            elif len(g) <= 1:
                cls = "unique"
            elif m is None and "/Season 0/" not in path:
                cls = "genuine"   # a main-series episode that other files shared its numbers with
            else:
                cls = "ambiguous"
            rows.append({"user": u["name"], "class": cls, "id": i["Id"], "name": i.get("Name"), "key": f"S{key[0]}E{key[1]}" if g else "", "sharers": len(g),
                         "played": ud.get("Played"), "positionTicks": ud.get("PlaybackPositionTicks"), "playCount": ud.get("PlayCount"), "lastPlayed": ud.get("LastPlayedDate"),
                         "path": path, "destination": (m or {}).get("dest", ""), "mappingGroup": (m or {}).get("group", "")})
    with open(a.out, "w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0])); w.writeheader(); w.writerows(rows)
    print(collections.Counter((r["user"], r["class"]) for r in rows))
    print("ambiguous items (decide by hand, or accept losing the state):", sum(r["class"] == "ambiguous" for r in rows))


if __name__ == "__main__":
    main()

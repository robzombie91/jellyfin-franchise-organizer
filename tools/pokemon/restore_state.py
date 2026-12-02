#!/usr/bin/env python3
"""Restores watched/resume state onto the new Jellyfin items after a migration (Phase 7.1). Dry run unless --apply. NOT RUN YET.

Matching is by verified media identity, never by name: export row (old path) -> migration plan row (same source path; its destination
file re-hashed to the same sha256 as the source) -> the Jellyfin item whose Path is exactly the destination. Only items classified
"unique" by analyze_state.py are restored; "ambiguous" ones (shared season/episode key) are reported and skipped, "genuine" ones never moved.
The only write is POST /UserItems/{id}/UserData (played, play count, resume position, last played, favorite) for the same user.
Same API key handling as export_pokemon_items.py (file ~/.config/jfu/jellyfin-key mode 600 or JELLYFIN_API_KEY).

usage: restore_state.py --export pokemon_items.json --classification state_classification.csv --plan PLANDIR --url http://localhost:8096 [--apply]
"""
import argparse, csv, json, os, sys, urllib.error, urllib.parse, urllib.request
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from export_pokemon_items import load_key


def call(url, key, method, path, query=None, body=None):
    req = urllib.request.Request(url.rstrip("/") + path + ("?" + urllib.parse.urlencode(query) if query else ""), method=method,
                                 data=None if body is None else json.dumps(body).encode(), headers={"Authorization": f'MediaBrowser Token="{key}"', "Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            raw = r.read()
            return json.loads(raw) if raw else None
    except urllib.error.HTTPError as e:
        sys.exit(f"{method} {path} -> HTTP {e.code}")


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--export", required=True); ap.add_argument("--classification", required=True); ap.add_argument("--plan", required=True)
    ap.add_argument("--url", default="http://localhost:8096"); ap.add_argument("--key-file", default="~/.config/jfu/jellyfin-key"); ap.add_argument("--apply", action="store_true")
    a = ap.parse_args()
    key = load_key(a.key_file)
    plan = json.load(open(os.path.join(a.plan, "plan.json"), encoding="utf-8"))
    bysrc = {r["source"]: r for r in plan["rows"]}
    export = json.load(open(a.export, encoding="utf-8"))
    users = {u["name"]: uid for uid, u in export["users"].items()}
    items = {(uid, i["Id"]): i for uid, u in export["users"].items() for i in u["items"]}
    todo, skipped = [], {"ambiguous": 0, "genuine": 0, "not-moved": 0, "nothing": 0}
    for c in csv.DictReader(open(a.classification, encoding="utf-8")):
        if c["class"] in ("ambiguous", "genuine", "nothing"):
            skipped[c["class"]] += 1; continue
        row = bysrc.get(c["path"])
        if not row:
            skipped["not-moved"] += 1; continue
        old = items[(users[c["user"]], c["id"])]
        todo.append((users[c["user"]], c["user"], old, row))
    print("restorable:", len(todo), "skipped:", skipped)
    paths = {}                                      # one paged read of the current library: exact Path -> item id (the API has no Path filter)
    start = 0
    while todo:
        page = call(a.url, key, "GET", "/Items", {"userId": todo[0][0], "Recursive": "true", "IncludeItemTypes": "Movie,Episode,Video", "Fields": "Path", "StartIndex": start, "Limit": 500})
        for it in page["Items"]:
            paths.setdefault(it.get("Path"), []).append(it["Id"])
        start += len(page["Items"])
        if not page["Items"] or start >= page["TotalRecordCount"]: break
    for uid, uname, old, row in todo:
        ud = old.get("UserData") or {}
        found = paths.get(row["dest"], [])
        if len(found) != 1:
            print(f"SKIP {uname}: {os.path.basename(row['dest'])}: {len(found)} items at the destination path (library scan finished?)"); continue
        body = {"Played": ud.get("Played", False), "PlayCount": ud.get("PlayCount", 0), "PlaybackPositionTicks": ud.get("PlaybackPositionTicks", 0), "IsFavorite": ud.get("IsFavorite", False)}
        if ud.get("LastPlayedDate"): body["LastPlayedDate"] = ud["LastPlayedDate"]
        print(("APPLY " if a.apply else "would apply ") + f"{uname}: {os.path.basename(row['dest'])} <- {body}")
        if a.apply:
            call(a.url, key, "POST", f"/UserItems/{found[0]}/UserData", {"userId": uid}, body)

if __name__ == "__main__":
    main()

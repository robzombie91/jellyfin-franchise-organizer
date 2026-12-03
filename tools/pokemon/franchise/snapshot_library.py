#!/usr/bin/env python3
"""Read-only (GET) snapshot of the Pokémon items in the production library: the five series with every season/episode, and the 33 migrated
movies/specials, with names, provider IDs, dates and runtimes. Used to build a synthetic isolated test library; it never writes to Jellyfin.
Key file as for export_pokemon_items.py. Output stays out of Git: tools/pokemon/franchise/snapshot.json (mode 600)."""
import argparse, json, os, sys
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
from export_pokemon_items import Client, load_key

SERIES_MARKS = ("/Pokemon", "Pokémon Chronicles", "Pokémon Origins", "Pokémon Generations", "Pokémon Concierge")


def main():
    ap = argparse.ArgumentParser(); ap.add_argument("--url", default="http://localhost:8096"); ap.add_argument("--key-file", default="~/.config/jfu/jellyfin-key")
    ap.add_argument("--plan", default="~/pokemon-migration/plan/plan.json"); ap.add_argument("--out", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "snapshot.json"))
    a = ap.parse_args()
    c = Client(a.url, load_key(a.key_file)); uid = c.get("/Users")[0]["Id"]
    F = "Path,ProviderIds,PremiereDate,ProductionYear,RunTimeTicks,Overview,OriginalTitle"

    def paged(**q):
        start, out = 0, []
        while True:
            p = c.get("/Items", userId=uid, Recursive="true", Fields=F, StartIndex=start, Limit=500, **q)
            out += p["Items"]; start += len(p["Items"])
            if not p["Items"] or start >= p["TotalRecordCount"]: return out

    snap = {"series": [], "movies": []}
    for s in paged(IncludeItemTypes="Series"):
        if not any(m in (s.get("Path") or "") for m in SERIES_MARKS): continue
        eps = paged(IncludeItemTypes="Episode", ParentId=s["Id"])
        snap["series"].append({"name": s["Name"], "path": s["Path"], "tmdb": s["ProviderIds"].get("Tmdb"), "tvdb": s["ProviderIds"].get("Tvdb"), "year": s.get("ProductionYear"), "premiere": (s.get("PremiereDate") or "")[:10], "overview": s.get("Overview"),
                               "episodes": [{"season": e.get("ParentIndexNumber"), "episode": e.get("IndexNumber"), "name": e["Name"], "date": (e.get("PremiereDate") or "")[:10], "minutes": round((e.get("RunTimeTicks") or 0) / 6e8, 1), "file": os.path.basename(e.get("Path") or "")} for e in eps]})
        print(s["Name"], len(eps), "episodes")
    plan = json.load(open(os.path.expanduser(a.plan)))
    want = {r["dest"] for r in plan["rows"] if r["tmdb_type"] == "movie"}
    for m in paged(IncludeItemTypes="Movie"):
        if m.get("Path") in want:
            snap["movies"].append({"name": m["Name"], "tmdb": m["ProviderIds"].get("Tmdb"), "imdb": m["ProviderIds"].get("Imdb"), "date": (m.get("PremiereDate") or "")[:10], "year": m.get("ProductionYear"), "minutes": round((m.get("RunTimeTicks") or 0) / 6e8, 1), "overview": m.get("Overview"), "folder": os.path.basename(os.path.dirname(m["Path"])), "file": os.path.basename(m["Path"])})
    print(len(snap["movies"]), "movies")
    fd = os.open(a.out, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "w", encoding="utf-8") as f: json.dump(snap, f, ensure_ascii=False, indent=1)
    print("written", a.out)


if __name__ == "__main__":
    main()

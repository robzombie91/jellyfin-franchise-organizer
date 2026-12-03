#!/usr/bin/env python3
"""Phase 7.6 diagnostic: read-only (GET) snapshot of the sources of the production franchise named by --franchise (default Digimon), in the
same format as snapshot_library.py, so research/phase0/fixtures_pokemon.py can rebuild them synthetically in the isolated instance.
Also records the franchise document (views, nodes, anchors) for replication. Writes only tools/pokemon/franchise/snapshot_<name>.json (mode 600, gitignored)."""
import argparse, json, os, sys
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
from export_pokemon_items import Client, load_key


def main():
    ap = argparse.ArgumentParser(); ap.add_argument("--url", default="http://localhost:8096"); ap.add_argument("--key-file", default="~/.config/jfu/jellyfin-key"); ap.add_argument("--franchise", default="Digimon")
    a = ap.parse_args()
    c = Client(a.url, load_key(a.key_file)); uid = c.get("/Users")[0]["Id"]
    f = next(x for x in c.get("/FranchiseOrganizer/Admin/Franchises")["Items"] if x["Name"] == a.franchise)
    doc = c.get(f"/FranchiseOrganizer/Admin/Franchises/{f['Id']}")
    F = "Path,ProviderIds,PremiereDate,ProductionYear,RunTimeTicks,Overview"
    snap = {"series": [], "movies": [], "document": {"Views": doc["Views"], "Sources": [{k: s.get(k) for k in ("SourceId", "ItemId")} for s in doc["Sources"]]}}
    for s in doc["Sources"]:
        it = c.get(f"/Items/{s['ItemId']}", userId=uid, Fields=F)
        if it["Type"] == "Series":
            start, eps = 0, []
            while True:
                p = c.get("/Items", userId=uid, Recursive="true", Fields=F, StartIndex=start, Limit=500, IncludeItemTypes="Episode", ParentId=it["Id"])
                eps += p["Items"]; start += len(p["Items"])
                if not p["Items"] or start >= p["TotalRecordCount"]: break
            snap["series"].append({"name": it["Name"], "path": it["Path"], "tmdb": it["ProviderIds"].get("Tmdb"), "tvdb": it["ProviderIds"].get("Tvdb"), "year": it.get("ProductionYear"), "premiere": (it.get("PremiereDate") or "")[:10], "overview": it.get("Overview"), "source_id": s["SourceId"], "item_id": it["Id"],
                                   "episodes": [{"season": e.get("ParentIndexNumber"), "episode": e.get("IndexNumber"), "name": e["Name"], "date": (e.get("PremiereDate") or "")[:10], "minutes": round((e.get("RunTimeTicks") or 0) / 6e8, 1), "file": os.path.basename(e["Path"])} for e in eps]})
        else:
            snap["movies"].append({"name": it["Name"], "tmdb": it["ProviderIds"].get("Tmdb"), "imdb": it["ProviderIds"].get("Imdb"), "date": (it.get("PremiereDate") or "")[:10], "year": it.get("ProductionYear"), "minutes": round((it.get("RunTimeTicks") or 0) / 6e8, 1), "overview": it.get("Overview"), "folder": os.path.basename(os.path.dirname(it["Path"])), "file": os.path.basename(it["Path"]), "source_id": s["SourceId"], "item_id": it["Id"]})
    out = os.path.join(os.path.dirname(os.path.abspath(__file__)), f"snapshot_{a.franchise.lower()}.json")
    fd = os.open(out, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "w", encoding="utf-8") as fh: json.dump(snap, fh, ensure_ascii=False, indent=1)
    print({s["name"]: len(s["episodes"]) for s in snap["series"]}, [m["name"] + " " + m["date"] for m in snap["movies"]], "->", out)


main()

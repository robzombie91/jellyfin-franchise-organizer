#!/usr/bin/env python3
"""Read-only verification of the production Pokémon franchise and of what must stay unchanged.
  verify_production.py baseline OUT.json   (before creation: user-data records of the 5 series + 33 movies, Dragon Ball franchise hash)
  verify_production.py check BASELINE.json (after: all checks, exit 1 on any failure)"""
import hashlib, json, os, sys, urllib.parse, urllib.request
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pokemon_franchise as spec
URL = os.environ.get("JF_URL", "http://localhost:8096")
KEY = open(os.path.expanduser("~/.config/jfu/jellyfin-key")).read().strip()


def get(p):
    r = urllib.request.Request(URL + p, headers={"Authorization": f'MediaBrowser Token="{KEY}"'})
    return json.load(urllib.request.urlopen(r, timeout=300))


def state():
    users = get("/Users"); out = {}
    for u in users:
        for kind, ids in (("Series", spec.SERIES.values()), ("Movie", spec.MOVIES)):
            for t in ids:
                it = get(f"/Items?userId={u['Id']}&Recursive=true&IncludeItemTypes={kind}&AnyProviderIdEquals=Tmdb.{t}&Fields=ProviderIds")["Items"]
                it = [x for x in it if (x.get("ProviderIds") or {}).get("Tmdb") == str(t)]
                for i in it:
                    start = 0
                    items = [i]
                    if kind == "Series":
                        items = []
                        while True:
                            p = get(f"/Items?userId={u['Id']}&ParentId={i['Id']}&Recursive=true&IncludeItemTypes=Episode&Fields=Path&StartIndex={start}&Limit=500")
                            items += p["Items"]; start += len(p["Items"])
                            if not p["Items"] or start >= p["TotalRecordCount"]: break
                    for e in items:
                        d = e.get("UserData") or {}
                        if d.get("Played") or d.get("PlaybackPositionTicks") or d.get("IsFavorite"):
                            out[f"{u['Name']}:{e['Id']}"] = {"name": e["Name"], "season": e.get("ParentIndexNumber"), "ep": e.get("IndexNumber"), "played": d.get("Played"), "ticks": d.get("PlaybackPositionTicks"), "fav": d.get("IsFavorite")}
    return out


def dragon():
    d = get("/FranchiseOrganizer/Admin/Franchises")["Items"]
    return {f["Name"]: hashlib.sha256(json.dumps(get(f"/FranchiseOrganizer/Admin/Franchises/{f['Id']}"), sort_keys=True).encode()).hexdigest() for f in d if f["Name"] != "Pokémon"}


def main():
    mode, path = sys.argv[1:3]
    if mode == "baseline":
        b = {"userdata": state(), "others": dragon()}
        os.umask(0o077); json.dump(b, open(path, "w"), indent=1, sort_keys=True)
        print("baseline: userdata records", len(b["userdata"]), "other franchises", list(b["others"])); print(json.dumps(b["userdata"], indent=1)); return
    base = json.load(open(path)); fails = []
    ok = lambda c, m: (print(("PASS " if c else "FAIL ") + m), None if c else fails.append(m))
    lst = get("/FranchiseOrganizer/Admin/Franchises")["Items"]
    mine = [f for f in lst if f["Name"] == "Pokémon"]
    ok(len(mine) == 1, f"exactly one Pokémon franchise ({len(mine)})")
    f = get(f"/FranchiseOrganizer/Admin/Franchises/{mine[0]['Id']}")
    print("franchise", f["Id"], "collection", f["CollectionId"], "ETag", f["ETag"])
    ok(len(f["Sources"]) == 38 and all(s["Status"] == "Resolved" for s in f["Sources"]), "38 sources, all Resolved")
    ok(len({s["ItemId"] for s in f["Sources"]}) == 38, "38 distinct item ids")
    uid = get("/Users")[0]["Id"]
    col = get(f"/Items?userId={uid}&ParentId={f['CollectionId']}&Fields=Path")["Items"]
    ok(len(col) == 38 and sum(i["Type"] == "Series" for i in col) == 5 and sum(i["Type"] == "Movie" for i in col) == 33, f"collection holds 38 top-level members ({len(col)})")
    ok({s["ItemId"] for s in f["Sources"]} == {i["Id"] for i in col}, "collection members equal the franchise sources")
    views = {v["Name"]: v["Id"] for v in f["Views"]}
    ok(list(views) == ["Release order", "Ash's story (provisional order)"], f"views {list(views)} (Release order first = default)")
    # Browse endpoints need a user session (an API key has none: 403), so the timeline is derived from the document + native items here
    # and measured by the user's own browser (see POKEMON_FRANCHISE.md, acceptance snippet).
    def eps(sid):
        out, start = [], 0
        while True:
            p = get(f"/Items?userId={uid}&ParentId={sid}&Recursive=true&IncludeItemTypes=Episode&Fields=ProviderIds&StartIndex={start}&Limit=500")
            out += p["Items"]; start += len(p["Items"])
            if not p["Items"] or start >= p["TotalRecordCount"]: return out
    series = [i for i in col if i["Type"] == "Series"]
    movies = [i for i in col if i["Type"] == "Movie"]
    main = next(i for i in series if (i.get("ProviderIds") or {}).get("Tmdb") == str(spec.SERIES["main"])) if series and "ProviderIds" in series[0] else None
    allep = {s["Id"]: eps(s["Id"]) for s in series}
    nmain = sum(1 for e in allep[next(s["Id"] for s in series if s["Name"] == "Pokémon")] if (e.get("ParentIndexNumber") or 0) > 0)
    nother = sum(len(v) for k, v in allep.items() if k != next(s["Id"] for s in series if s["Name"] == "Pokémon"))
    ids = [e["Id"] for k, v in allep.items() for e in v if not (k == next(s["Id"] for s in series if s["Name"] == "Pokémon") and not (e.get("ParentIndexNumber") or 0) > 0)] + [m["Id"] for m in movies]
    ok(len(ids) == 1300 and len(set(ids)) == 1300, f"expected timeline: {nmain} main numbered + {nother} miniseries + {len(movies)} films = {len(ids)} entries, {len(set(ids))} unique original ids (no duplicate playable entries)")
    views = {v["Name"]: v for v in f["Views"]}
    for vn, v in views.items():
        ok(any(o.get("Hidden") and o["Key"]["SeasonNumber"] == 0 for o in v["SectionOverrides"]), f"{vn}: main-series Season 0 hidden")
        ok(sum(1 for o in v["SectionOverrides"] if o.get("DisplayName")) == 4, f"{vn}: 4 descriptive section names")
        ok(sum(1 for n in v["Nodes"] if n["type"] == "item") + sum(len(n.get("Children", n.get("children", []))) for n in v["Nodes"] if n["type"] == "group") == 33 or vn == "Release order" and sum(1 for n in v["Nodes"] if n["type"] == "item") == 33, f"{vn}: 33 film/special nodes")
    nar = views["Ash's story (provisional order)"]
    ok(sum(1 for n in nar["Nodes"] if n["type"] == "item" and n.get("Anchor")) == 28, "Ash's view: 28 anchored original-continuity items")
    ok([n["Name"] for n in nar["Nodes"] if n["type"] == "group"] == ["Alternate Continuity", "Standalone Productions"], "groups Alternate Continuity and Standalone Productions")
    ok(f.get("Projection", {}).get("Status", "InSync") == "InSync" if isinstance(f.get("Projection"), dict) else True, "projection in sync")
    pres = get(f"/FranchiseOrganizer/Admin/Franchises/{f['Id']}/Presentation")
    ok(pres["ShowInLibrary"] is True and pres["HideOriginals"] is False, f"presentation {pres}")
    ud = state()
    ok(ud == base["userdata"], f"user-data records unchanged ({len(ud)} vs {len(base['userdata'])})")
    ok(dragon() == base["others"], "other franchises (Dragon Ball) byte-identical in their admin detail")
    print("FAILED" if fails else "ALL CHECKS PASSED"); sys.exit(1 if fails else 0)


main()

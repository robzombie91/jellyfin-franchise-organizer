"""Phase 7.6 BUG-005 reproduction (isolated instance built from snapshot_digimon.json): the production Digimon franchise shape
(DM series, anchored movie, Tamers, Frontier, Data Squad) and where the movie sits per presentation/order. Diagnostic only."""
import json, os, sys
from testlib import *
snap = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../tools/pokemon/franchise/snapshot_digimon.json")))
sid = {s["Name"]: s["Id"] for s in items("IncludeItemTypes=Series")}
movie = items("IncludeItemTypes=Movie")[0]
order = ["Digimon: Digital Monsters", "Digimon Tamers", "Digimon Frontier", "Digimon Data Squad"]
A = ADMIN


def build(name, anchor=True, date_override=None, strip_date=False):
    code, res, raw, h = req("POST", A, body={"Name": name, "SeriesIds": [sid[n] for n in order]})
    assert code in (200, 201), raw
    f = res["Franchise"]["Id"]
    def edit(m, p, b=None):
        d, hh = detail(f)
        c, r, raw, _ = req(m, f"{A}/{f}{p}", body=b, headers={"If-Match": hh})
        assert c in (200, 201, 204), (m, p, c, raw[:300])
    d, _ = detail(f)
    view = d["Views"][0]["Id"]
    body = {"Type": "item", "ItemId": movie["Id"], "Category": "Movie", "Index": 1}
    if anchor: body.update({"AnchorSeriesItemId": sid[order[0]], "AnchorSeason": 1, "AnchorEpisode": 54, "AnchorPlacement": "After"})
    edit("POST", f"/Views/{view}/Nodes", body)
    d, _ = detail(f); node = next(n["Id"] for n in d["Views"][0]["Nodes"] if n["type"] == "item")
    return f, view, node


def tl(f, view, order_, pres=None):
    out, s = [], 0
    while True:
        r = get(f"{API}/Franchises/{f}/Views/{view}/Timeline?order={order_}&startIndex={s}&limit=200"); out += r["Items"]; s += len(r["Items"])
        if not r["Items"] or s >= r["TotalRecordCount"]: return out, r["TotalRecordCount"]


def report(label, f, view):
    print("==", label)
    for o in ("manual", "chronological"):
        items_, total = tl(f, view, o)
        idx = [i for i, e in enumerate(items_) if e["Item"]["Id"] == movie["Id"]]
        ctx = ""
        if idx:
            i = idx[0]; ctx = [(e["Item"]["Name"][:28], e.get("SeasonNumber"), e.get("Episode"), (e.get("Date") or "")[:10], e.get("DateSource")) for e in items_[max(0, i - 1):i + 2]]
        print(f"  {o:14s} total {total}, entries {len(items_)}, movie index {idx}, {ctx}")
    for pres in ("flat", "grouped"):
        r = get(f"{API}/Franchises/{f}/Views/{view}/Sections?presentation={pres}&limit=200")
        print(f"  sections {pres}: {r['TotalRecordCount']}", [s["Name"] for s in r["Items"]][:8])


if len(sys.argv) > 1 and sys.argv[1] == "variants":
    __import__("runpy").run_path("repro_bug005_variants.py"); raise SystemExit(0)
f, view, node = build("Digimon repro")
report("production shape: movie anchored After S1E54 of Digital Monsters, node index 1", f, view)
d, _ = detail(f); print("views", [(v["Name"], v["Presentation"], v["Ordering"]) for v in d["Views"]])

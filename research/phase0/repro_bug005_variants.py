# Phase 7.6 BUG-005 variants: where does the movie land in the chronological order for different date situations?
import sys
sys.argv = ["x"]
exec(open("repro_bug005.py").read().split("if len(sys.argv)")[0])  # helpers only
def where(label, f, view):
    for o in ("manual", "chronological"):
        items_, total = tl(f, view, o)
        idx = [i for i, e in enumerate(items_) if e["Item"]["Id"] == movie["Id"]]
        e = items_[idx[0]] if idx else None
        print(f"{label:46s} {o:13s} total {total:3d} movie index {idx} date {(e or {}).get('Date')} source {(e or {}).get('DateSource')}")
def override(f, view, node, date):
    d, h = detail(f); c, r, raw, _ = req("PUT", f"{A}/{f}/Views/{view}/EntryOverrides", body={"NodeId": node, "Date": date}, headers={"If-Match": h}); assert c in (200, 204), raw
for name, anchor, date in [("v-unanchored", False, None), ("v-anchored", True, None), ("v-anchored-1990", True, "1990-01-01T00:00:00Z"), ("v-anchored-2030", True, "2030-01-01T00:00:00Z"), ("v-unanchored-2030", False, "2030-01-01T00:00:00Z")]:
    f, view, node = build(name, anchor=anchor)
    if date: override(f, view, node, date)
    where(name + (f" override {date[:4]}" if date else ""), f, view)

"""BUG-007 reproduction (API level): movie-only franchises. Needs run_phase77.sh. Prints what the backend and the views do."""
import json, time
from testlib import *
movies = {m["Name"]: m["Id"] for m in items("IncludeItemTypes=Movie")}
print("movies", len(movies))
nova = [movies[n] for n in ("Nova Saga Return", "Nova Saga Beginning", "Nova Saga End")]
code, res, raw, _ = req("POST", ADMIN, body={"Name": "Nova Saga", "SeriesIds": nova})
print("create movie-only:", code, raw[:300])
f = res["Franchise"]["Id"]
d, _ = detail(f)
print("sources", [(s["Status"]) for s in d["Sources"]], "collection", d["CollectionId"], "projection", res["Projection"]["Status"])
v = d["Views"][0]
print("view", v["Name"], v["Presentation"], v["Ordering"], [ (n["type"], n.get("Category")) for n in v["Nodes"]])
for order in ("manual", "chronological"):
    print(order, [ (e["Item"]["Name"], (e.get("Date") or "")[:10]) for e in get(f"{API}/Franchises/{f}/Views/{v['Id']}/Timeline?order={order}&limit=50")["Items"]])
try:
    s = get(f"{API}/Franchises/{f}/Views/{v['Id']}/Sections")
    print("sections", [(x.get("Title") or x.get("Name"), x.get("Kind")) for x in s["Items"]])
except SystemExit as e:
    print("sections ->", e)

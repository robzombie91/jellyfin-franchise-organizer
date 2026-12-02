"""Creates the Phase 6 acceptance data in the isolated instance: the Dragon Ball franchise (Kai, Super, movies, an OVA,
an anchored short, two views), a second franchise for overlap and hiding checks, and some watched/resume state."""
import json, sys
from testlib import ADMIN, API, create, detail, get, items, n, req, series_ids

ids = series_ids()
movies = {m["Name"]: m["Id"] for m in items("IncludeItemTypes=Movie")}


def edit(fid, method, path, body=None):
    d, etag = detail(fid)
    code, res, raw, _ = req(method, f"{ADMIN}/{fid}{path}", body=body, headers={"If-Match": etag})
    assert code in (200, 204), (method, path, code, raw[:300])
    return res


code, res, raw, _ = create("Dragon Ball", [ids["Dragon Ball Kai"], ids["Dragonball Super"] if "Dragonball Super" in ids else ids["Dragon Ball Super"]])
assert code == 201, raw
fid = res["Franchise"]["Id"]
view = get(f"{API}/Franchises/{fid}/Views")[0]["Id"]
edit(fid, "POST", f"/Views/{view}/Nodes", {"Type": "item", "ItemId": movies["Fixture Movie A"], "Category": "Movie"})
edit(fid, "POST", f"/Views/{view}/Nodes", {"Type": "item", "ItemId": movies["Dragon Ball OVA"], "Category": "Ova"})
edit(fid, "POST", f"/Views/{view}/Nodes", {"Type": "item", "ItemId": movies["Fixture Movie B"], "Category": "Short",
     "AnchorSeriesItemId": ids["Dragon Ball Kai"], "AnchorSeason": 1, "AnchorEpisode": 2, "AnchorPlacement": "After"})
edit(fid, "PUT", f"/Views/{view}", {"Name": "Default", "Presentation": "Flat"})
code, _, raw, _ = req("POST", f"{ADMIN}/{fid}/Views", body={"Name": "By date", "CopyFromViewId": view, "Ordering": "Chronological"}, headers={"If-Match": detail(fid)[1]})
assert code == 200, raw[:300]

# A second franchise sharing a series with the first (overlap), and one that will be broken later.
code, res2, raw, _ = create("Twins", [ids["Twin A"], ids["Twin B"]])
assert code == 201, raw
code, res3, raw, _ = create("Kai Only", [ids["Dragon Ball Kai"]])
assert code == 201, raw

# Watched and resume state for the admin user (a native item state, set through Jellyfin's own API).
kai = items(f"IncludeItemTypes=Episode&ParentId={ids['Dragon Ball Kai']}&SortBy=ParentIndexNumber,IndexNumber&Fields=RunTimeTicks")
for e in kai[:2]:
    req("POST", f"/UserPlayedItems/{e['Id']}")
third = kai[2]
code = req("POST", f"/UserItems/{third['Id']}/UserData", body={"PlaybackPositionTicks": max(10_000_000 * 5, (third.get("RunTimeTicks") or 100_000_000) // 3)})[0]
print(json.dumps({"franchise": fid, "view": view, "twins": res2["Franchise"]["Id"], "kaiOnly": res3["Franchise"]["Id"], "resumeCode": code}))

# Users for the permission checks: one sees only Shows, one only Movies (password = name).
from testlib import make_user
libs = {v["Name"]: v["ItemId"] for v in get("/Library/VirtualFolders")}
make_user("viewer", [libs["Shows"]])
make_user("moviegoer", [libs["Movies"]])

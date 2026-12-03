"""Phase 7.7 (BUG-006/007/008) isolated acceptance, API level: movie-only, single-movie, mixed and television-only franchises, both orders, presentation,
explicit display library, cross-library hiding and its restoration, restricted users, native collection, watch state, media, restart persistence.
Needs run_phase77.sh. Usage: python phase77.py   (restarts the instance first, so the build in dist/ is the one under test)"""
import json, time
from testlib import *

restart()
d = lambda x: x.replace("-", "").lower()
vf = {v["Name"]: d(v["ItemId"]) for v in get("/Library/VirtualFolders")}
ANIME, MOVIES = vf["Anime"], vf["Movies"]
movies = {m["Name"]: m["Id"] for m in items("IncludeItemTypes=Movie")}
series = {s["Name"]: s["Id"] for s in items("IncludeItemTypes=Series")}
admin_user = get("/Users")[0]["Id"]
NOVA = ["Nova Saga Return", "Nova Saga Beginning", "Nova Saga End"]   # manual order; release order is Beginning, Return, End
media_before = media_snapshot()

# ---- watch state before anything is created
jf.call("POST", f"/UserPlayedItems/{movies['Nova Saga Return']}")
jf.call("POST", f"/UserItems/{movies['Nova Saga End']}/UserData", {"PlaybackPositionTicks": 12_000_000})
def userdata(): return {i: {k: v for k, v in get(f"/Items/{i}?userId={admin_user}")["UserData"].items() if k in ("Played", "PlaybackPositionTicks", "PlayCount", "IsFavorite")} for i in [movies[x] for x in NOVA]}
ud_before = userdata()

def by_name(): return {f["Name"]: f["Id"] for f in get(ADMIN)["Items"]}
def make(name, ids):
    if name in by_name(): return by_name()[name], None
    c, res, raw, _ = create(name, ids); assert c == 201, raw[:300]
    return res["Franchise"]["Id"], res
def timeline(f, order, view=None):
    dd, _ = detail(f); v = view or dd["Views"][0]["Id"]
    return [e["Item"]["Name"] for e in get(f"{API}/Franchises/{f}/Views/{v}/Timeline?order={order}&limit=200")["Items"]]
def pres(f, body=None):
    if body is None: return get(f"{ADMIN}/{f}/Presentation")
    return req("PUT", f"{ADMIN}/{f}/Presentation", body=body)
def entries(tok="admin"): return {d(e["FranchiseId"]): e for e in get(f"{API}/LibraryEntries", tok)["Franchises"]}
libs = lambda e: sorted(d(l) for l in e["LibraryIds"])

# ---- 1. creation without any television series (API; the form sends the same request)
nova, res = make("Nova Saga", [movies[x] for x in NOVA])
dn, _ = detail(nova)
check("P77-1", "movie-only franchise (3 films) is created: all sources resolved, collection projected InSync", all(s["Status"] == "Resolved" for s in dn["Sources"]) and dn["CollectionId"] and sync(nova) == "InSync", dn["Sources"])
check("P77-2", "its view holds three movie entries and no invented series or season entries", [(x["type"], x.get("Category")) for x in dn["Views"][0]["Nodes"]] == [("item", "Movie")] * 3, dn["Views"][0]["Nodes"])
check("P77-3", "native collection holds exactly the three original films", sorted(i for _, i in members(dn["CollectionId"])) == sorted(movies[x] for x in NOVA))
check("P77-4", "manual order is the administrator's, chronological is release order", timeline(nova, "manual") == NOVA and timeline(nova, "chronological") == ["Nova Saga Beginning", "Nova Saga Return", "Nova Saga End"], (timeline(nova, "manual"), timeline(nova, "chronological")))
solo, _ = make("Solo Film", [movies["Orbit"]])
ds, _ = detail(solo)
check("P77-5", "single-movie franchise: created, InSync, one member in both orders", sync(solo) == "InSync" and timeline(solo, "manual") == ["Orbit"] == timeline(solo, "chronological") and len(members(ds["CollectionId"])) == 1)
vid = dn["Views"][0]["Id"]
c, _, raw, h = req("PUT", f"{ADMIN}/{nova}/Views/{vid}", body={"Name": "Default", "Presentation": "Flat", "Ordering": "Chronological"}, headers={"If-Match": detail(nova)[1]})
sec = get(f"{API}/Franchises/{nova}/Views/{vid}/Sections")
check("P77-6", "Flat presentation and Chronological default order work without seasons (sections list the films)", c == 200 and [x.get("Title") or x.get("Name") for x in sec["Items"]] == NOVA or sorted(x.get("Title") or x.get("Name") for x in sec["Items"]) == sorted(NOVA), (c, raw[:200], sec))
req("PUT", f"{ADMIN}/{nova}/Views/{vid}", body={"Name": "Default", "Presentation": "Grouped", "Ordering": "Manual"}, headers={"If-Match": detail(nova)[1]})
info = get(f"{API}/PageInfo/{nova}")
check("P77-7", "page info (artwork and description source): the three films, no administrator description (the browser falls back to the first film's overview)", len(info["MemberIds"]) == 3 and info.get("Description") is None, info)
mixed, _ = make("Mixed Quest", [movies["Zeta Run"], series["Vega Show"]])
twin, _ = make("Twin Shows", [series["Orion Show"], series["Vega Show"]])
check("P77-8", "existing kinds still work: movie + series (4 entries) and two series (6 entries), both orders", all(len(timeline(f, o)) == n_ for f, n_ in ((mixed, 4), (twin, 6)) for o in ("manual", "chronological")) and sync(mixed) == sync(twin) == "InSync")

# ---- 2. presentation: explicit display library, cross-library hiding, restoration
r = pres(nova, {"ShowInLibrary": True, "HideOriginals": True, "DisplayLibraryIds": [MOVIES]}); assert r[0] == 200, r
time.sleep(1)
E = entries(); e = E[d(nova)]
members_ = {d(movies[x]) for x in NOVA}
check("P77-9", "Movies as the display library: card only there, the three films hidden", libs(e) == [MOVIES] and e["HideOriginals"] and {d(i) for i in e["MemberIds"]} == members_, e)
pres(nova, {"ShowInLibrary": True, "HideOriginals": True, "DisplayLibraryIds": [ANIME]}); time.sleep(1)
e = entries()[d(nova)]
check("P77-10", "Anime as the display library of a movie-only franchise: card in Anime, the films hidden in Movies (cross-library)", libs(e) == [ANIME] and {d(i) for i in e["MemberIds"]} == members_, e)
pres(nova, {"ShowInLibrary": True, "HideOriginals": True, "DisplayLibraryIds": [MOVIES]}); time.sleep(1)
tok_a = make_user("animeonly", [ANIME])[1]; tok_m = make_user("movieonly", [MOVIES])[1]; tok_b = make_user("bothlibs", [ANIME, MOVIES])[1]
check("P77-11", "restricted users: movies-only user gets the card and the hiding; anime-only user (no access to the card's library, no member) gets neither; both-libraries user gets both",
      d(nova) in entries(tok_m) and len(entries(tok_m)[d(nova)]["MemberIds"]) == 3 and d(nova) not in entries(tok_a) and d(nova) in entries(tok_b) and len(entries(tok_b)[d(nova)]["MemberIds"]) == 3)
cm = get(f"/Items?ParentId={dn['CollectionId']}", tok_m)["Items"]
check("P77-12", "the native collection stays accessible to a user who can see its films", sorted(i["Id"] for i in cm) == sorted(movies[x] for x in NOVA))
pres(nova, {"ShowInLibrary": True, "HideOriginals": False, "DisplayLibraryIds": [MOVIES]}); time.sleep(1)
e = entries()[d(nova)]
check("P77-13", "hiding off: nothing is hidden, the card stays", e["MemberIds"] == [] and libs(e) == [MOVIES] and not e["HideOriginals"])
pres(nova, {"ShowInLibrary": True, "HideOriginals": True, "DisplayLibraryIds": [MOVIES]}); time.sleep(1)

# ---- 3. restart persistence, watch state, media
state = lambda: json.dumps({"entries": entries(), "pres": [pres(f) for f in (nova, solo, mixed, twin)], "docs": [detail(f)[0] for f in (nova, solo, mixed, twin)], "tl": [timeline(nova, "manual"), timeline(nova, "chronological")]}, sort_keys=True)
before = state(); restart(); time.sleep(5)
check("P77-14", "after a restart: placement, hiding, entries, franchise documents and both orders are identical", state() == before)
check("P77-15", "watched state and resume position of the member films are unchanged", userdata() == ud_before and ud_before[movies["Nova Saga Return"]]["Played"] and ud_before[movies["Nova Saga End"]]["PlaybackPositionTicks"] == 12_000_000, (ud_before, userdata()))
check("P77-16", "no media, NFO or artwork file changed", media_snapshot() == media_before)
fails = [r for r in results if not r[2]]
print(f"{len(results) - len(fails)}/{len(results)} passed")
raise SystemExit(1 if fails else 0)

"""Phase 9.2 API-level acceptance on the isolated instance (after phase93_setup.py): authorization, request limits, preview without writes, preview == saved,
per-user preference isolation, restart persistence, and the 0.5.0.0 plugin ignoring the preferences folder. Restores what it changes.
Usage: JF=http://<ip>:8096 python3 -I phase92_api.py"""
import hashlib, os, subprocess, sys, threading, time, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from testlib import *

fr = {f["Name"]: f["Id"] for f in get(ADMIN)["Items"]}
tok = lambda name: req("POST", "/Users/AuthenticateByName", None, {"Username": name, "Pw": name})[1]["AccessToken"]
LIM, MOV = tok("limited"), tok("movies-only")
AB, TR = fr["Alpha Beta"], fr["Trim Franchise"]
P = lambda fid: f"{API}/Preferences/{fid}"
D = lambda fid, what: f"{ADMIN}/{fid}/Draft{what}"
def sha(path): return hashlib.sha256(open(path, "rb").read()).hexdigest()
def detail_(fid): return get(f"{ADMIN}/{fid}")

# ---- authorization
code, _, _, _ = req("POST", D(AB, "/Preview"), None, {"Operations": []})
check("AUTH", "anonymous draft preview is refused (401)", code == 401, code)
for who, t in (("limited user", LIM), ("movies-only user", MOV)):
    code, _, _, _ = req("POST", D(AB, "/Preview"), t, {"Operations": []}); check("AUTH", f"{who} cannot preview a draft (403)", code == 403, code)
    code, _, _, _ = req("POST", D(AB, ""), t, {"Operations": []}, {"If-Match": '"x"'}); check("AUTH", f"{who} cannot save a draft (403)", code == 403, code)
code, _, _, _ = req("GET", P(AB), None); check("AUTH", "anonymous cannot read preferences (401)", code == 401, code)

# ---- preferences: isolation between users, identity only from the session
req("DELETE", P(AB)); req("DELETE", P(AB), LIM)
view_ab = detail_(AB)["Views"][0]["Id"]
code, body, raw, _ = req("PUT", P(AB), "admin", {"Mode": "manual", "ViewId": view_ab}); check("PREF", "admin saves a choice", code == 200 and body["Mode"] == "manual", raw)
code, body, _, _ = req("GET", P(AB), LIM); check("PREF", "another user sees none of it", code == 200 and not body.get("Mode") and not body.get("ViewId"), body)
code, body, raw, _ = req("PUT", P(AB) + "?userId=" + "00000000000000000000000000000001", LIM, {"Mode": "chronological"}); check("PREF", "a userId in the query does not change whose choice is written", code == 200, raw)
check("PREF", "admin's choice is unchanged by the other user's write", get(P(AB))["Mode"] == "manual")
check("PREF", "the other user's own choice was saved", req("GET", P(AB), LIM)[1]["Mode"] == "chronological")
code, _, _, _ = req("PUT", P(fr["Marathon Franchise"]), MOV, {"Mode": "flat"}); check("PREF", "a user cannot write a choice for a franchise they cannot see (404)", code == 404, code)
code, _, _, _ = req("GET", P(fr["Marathon Franchise"]), MOV); check("PREF", "nor read one (404)", code == 404, code)
code, _, _, _ = req("PUT", P(AB), "admin", {"Mode": "sideways"}); check("PREF", "an invalid mode is refused (400)", code == 400, code)
code, _, _, _ = req("PUT", P(AB), "admin", {"ViewId": "11111111111111111111111111111111"}); check("PREF", "an unknown order is refused (400)", code == 400, code)
code, _, _, _ = req("PUT", P(AB), "admin", {}); check("PREF", "an empty write is refused (400)", code == 400, code)
code, body, _, _ = req("PUT", P(AB), "admin", {"Mode": "grouped", "Seq": 5000}); newer = code == 200
code, body, _, _ = req("PUT", P(AB), "admin", {"Mode": "flat", "Seq": 1000}); check("PREF", "an older write (lower sequence) arriving late does not replace a newer one", get(P(AB))["Mode"] == "grouped", get(P(AB)))
etag0 = detail_(AB)["ETag"]; doc_hash = sha(f"{STORE}/franchises/{AB.replace('-', '')}.json")
for m in ("flat", "manual", "chronological"): req("PUT", P(AB), "admin", {"Mode": m})
check("PREF", "writing preferences never changes the franchise document, revision or ETag", detail_(AB)["ETag"] == etag0 and sha(f"{STORE}/franchises/{AB.replace('-', '')}.json") == doc_hash)
check("PREF", "preferences are stored in their own folder, one file per user", os.path.isdir(f"{STORE}/preferences") and len(os.listdir(f"{STORE}/preferences")) >= 2, os.listdir(STORE))

# ---- request limits
code, _, raw, _ = req("POST", D(AB, "/Preview"), "admin", {"Operations": [{"Op": "setDefaultView", "ViewId": view_ab}] * 1001}); check("LIMIT", "more than 1000 operations are refused (400)", code == 400, (code, raw[:120]))
code, _, _, _ = req("POST", D(AB, "/Preview"), "admin", {"Operations": [], "Limit": 201}); check("LIMIT", "a page size over 200 is refused (400)", code == 400, code)
code, _, _, _ = req("POST", D(AB, "/Preview"), "admin", {"Operations": [], "Order": "sideways"}); check("LIMIT", "an unknown timeline order is refused (400)", code == 400, code)
big = {"Operations": [{"Op": "updateView", "ViewId": view_ab, "Name": "x" * 1300}] * 900}
code, _, _, _ = req("POST", D(AB, "/Preview"), "admin", big); check("LIMIT", "an oversized body is refused (413 or 400)", code in (413, 400), code)
statuses = []
def one():
    c, _, _, _ = req("POST", D(fr["Pokémon"], "/Preview"), "admin", {"Operations": [], "Limit": 200, "IncludeTimeline": True}); statuses.append(c)
ts = [threading.Thread(target=one) for _ in range(10)]; [t.start() for t in ts]; [t.join() for t in ts]
check("LIMIT", f"10 simultaneous previews of the 1,297-entry franchise: every answer is 200 or 429, none fails ({sorted(set(statuses))})", set(statuses) <= {200, 429} and 200 in statuses, statuses)
code, body, _, _ = req("POST", D(AB, "/Preview"), "admin", {"Operations": [{"Op": "nonsense"}]}); check("LIMIT", "an unknown operation is reported, not applied", code == 200 and body["Valid"] is False and body["Failures"], body)

# ---- preview writes nothing
before = {p: sha(os.path.join(dp, p)) for dp, _, fs in os.walk(f"{STORE}/franchises") for p in fs if p.endswith(".json")} if False else None
files = lambda: sorted((os.path.join(dp, f), os.path.getsize(os.path.join(dp, f)), os.stat(os.path.join(dp, f)).st_mtime_ns) for dp, _, fs in os.walk(STORE) for f in fs if "preferences" not in dp)
colls = lambda: len(get("/Items?IncludeItemTypes=BoxSet&Recursive=true")["Items"])
f0, c0 = files(), colls()
code, prev, _, _ = req("POST", D(AB, "/Preview"), "admin", {"Operations": [{"Op": "createView", "ViewId": "ab" * 16, "Name": "Draft only"}], "IncludeTimeline": True, "BaseETag": etag0})
check("PREVIEW", "a preview with a created order answers 200 and lists it", code == 200 and any(v["Name"] == "Draft only" for v in prev["Draft"]["Views"]), prev)
check("PREVIEW", "it reports whether the franchise changed since the draft began (Stale false now)", prev["Stale"] is False and prev["ETag"] == etag0)
code, prev2, _, _ = req("POST", D(AB, "/Preview"), "admin", {"Operations": [], "BaseETag": '"r0-old"'}); check("PREVIEW", "a draft based on an old ETag is reported Stale", prev2["Stale"] is True)
check("PREVIEW", "nothing on disk and no collection changed (store files, sizes, mtimes, BoxSet count)", files() == f0 and colls() == c0)
check("PREVIEW", "the saved franchise has no 'Draft only' order", all(v["Name"] != "Draft only" for v in detail_(AB)["Views"]))

# ---- preview == saved (Trim Franchise: an anchored film, hidden episodes, a group), manual and chronological
d = detail_(TR); v = d["Views"][0]; series_node = next(n for n in v["Nodes"] if n["type"] != "item" and n["type"] != "group")
trim = {s["Name"]: s["Id"] for s in items("IncludeItemTypes=Series")}; mov = {m["Name"]: m["Id"] for m in items("IncludeItemTypes=Movie")}
ops = [{"Op": "setEntryOverride", "ViewId": v["Id"], "NodeId": series_node["Id"], "Season": 1, "Episode": 1, "Hidden": True},
       {"Op": "setEntryOverride", "ViewId": v["Id"], "NodeId": series_node["Id"], "Season": 2, "Episode": 1, "Date": "1999-01-01T00:00:00Z"},
       {"Op": "addNode", "ViewId": v["Id"], "NodeId": "cd" * 16, "Type": "item", "ItemId": mov["Alpha Movie"], "Category": "Movie", "AnchorSeriesItemId": trim["Trim Show"], "AnchorSeason": 2, "AnchorEpisode": 3, "AnchorPlacement": "Before"}]
def pages(fetch, total_key="TotalRecordCount"):
    out, start = [], 0
    while True:
        page = fetch(start)
        out += [(i["Item"]["Id"] if i.get("Item") else None) for i in page["Items"]]
        start += len(page["Items"])
        if not page["Items"] or start >= page[total_key]: return out
for order in ("manual", "chronological"):
    pv = pages(lambda s: req("POST", D(TR, "/Preview"), "admin", {"Operations": ops, "ViewId": v["Id"], "Order": order, "StartIndex": s, "Limit": 5, "IncludeTimeline": True})[1]["Timeline"])
    globals()["pv_" + order] = pv
code, saved, raw, _ = req("POST", D(TR, ""), "admin", {"Operations": ops}, {"If-Match": d["ETag"]}); check("SAVE", "the draft is saved in one request", code == 200, raw[:300])
vid = detail_(TR)["Views"][0]["Id"]
for order in ("manual", "chronological"):
    real = pages(lambda s: get(f"{API}/Franchises/{TR}/Views/{vid}/Timeline?order={order}&startIndex={s}&limit=5"))
    check("EQUIV", f"preview == saved timeline, {order}: same {len(real)} entries in the same order", real == globals()["pv_" + order], (len(real), len(globals()["pv_" + order])))
# atomic: a draft with one bad step saves nothing
d2 = detail_(TR)
code, _, raw, _ = req("POST", D(TR, ""), "admin", {"Operations": [{"Op": "updateView", "ViewId": vid, "Name": "Half done"}, {"Op": "removeNode", "ViewId": vid, "NodeId": "ee" * 16}]}, {"If-Match": d2["ETag"]})
check("SAVE", "a draft with a step that cannot apply is refused as a whole (400) and nothing is written", code == 400 and detail_(TR)["ETag"] == d2["ETag"] and detail_(TR)["Views"][0]["Name"] != "Half done", (code, raw[:200]))
code, _, _, _ = req("POST", D(TR, ""), "admin", {"Operations": [{"Op": "updateView", "ViewId": vid, "Name": "Late"}]}, {"If-Match": d["ETag"]}); check("SAVE", "a stale ETag is refused (412)", code == 412, code)
code, _, _, _ = req("POST", D(TR, ""), "admin", {"Operations": [{"Op": "updateView", "ViewId": vid, "Name": "NoTag"}]}); check("SAVE", "a save without If-Match is refused (428)", code == 428, code)
# put Trim Franchise back: clear the two overrides, remove the added film
d3 = detail_(TR); vid = d3["Views"][0]["Id"]
code, _, raw, _ = req("POST", D(TR, ""), "admin", {"Operations": [{"Op": "setEntryOverride", "ViewId": vid, "NodeId": series_node["Id"], "Season": 1, "Episode": 1}, {"Op": "setEntryOverride", "ViewId": vid, "NodeId": series_node["Id"], "Season": 2, "Episode": 1}, {"Op": "removeNode", "ViewId": vid, "NodeId": "cd" * 16}]}, {"If-Match": d3["ETag"]})
check("SAVE", "the test changes were reverted through the same endpoint", code == 200, raw[:200])

# ---- persistence across a restart, and the 0.5.0.0 plugin ignoring the folder
req("PUT", P(AB), "admin", {"Mode": "chronological", "ViewId": view_ab}); req("PUT", P(AB), LIM, {"Mode": "grouped"})
pref_hashes = {f: sha(f"{STORE}/preferences/{f}") for f in os.listdir(f"{STORE}/preferences") if f.endswith(".json")}
restart()
check("RESTART", "preferences survive a server restart (both users)", get(P(AB))["Mode"] == "chronological" and req("GET", P(AB), LIM)[1]["Mode"] == "grouped")
OLD = os.path.expanduser("~/jellyfin-unified-prod/artifact-0.5.0.0-500a89d")
compose_up(OLD)
codeL, listing, _, _ = req("GET", f"{API}/Franchises?limit=50")
check("ROLLBACK", f"the 0.5.0.0 plugin starts with a preferences folder present and lists all {len(fr)} franchises", codeL == 200 and listing["TotalRecordCount"] >= len(fr), listing)
check("ROLLBACK", "it reads every franchise document (no unreadable ones reported)", all(req("GET", f"{ADMIN}/{i}")[0] == 200 for i in fr.values()))
check("ROLLBACK", "the preferences files are left untouched by the older version", {f: sha(f"{STORE}/preferences/{f}") for f in os.listdir(f"{STORE}/preferences") if f.endswith(".json")} == pref_hashes)
code, _, _, _ = req("GET", P(AB)); check("ROLLBACK", "the older version has no preferences endpoint (404): the saved choices are simply not offered", code == 404, code)
compose_up()
check("ROLLBACK", "back on the new version the saved choices are there again", get(P(AB))["Mode"] == "chronological")
req("DELETE", P(AB)); req("DELETE", P(AB), LIM)
print("---"); bad = [r for r in results if not r[2]]; print(f"{len(results) - len(bad)}/{len(results)} passed"); sys.exit(1 if bad else 0)

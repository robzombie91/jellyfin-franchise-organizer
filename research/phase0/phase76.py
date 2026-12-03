"""Phase 7.6 / BUG-004 isolated acceptance (API level): explicit display libraries and cross-library hiding.
Needs the instance from `run_phase74.sh <merged Pokémon+Digimon+unrelated snapshot>`; builds both franchises itself (Pokémon via
tools/pokemon/franchise/build_franchise.py, Digimon in the production shape: anchored movie, Default view). Usage: JF=... python phase76.py"""
import json, os, subprocess, sys, time, urllib.parse
from testlib import *

HERE = os.path.dirname(os.path.abspath(__file__))
vf = {v["Name"]: v["ItemId"] for v in get("/Library/VirtualFolders")}
ANIME, MOVIES = vf["Anime"], vf["Movies"]
d = lambda x: x.replace("-", "").lower()

# ---- franchises (once)
def franchise_ids():
    return {f["Name"]: f["Id"] for f in get(ADMIN)["Items"]}
fr = franchise_ids()
if "Pokémon" not in fr:
    subprocess.run([sys.executable, os.path.join(HERE, "../../tools/pokemon/franchise/build_franchise.py"), "--url", jf.BASE, "--token-file", os.path.join(HERE, ".token"), "--user-name", "test", "--apply"], check=True, stdout=subprocess.DEVNULL)
if "Digimon" not in fr:
    sid = {s["Name"]: s["Id"] for s in items("IncludeItemTypes=Series")}
    movie = next(m for m in items("IncludeItemTypes=Movie") if m["Name"] == "Digimon: The Movie")
    order = ["Digimon: Digital Monsters", "Digimon Tamers", "Digimon Frontier", "Digimon Data Squad"]
    code, res, raw, _ = req("POST", ADMIN, body={"Name": "Digimon", "SeriesIds": [sid[n] for n in order]}); assert code in (200, 201), raw
    f = res["Franchise"]["Id"]; dd, h = detail(f); view = dd["Views"][0]["Id"]
    c, _, raw, _ = req("POST", f"{ADMIN}/{f}/Views/{view}/Nodes", body={"Type": "item", "ItemId": movie["Id"], "Category": "Movie", "Index": 1, "AnchorSeriesItemId": sid[order[0]], "AnchorSeason": 1, "AnchorEpisode": 54, "AnchorPlacement": "After"}, headers={"If-Match": h}); assert c in (200, 201, 204), raw
fr = franchise_ids(); POK, DIG = fr["Pokémon"], fr["Digimon"]
check("P76-0", "Pokémon (38 members) and Digimon (5) exist", len(detail(POK)[0]["Sources"]) == 38 and len(detail(DIG)[0]["Sources"]) == 5)

uid_a, tok_a = make_user("animeonly", [ANIME]); uid_m, tok_m = make_user("movieonly", [MOVIES]); uid_b, tok_b = make_user("bothlibs", [ANIME, MOVIES])
def entries(tok="admin"): return {d(e["FranchiseId"]): e for e in get(f"{API}/LibraryEntries", tok)["Franchises"]}
def pres(fid, body=None, tok="admin"):
    if body is None: return get(f"{ADMIN}/{fid}/Presentation", tok)
    return req("PUT", f"{ADMIN}/{fid}/Presentation", tok, body)
snap_docs = {f: detail(f)[0] for f in (POK, DIG)}
libs = lambda e: sorted(d(l) for l in e["LibraryIds"])
pk, dg = d(POK), d(DIG)

# ---- 1. legacy configuration: automatic placement, behaviour unchanged
check("P76-1", "legacy (no display libraries): both franchises show in BOTH libraries for admin and the two-library user; Display list empty", all(libs(entries(t)[k]) == sorted([d(ANIME), d(MOVIES)]) for t in ("admin", tok_b) for k in (pk, dg)) and pres(POK)["DisplayLibraryIds"] == [] and pres(POK).get("Warning") is None)
check("P76-2", "legacy: users with one library get the card only there", libs(entries(tok_a)[pk]) == [d(ANIME)] and libs(entries(tok_m)[pk]) == [d(MOVIES)])

# ---- 2. validation
c, body, raw, _ = pres(POK, {"ShowInLibrary": True, "HideOriginals": False, "DisplayLibraryIds": ["00000000000000000000000000000abc"]})
check("P76-3", "an unknown library id is rejected (400) and nothing changes", c == 400 and pres(POK)["DisplayLibraryIds"] == [])
c, _, _, _ = pres(POK, {"ShowInLibrary": True, "HideOriginals": False, "DisplayLibraryIds": [ANIME]}, tok_a)
check("P76-4", "a non-admin cannot change presentation settings", c in (401, 403) and pres(POK)["DisplayLibraryIds"] == [])

# ---- 3. explicit placement + cross-library hiding (Pokémon hides, Digimon does not)
c, r, _, _ = pres(POK, {"ShowInLibrary": True, "HideOriginals": True, "DisplayLibraryIds": [ANIME]}); assert c == 200, r
c, r, _, _ = pres(DIG, {"ShowInLibrary": True, "HideOriginals": False, "DisplayLibraryIds": [ANIME]}); assert c == 200, r
check("P76-5", "setting returned with stable ids and no warning", [d(i) for i in r["DisplayLibraryIds"]] == [d(ANIME)] and r.get("Warning") is None)
time.sleep(1)
E = entries()
check("P76-6", "admin: both cards only in Anime; Pokémon hides all 38 members (5 series AND 33 movies); Digimon hides none", libs(E[pk]) == [d(ANIME)] and libs(E[dg]) == [d(ANIME)] and E[pk]["HideOriginals"] and len(E[pk]["MemberIds"]) == 38 and not E[dg]["HideOriginals"] and E[dg]["MemberIds"] == [])
Eb = entries(tok_b)
check("P76-7", "user with both libraries: complete franchise, originals hidden across both", libs(Eb[pk]) == [d(ANIME)] and len(Eb[pk]["MemberIds"]) == 38)
Ea = entries(tok_a)
check("P76-8", "Anime-only user: card in Anime, only the 5 series they can see are hidden", libs(Ea[pk]) == [d(ANIME)] and len(Ea[pk]["MemberIds"]) == 5)
Em = entries(tok_m)
check("P76-9", "Movies-only user (no access to the display library): NO Pokémon/Digimon card and NO hiding: original movies stay listed", pk not in Em and dg not in Em and all(not e["HideOriginals"] for e in Em.values()))
# the franchise itself stays accessible to those who may see members
tl = get(f"{API}/Franchises/{POK}/Views/{detail(POK)[0]['Views'][0]['Id']}/Timeline?order=chronological&limit=1", tok_a)
tot = lambda tok: get(f"{API}/Franchises/{POK}/Views/{detail(POK)[0]['Views'][0]['Id']}/Timeline?order=chronological&limit=1", tok)["TotalRecordCount"]
check("P76-10", "timeline totals per user unchanged by placement/hiding: admin 1,297, Anime-only 1,264, Movies-only 33", (tot("admin"), tot(tok_a), tot(tok_m)) == (1297, 1264, 33), (tot("admin"), tot(tok_a), tot(tok_m)))
# Movies-only user can still reach the franchise API for the members they see (hiding is presentation only)
check("P76-11", "originals are untouched: Items listing still returns all 35 movies and 10 series; Movies-only user lists their 35 movies", len(items("IncludeItemTypes=Movie")) == 35 and len(items("IncludeItemTypes=Series")) == 10 and len(items("IncludeItemTypes=Movie", tok_m, uid_m)) == 35)

# ---- 4. disabling hiding / card
pres(POK, {"ShowInLibrary": True, "HideOriginals": False}); time.sleep(1)
E = entries(); check("P76-12", "HideOriginals off restores every original in every library (no member ids), placement kept", not E[pk]["HideOriginals"] and E[pk]["MemberIds"] == [] and libs(E[pk]) == [d(ANIME)])
pres(POK, {"ShowInLibrary": True, "HideOriginals": True}); pres(POK, {"ShowInLibrary": False, "HideOriginals": True}); time.sleep(1)
check("P76-13", "ShowInLibrary off fails open: no card, no hiding (even with hiding stored on)", pk not in entries() and entries().get(dg) is not None)
pres(POK, {"ShowInLibrary": True, "HideOriginals": True}); time.sleep(1)

# ---- 5. migration invariants: franchise documents untouched by any of this
after = {f: detail(f)[0] for f in (POK, DIG)}
check("P76-14", "franchise ids, collection ids, ETags, views, nodes, anchors and sources are byte-identical after all setting changes", all(json.dumps(after[f], sort_keys=True) == json.dumps(snap_docs[f], sort_keys=True) for f in (POK, DIG)))

# ---- 6. deleted / renamed libraries
def add_lib(name, path):
    c, _, raw, _ = req("POST", f"/Library/VirtualFolders?name={urllib.parse.quote(name)}&collectionType=tvshows&refreshLibrary=false", body={"LibraryOptions": {"PathInfos": [{"Path": path}]}}); assert c in (200, 204), raw
os.makedirs(os.path.join(HERE, ".data/media/temp"), exist_ok=True)
add_lib("TempLib", "/media/temp"); temp = next(v["ItemId"] for v in get("/Library/VirtualFolders") if v["Name"] == "TempLib")
pres(DIG, {"ShowInLibrary": True, "HideOriginals": False, "DisplayLibraryIds": [ANIME, temp]}); time.sleep(1)
check("P76-15", "an additional (empty) display library is accepted; the card still shows in Anime", sorted(d(i) for i in pres(DIG)["DisplayLibraryIds"]) == sorted([d(ANIME), d(temp)]) and d(ANIME) in libs(entries()[dg]))
req("DELETE", "/Library/VirtualFolders?name=TempLib"); time.sleep(8)
p = pres(DIG); E = entries()
check("P76-16", "after deleting one display library: it is ignored, the other still applies, an admin warning is shown", libs(E[dg]) == [d(ANIME)] and p.get("Warning") and "no longer exist" in p.get("Warning"), p.get("Warning"))
add_lib("TempLib2", "/media/temp"); temp2 = next(v["ItemId"] for v in get("/Library/VirtualFolders") if v["Name"] == "TempLib2")
pres(DIG, {"ShowInLibrary": True, "HideOriginals": False, "DisplayLibraryIds": [temp2]}); req("DELETE", "/Library/VirtualFolders?name=TempLib2"); time.sleep(8)
p = pres(DIG); E = entries()
check("P76-17", "if every display library is deleted the franchise falls back to automatic placement (both libraries) with a warning", libs(E[dg]) == sorted([d(ANIME), d(MOVIES)]) and p.get("Warning") and "automatically" in p.get("Warning"), p.get("Warning"))
pres(DIG, {"ShowInLibrary": True, "HideOriginals": False, "DisplayLibraryIds": [ANIME]}); time.sleep(1)
check("P76-18", "re-choosing a library clears the warning", pres(DIG).get("Warning") is None)
c, _, raw, _ = req("POST", "/Library/VirtualFolders/Name?name=Anime&newName=Anime%20Shows&refreshLibrary=true")
time.sleep(12)
vf2 = {v["Name"]: v.get("ItemId", "") for v in get("/Library/VirtualFolders")}
new_id = vf2.get("Anime Shows", "")
print("  library id before rename", ANIME, "after", new_id)
check("P76-19a", "FINDING: Jellyfin derives a library's id from its name, so a rename CHANGES the id", c in (200, 204) and new_id and d(new_id) != d(ANIME))
check("P76-19b", "the placement follows the renamed library (by media paths): cards now carry the new id, the admin setting shows it, no warning", libs(entries()[dg]) == [d(new_id)] and libs(entries()[pk]) == [d(new_id)] and [d(i) for i in pres(DIG)["DisplayLibraryIds"]] == [d(new_id)] and pres(DIG).get("Warning") is None)
req("POST", "/Library/VirtualFolders/Name?name=Anime%20Shows&newName=Anime&refreshLibrary=true"); time.sleep(12)
check("P76-19c", "renaming back restores the original id and placement", libs(entries()[dg]) == [d(ANIME)])
scan()  # Jellyfin leaves the library partly indexed after a rename until the next scan (observed); a scan restores it

# ---- 7. restart persistence
before = (json.dumps(entries(), sort_keys=True), pres(POK), pres(DIG))
restart()
check("P76-20", "after a server restart placement, hiding, entries and franchise documents are identical", (json.dumps(entries(), sort_keys=True), pres(POK), pres(DIG)) == before and all(json.dumps(detail(f)[0], sort_keys=True) == json.dumps(snap_docs[f], sort_keys=True) for f in (POK, DIG)))

# ---- 8. cross-library playback through the unified franchise
rel = [v for v in detail(POK)[0]["Views"] if v["Name"] == "Release order"][0]["Id"]
tl = []
s = 0
while True:
    r = get(f"{API}/Franchises/{POK}/Views/{rel}/Timeline?order=chronological&startIndex={s}&limit=200", tok_b); tl += r["Items"]; s += len(r["Items"])
    if not r["Items"] or s >= r["TotalRecordCount"]: break
mv = next(e for e in tl if e["Item"]["Type"] == "Movie"); epi = next(e for e in tl if e["Item"]["Type"] == "Episode")
nat = {i["Id"] for i in items("IncludeItemTypes=Movie,Episode")}
check("P76-21", "with hiding ON the both-libraries user still gets all 1,297 entries with original item ids (movies from Movies, episodes from Anime)", len(tl) == 1297 and all(e["Item"]["Id"] in nat for e in tl))
pb = [req("POST", f"/Items/{e['Item']['Id']}/PlaybackInfo?userId={uid_b}", tok_b, {}) for e in (mv, epi)]
check("P76-22", "playback info resolves for a movie (Movies library) and an episode (Anime library) through their original ids", all(c == 200 and b["MediaSources"] for c, b, _, _ in pb))
un_s = items("IncludeItemTypes=Series&SearchTerm=Unrelated"); un_m = items("IncludeItemTypes=Movie&SearchTerm=Unrelated")
check("P76-23", "unrelated content is in no franchise, no entry mentions it", len(un_s) == 1 and len(un_m) == 1 and not any(un_s[0]["Id"] in [m for m in e["MemberIds"]] or un_m[0]["Id"] in e["MemberIds"] for e in entries().values()))
bad = [r for r in results if not r[2]]
print(f"\n{len(results) - len(bad)}/{len(results)} passed"); sys.exit(1 if bad else 0)

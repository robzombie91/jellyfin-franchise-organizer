"""Phase 9.3 fixtures on the instance from run_phase93.sh: Pokémon (1,297-entry franchise via build_franchise.py), Alpha/Beta (mixed, overlapping season numbers,
specials, two films), Year Franchise (year-numbered seasons + a loose series), Solo Films (movie-only), a restricted user. Artwork: Alpha/Beta automatic with member
poster, Year Franchise with an uploaded poster and backdrop, Solo Films automatic. Usage: python3 phase93_setup.py   (JF from harness.sh ip)"""
import os, subprocess, sys, struct, zlib
from testlib import *

HERE = os.path.dirname(os.path.abspath(__file__))
fr = lambda: {f["Name"]: f["Id"] for f in get(ADMIN)["Items"]}
if "Pokémon" not in fr():
    subprocess.run([sys.executable, os.path.join(HERE, "../../tools/pokemon/franchise/build_franchise.py"), "--url", jf.BASE, "--token-file", os.path.join(HERE, ".token"), "--user-name", "test", "--apply"], check=True, stdout=subprocess.DEVNULL)
sid = {s["Name"]: s["Id"] for s in items("IncludeItemTypes=Series")}
mid = {m["Name"]: m["Id"] for m in items("IncludeItemTypes=Movie")}
def make(name, ids):
    if name in fr(): return fr()[name]
    code, res, raw, _ = create(name, ids); assert code in (200, 201), raw[:300]
    return res["Franchise"]["Id"]
ab = make("Alpha Beta", [sid["Alpha Saga"], mid["Alpha Movie"], sid["Beta Saga"], mid["Beta Movie"]])
yr = make("Year Franchise", [sid["Year Show"], sid["Loose Show"]])
solo = make("Solo Films", [mid["Solo One"], mid["Solo Two"], mid["Solo Three"]])

# Long Franchise: a 75-episode season 1 with a film anchored after episode 10, season 2 (3 episodes) and season 3 (2 episodes, hidden by a season override).
lg = make("Long Franchise", [sid["Long Show"]])
def edit(fid, method, path, body=None):
    dd, etag = detail(fid); code, res, raw, _ = req(method, f"{ADMIN}/{fid}{path}", body=body, headers={"If-Match": etag}); assert code in (200, 201, 204), (path, raw[:300]); return res
dl, _ = detail(lg); lview = dl["Views"][0]["Id"]
if not any(n.get("type") == "item" for n in dl["Views"][0]["Nodes"]):
    edit(lg, "POST", f"/Views/{lview}/Nodes", {"Type": "item", "ItemId": mid["Long Movie"], "Category": "Movie", "Index": 1, "AnchorSeriesItemId": sid["Long Show"], "AnchorSeason": 1, "AnchorEpisode": 10, "AnchorPlacement": "After"})
    dl, _ = detail(lg); node = next(n["Id"] for n in dl["Views"][0]["Nodes"] if n.get("type") != "item")
    edit(lg, "PUT", f"/Views/{lview}/Overrides", {"NodeId": node, "SeasonNumber": 3, "Hidden": True})

# Trim Franchise: S1 (6 eps) with a film anchored after episode 2, episode 1x4 hidden; S2 (5 eps) with 2x2 hidden; a group "Extras" holding a special film.
tr = make("Trim Franchise", [sid["Trim Show"]])
dtr, _ = detail(tr); tview = dtr["Views"][0]["Id"]
if not any(n.get("type") == "item" for n in dtr["Views"][0]["Nodes"]):
    edit(tr, "POST", f"/Views/{tview}/Nodes", {"Type": "item", "ItemId": mid["Trim Movie"], "Category": "Movie", "Index": 1, "AnchorSeriesItemId": sid["Trim Show"], "AnchorSeason": 1, "AnchorEpisode": 2, "AnchorPlacement": "After"})
    dtr, _ = detail(tr); tnode = next(n["Id"] for n in dtr["Views"][0]["Nodes"] if n.get("type") != "item")
    for s_, e_ in ((1, 4), (2, 2)): edit(tr, "PUT", f"/Views/{tview}/EntryOverrides", {"NodeId": tnode, "Season": s_, "Episode": e_, "Hidden": True})
    edit(tr, "POST", f"/Views/{tview}/Nodes", {"Type": "group", "Name": "Extras", "GroupKind": "Category"})
    dtr, _ = detail(tr); grp = next(n["Id"] for n in dtr["Views"][0]["Nodes"] if n.get("type") == "group")
    edit(tr, "POST", f"/Views/{tview}/Nodes", {"Type": "item", "ItemId": mid["Trim Extra"], "Category": "Special", "ParentGroupId": grp})
# Marathon Franchise: one season of 720 episodes.
mf = make("Marathon Franchise", [sid["Marathon Show"]])

def png(w, h, base):
    import io
    from PIL import Image, ImageDraw
    im = Image.new("RGB", (w, h)); d = ImageDraw.Draw(im)
    for y in range(h): d.line([(0, y), (w, y)], fill=(base[0] + y * 60 // h, base[1] + y * 50 // h, base[2] + y * 40 // h))
    d.ellipse([w * .55, h * .08, w * .95, h * .08 + w * .4], fill=(255, 255, 255, 60)); d.text((w * .06, h * .85), "Custom artwork", fill=(255, 255, 255))
    out = io.BytesIO(); im.save(out, "PNG"); return out.getvalue()
import urllib.request, json
def stage(fid, data):
    r = urllib.request.Request(jf.BASE + f"{ADMIN}/{fid}/Artwork/Staging?fileName=art.png", method="POST", data=data,
                               headers={"Authorization": jf.AUTH + f', Token="{jf.token()}"', "Content-Type": "image/png"})
    with urllib.request.urlopen(r, timeout=60) as res: return json.load(res)["Token"]
def presentation(fid, body):
    code, p, raw, h = req("GET", f"{ADMIN}/{fid}/Presentation")
    code, out, raw, _ = req("PUT", f"{ADMIN}/{fid}/Presentation", body=body, headers={"If-Match": p["Version"]}); assert code == 200, raw[:300]
# Year Franchise: both uploaded (custom). Alpha Beta: poster from a member. Solo Films and Pokémon: automatic.
presentation(yr, {"ShowInLibrary": True, "HideOriginals": False, "PosterMode": "custom", "PosterUpload": stage(yr, png(600, 900, (40, 90, 160))),
                  "BackdropMode": "custom", "BackdropUpload": stage(yr, png(1280, 720, (160, 70, 40))), "Description": "Seasons numbered by year, plus a series without seasons."})
detail_ab, _ = detail(ab)
member = next(s["ItemId"] for s in detail_ab["Sources"] if s.get("ItemId") and "Saga" in (s.get("Reference", {}).get("Name") or "Saga"))
presentation(ab, {"ShowInLibrary": True, "HideOriginals": False, "PosterMode": "member", "PosterItemId": member})
print("franchises", fr())
def with_policy(name, folders, **changes):
    uid_, tok_ = make_user(name, folders)
    _, user, _, _ = req("GET", f"/Users/{uid_}"); code, _, raw, _ = req("POST", f"/Users/{uid_}/Policy", body={**user["Policy"], **changes}); assert code == 204, raw
    return uid_
vf = {v["Name"]: v["ItemId"] for v in get("/Library/VirtualFolders")}
print("limited user:", with_policy("limited", [vf["Anime"], vf["Movies"]], BlockedTags=["blockme"]))
print("restricted user:", make_user("movies-only", [next(v["ItemId"] for v in get("/Library/VirtualFolders") if v["Name"] == "Movies")])[0])

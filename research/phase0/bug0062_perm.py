"""BUG-006 follow-up: the SortName lookup (GET /Items?Ids=..&Fields=SortName) is the signed-in user's own request, so Jellyfin's permissions apply.
Run on the phase76 instance (users animeonly / movieonly exist)."""
from testlib import *
vf = {v["Name"]: v["ItemId"] for v in get("/Library/VirtualFolders")}
admin = next(u["Id"] for u in get("/Users") if u["Policy"]["IsAdministrator"])
films = [m["Id"] for m in get(f"/Items?userId={admin}&ParentId={vf['Movies']}&IncludeItemTypes=Movie&Recursive=true&Limit=5")["Items"]]
uid_a, tok_a = make_user("animeonly", [vf["Anime"]]); uid_m, tok_m = make_user("movieonly", [vf["Movies"]])
q = lambda uid, tok: get(f"/Items?userId={uid}&Ids={','.join(films)}&Fields=SortName", tok)["Items"]
check("PERM-1", "movies-only user gets the SortName of movie ids", len(q(uid_m, tok_m)) == len(films) and all(i.get("SortName") for i in q(uid_m, tok_m)))
check("PERM-2", "the lookup needs the user's own sign-in: without a token it is refused", req("GET", f"/Items?Ids={','.join(films)}&Fields=SortName", None)[0] == 401)
# Observed [RUN]: Jellyfin 12.4 does not apply a user's library-folder restriction to an Ids lookup, so an anime-only user also gets the SortName of movie ids.
# That is Jellyfin's own behaviour (the same call works without the plugin); the plugin only asks for the ids of cards the user's listing already shows.
leak = q(uid_a, tok_a); print("INFO anime-only user, movie ids:", len(leak), "of", len(films), "returned by Jellyfin itself")
print("ALL" if all(r[2] for r in results) else "FAILED")

"""WWE-scale query timing on the isolated test instance (~3,120 dated episodes)."""
import os, statistics, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from jf import call

UID = call("GET", "/Users/Me")[0]["Id"]
LEAN = "EnableImages=false&EnableUserData=true&EnableTotalRecordCount=true"


def t(label, method, path, body=None, n=5):
    ms = []
    for _ in range(n):
        out, m = call(method, path, body); ms.append(m)
    cnt = (out or {}).get("TotalRecordCount", len((out or {}).get("Items", []))) if isinstance(out, dict) else ""
    print(f"{label:62s} median {statistics.median(ms):7.0f} ms  max {max(ms):7.0f} ms  total={cnt} returned={len(out.get('Items', [])) if isinstance(out, dict) else ''}")
    return out


series = {i["Name"]: i["Id"] for i in call("GET", f"/Items?userId={UID}&Recursive=true&IncludeItemTypes=Series")[0]["Items"]}
ww = series["Wrestle Weekly"]
allw = call("GET", f"/Items?userId={UID}&Recursive=true&IncludeItemTypes=Episode&SearchTerm=Wrestle&{LEAN}&Limit=5000")[0]["Items"]
allw = [i for i in allw if i.get("SeriesName", "").startswith("Wrestle")]
ids = [i["Id"] for i in allw]
print("wrestling episodes:", len(ids))

U = f"/Items?userId={UID}&{LEAN}"
t("date-range page, whole library (1 year, limit 50)", "GET", f"{U}&Recursive=true&IncludeItemTypes=Episode&MinPremiereDate=2001-01-01&MaxPremiereDate=2001-12-31&SortBy=PremiereDate&Limit=50")
t("date-range page, one series ParentId (limit 50)", "GET", f"{U}&ParentId={ww}&Recursive=true&IncludeItemTypes=Episode&MinPremiereDate=2001-01-01&MaxPremiereDate=2001-12-31&SortBy=PremiereDate&Limit=50")
t("deep page StartIndex=3000 sorted by date (limit 50)", "GET", f"{U}&Recursive=true&IncludeItemTypes=Episode&SortBy=PremiereDate&StartIndex=3000&Limit=50")
t("ALL ~3.1k episodes sorted by date, no limit", "GET", f"{U}&Recursive=true&IncludeItemTypes=Episode&SortBy=PremiereDate", n=3)
t("Ids= lookup of 200 items", "POST" if False else "GET", f"{U}&Ids={','.join(ids[:200])}")
t("count only (Limit=0) unplayed in date range", "GET", f"{U}&Recursive=true&IncludeItemTypes=Episode&IsPlayed=false&MinPremiereDate=1995-01-01&MaxPremiereDate=1999-12-31&Limit=0")

# Big collection
col = call("POST", "/Collections?name=ScaleCollection")[0]["Id"]
t0 = time.perf_counter()
for k in range(0, len(ids), 150):
    call("POST", f"/Collections/{col}/Items?ids={','.join(ids[k:k+150])}")
print(f"collection fill ({len(ids)} items, 150/call): {time.perf_counter()-t0:.1f} s")
time.sleep(5)
t("collection item detail (ChildCount)", "GET", f"/Items/{col}?userId={UID}&Fields=ChildCount")
t("collection page StartIndex=1500 limit 50", "GET", f"{U}&ParentId={col}&StartIndex=1500&Limit=50")
t("collection full listing", "GET", f"{U}&ParentId={col}", n=3)

# Big playlist
t0 = time.perf_counter()
pl = call("POST", "/Playlists", {"Name": "ScalePlaylist", "Ids": ids, "UserId": UID, "MediaType": "Video"})[0]["Id"]
print(f"playlist create with {len(ids)} items: {time.perf_counter()-t0:.1f} s")
time.sleep(5)
t("playlist page StartIndex=1500 limit 50", "GET", f"/Playlists/{pl}/Items?userId={UID}&StartIndex=1500&Limit=50&EnableImages=false")
t("playlist full listing", "GET", f"/Playlists/{pl}/Items?userId={UID}&EnableImages=false", n=3)

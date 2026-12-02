"""Phase 6.1 artwork fixtures (isolated instance only): real image files for 'Dragon Ball Z Kai' (poster + backdrop, found by
Jellyfin in the series folder of the synthetic test media), and real Primary + Backdrop images set on the native collection of the
franchise 'Editor Test' through Jellyfin's own image API. 'Twins' keeps no artwork at all (placeholder case)."""
import base64, subprocess, time, urllib.request
from testlib import ADMIN, MEDIA, req, get, n
import jf

def jpg(path, w, h, color):
    subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-f", "lavfi", "-i", f"color=c={color}:s={w}x{h},drawtext=text='{color}':fontsize={h//8}:fontcolor=white:x=(w-tw)/2:y=(h-th)/2",
                    "-frames:v", "1", path], check=True)

kai = f"{MEDIA}/tv/Dragon Ball Z Kai"
jpg(f"{kai}/poster.jpg", 600, 900, "orange")
jpg(f"{kai}/fanart.jpg", 1280, 720, "navy")
req("POST", "/Library/Refresh")
time.sleep(25)
for _ in range(60):
    if not any(t["State"] == "Running" for t in get("/ScheduledTasks") if t["Key"] == "RefreshLibrary"):
        break
    time.sleep(2)
franchises = get(ADMIN)["Items"]
editor = next(f for f in franchises if f["Name"] == "Editor Test")
box = get(f"{ADMIN}/{editor['Id']}")["CollectionId"]
for kind, w, h, color in (("Primary", 600, 900, "purple"), ("Backdrop", 1280, 720, "darkgreen")):
    jpg(f"/tmp/fo-art-{kind}.jpg", w, h, color)
    data = base64.b64encode(open(f"/tmp/fo-art-{kind}.jpg", "rb").read())
    r = urllib.request.Request(jf.BASE + f"/Items/{box}/Images/{kind}", data=data, method="POST",
                               headers={"Authorization": jf.AUTH + f', Token="{jf.token()}"', "Content-Type": "image/jpeg"})
    print(kind, urllib.request.urlopen(r, timeout=60).status)
kai_id = next(s["Id"] for s in get("/Items?IncludeItemTypes=Series&Recursive=true")["Items"] if s["Name"] == "Dragon Ball Kai")
item = get(f"/Items/{kai_id}")
print("Kai images:", item.get("ImageTags"), len(item.get("BackdropImageTags", [])))

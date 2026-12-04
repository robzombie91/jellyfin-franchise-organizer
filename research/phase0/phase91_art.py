"""Phase 9.1: representative poster and backdrop artwork for the synthetic series of the isolated instance (generated gradients with the title; no real media).
Writes poster.png and backdrop.png next to each series in .data/media/tv, then asks the isolated server to refresh those series' images.
Needs JF in the environment (export JF=http://$(./harness.sh ip):8096) and the instance from run_phase77.sh. Usage: python3 phase91_art.py"""
import os, sys, colorsys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # also works under python -I, which drops the script folder from sys.path
import jf
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), ".data", "media", "tv")

def font(size):
    for name in ("DejaVuSans-Bold.ttf", "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf", "/usr/share/fonts/dejavu/DejaVuSans-Bold.ttf"):
        try: return ImageFont.truetype(name, size)
        except OSError: pass
    return ImageFont.load_default(size)

def art(title, w, h, hue):
    img = Image.new("RGB", (w, h))
    px = img.load()
    for y in range(h):
        for x in range(w):
            t = (x / w * .4 + y / h * .6)
            r, g, b = colorsys.hsv_to_rgb((hue + t * .12) % 1, .65, .78 - t * .5)
            px[x, y] = (int(r * 255), int(g * 255), int(b * 255))
    d = ImageDraw.Draw(img)
    d.ellipse([w * .55, -h * .15, w * 1.15, h * .45], fill=tuple(min(255, int(c * 1.25)) for c in px[int(w * .8), int(h * .1)]))
    size = max(18, w // 9)
    words = title.split()
    y = h * .55
    for word in words:
        d.text((w * .08, y), word, fill=(255, 255, 255), font=font(size))
        y += size * 1.2
    return img

for i, name in enumerate(sorted(os.listdir(ROOT))):
    folder = os.path.join(ROOT, name)
    if not os.path.isdir(folder): continue
    hue = (i * 0.23 + .05) % 1
    art(name, 400, 600, hue).save(os.path.join(folder, "poster.png"))
    art(name, 1280, 720, hue).save(os.path.join(folder, "backdrop.png"))
    print("art", name)

series = jf.call("GET", "/Items?IncludeItemTypes=Series&Recursive=true")[0]["Items"]
for s in series:
    jf.call("POST", f"/Items/{s['Id']}/Refresh?metadataRefreshMode=FullRefresh&imageRefreshMode=FullRefresh&replaceAllImages=true")
print("refresh requested for", len(series), "series")

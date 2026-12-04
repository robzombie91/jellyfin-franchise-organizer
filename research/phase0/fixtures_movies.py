"""Synthetic library for Phase 7.7 (BUG-006/007/008): a Movies library of native films with articles, numbers, an accent and a custom sort title, a
movie-only franchise's films among them, and two television series. Nothing is copied from real media. Usage: fixtures_movies.py <media root>"""
import os, subprocess, sys
from xml.sax.saxutils import escape

root = os.path.realpath(sys.argv[1])
if root.startswith("/mnt/"): sys.exit("refusing to write under /mnt")
os.makedirs(root, exist_ok=True)
clip = os.path.join(root, ".clip.mkv")
if not os.path.exists(clip):
    subprocess.run(["ffmpeg", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=size=160x90:rate=10", "-f", "lavfi", "-i", "sine=frequency=440", "-t", "3", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-shortest", clip], check=True)

def w(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    open(path, "w", encoding="utf-8").write(text)

def movie(name, year, premiered=None, sort=None, tmdb=None, plot=""):
    d = os.path.join(root, "movies", f"{name} ({year})")
    os.makedirs(d, exist_ok=True)
    dst = os.path.join(d, f"{name} ({year}).mkv")
    if os.path.exists(dst): os.remove(dst)
    os.link(clip, dst)
    w(os.path.join(d, f"{name} ({year}).nfo"), f'<?xml version="1.0"?>\n<movie><title>{escape(name)}</title>' + (f'<sorttitle>{escape(sort)}</sorttitle>' if sort else "") +
      f'<year>{year}</year><premiered>{premiered or str(year) + "-06-01"}</premiered><plot>{escape(plot)}</plot><uniqueid type="tmdb" default="true">{tmdb or 700000 + abs(hash(name)) % 90000}</uniqueid></movie>')

for n, y in [("Alpha Quest", 2001), ("The Brave Fox", 2005), ("A Quiet Night", 2010), ("Zeta Run", 2012), ("Mango 2", 2014), ("Mango 10", 2015), ("Éclair", 2016),
             ("Night Shift", 2008), ("Orbit", 2011), ("Delta Force", 2003), ("Charlie Moon", 2004), ("Kilo Echo", 2007), ("Lima Bravo", 2009), ("Sierra Hotel", 2013),
             ("Whiskey Tango", 2017), ("Yankee Zulu", 2019), ("Bravo Two", 2002), ("Foxtrot Dance", 2006), ("Golf Course", 2018), ("Hotel Room", 2020)]:
    movie(n, y)
import string
for L in string.ascii_uppercase:                                  # 260 more, so the Movies library spans several pages
    for k in range(1, 11):
        movie(f"{L}{L.lower()}ra {k:02d}", 1950 + k, tmdb=900000 + ord(L) * 20 + k)
movie("Custom Sorted", 2021, sort="AAA Custom Sorted")           # SortName differs from the title
# BUG-006 (production, 0.3.2.1): a block of films whose forced sort title differs completely from the visible title (production: "MCU 0001"...
# with titles like "Thor", "Black Widow"). Listed by SortName they sit among the D films on page 1 but their titles read Z..B, out of order.
for n, title in enumerate(["Zulu Dawn", "Black Widow Rising", "Thorn Ridge", "Ant Colony", "Winter Soldier Rest", "Civil Harbor", "Quantum Gate", "Yellow Tide",
                           "Endgame Hour", "Cobalt Strike", "Xenon Falls", "Dark World Atlas", "Panther Run", "Vision Quest", "Ragnarok Eve", "Strange Doctorate",
                           "Marvel Mirror", "Eternal Sun", "Guardian Dust", "Infinity Door", "Homecoming Lane", "Far Shore", "Shang Echo", "Widow Web"], 1):
    movie(title, 2000 + n, sort=f"Dzmcu {n:04d}", tmdb=960000 + n)
# the movie-only franchise "Nova Saga" (released out of order on purpose) and one unrelated look-alike
movie("Nova Saga Return", 2006, premiered="2006-03-01", plot="The second film.")
movie("Nova Saga Beginning", 2000, premiered="2000-05-05", plot="The first film.")
movie("Nova Saga End", 2012, premiered="2012-09-09", plot="The last film.")
movie("Nova Unrelated", 2022)
# a franchise whose place is on page 1, inside the forced-sort block's page (BUG-006 in production: the Matrix, Digimon, Dragon Ball)
for k, y in ((1, 1999), (2, 2003), (3, 2008)):
    movie(f"Delta Saga {k}", y, premiered=f"{y}-04-01", plot="A page-one franchise.")
for show, eps in (("Orion Show", 3), ("Vega Show", 3)):
    base = os.path.join(root, "tv", show)
    w(os.path.join(base, "tvshow.nfo"), f'<?xml version="1.0"?>\n<tvshow><title>{show}</title><premiered>2010-01-01</premiered><uniqueid type="tmdb" default="true">{800000 + len(show)}</uniqueid></tvshow>')
    for e in range(1, eps + 1):
        p = os.path.join(base, "Season 01", f"{show} - S01E{e:02d}.mkv")
        os.makedirs(os.path.dirname(p), exist_ok=True)
        if os.path.exists(p): os.remove(p)
        os.link(clip, p)
        w(p[:-4] + ".nfo", f'<?xml version="1.0"?>\n<episodedetails><title>Episode {e}</title><season>1</season><episode>{e}</episode><aired>2010-01-{e:02d}</aired></episodedetails>')
print("ok")

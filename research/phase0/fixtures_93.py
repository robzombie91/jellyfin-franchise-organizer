"""Phase 9.3 synthetic fixtures (isolated instance only): small series and films that exercise the franchise page: two series with overlapping season numbers
(Alpha/Beta Saga, with specials), a series with YEAR-numbered seasons, a series whose episodes have no season at all, films for a mixed and a movie-only franchise.
Tiny synthetic clips and generated NFOs; nothing from real media. Usage: fixtures_93.py <media root>  (after fixtures_pokemon.py, which makes .clip.mkv)"""
import os, sys
from xml.sax.saxutils import escape

root = os.path.realpath(sys.argv[1])
if root.startswith("/mnt/"): sys.exit("refusing to write under /mnt")
clip = os.path.join(root, ".clip.mkv")
assert os.path.exists(clip), "run fixtures_pokemon.py first (it creates the clip)"

def w(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    open(path, "w", encoding="utf-8").write(text)

def series(name, tvdb, year):
    w(f"{root}/tv/{name}/tvshow.nfo", f'<?xml version="1.0"?>\n<tvshow><title>{escape(name)}</title><year>{year}</year><uniqueid type="tvdb" default="true">{tvdb}</uniqueid><tvdbid>{tvdb}</tvdbid><premiered>{year}-01-01</premiered><plot>{escape(name)} is a synthetic series for the franchise page.</plot></tvshow>\n')

def episode(name, season, ep, title, aired, folder=None, fname=None, tag=None):
    d = f"{root}/tv/{name}" + ("" if folder == "" else "/" + (folder or "Season %02d" % season))
    os.makedirs(d, exist_ok=True)
    base = f"{d}/{fname or '%s - S%02dE%02d' % (name, season, ep)}"
    if os.path.exists(base + ".mkv"): os.remove(base + ".mkv")
    os.link(clip, base + ".mkv")
    se = f"<season>{season}</season><episode>{ep}</episode>" if season is not None else ""
    w(base + ".nfo", f'<?xml version="1.0"?>\n<episodedetails><title>{escape(title)}</title>{se}<aired>{aired}</aired>{('<tag>' + tag + '</tag>') if tag else ''}</episodedetails>\n')

def movie(title, year, tmdb):
    d = f"{root}/movies/{title} ({year})"
    os.makedirs(d, exist_ok=True)
    f = f"{d}/{title} ({year})"
    if os.path.exists(f + ".mkv"): os.remove(f + ".mkv")
    os.link(clip, f + ".mkv")
    w(f + ".nfo", f'<?xml version="1.0"?>\n<movie><title>{escape(title)}</title><year>{year}</year><premiered>{year}-06-01</premiered><uniqueid type="tmdb" default="true">{tmdb}</uniqueid></movie>\n')

series("Alpha Saga", 910001, 2001); series("Beta Saga", 910002, 2005); series("Year Show", 910003, 2003); series("Loose Show", 910004, 2010)
for s in (1, 2):
    for e in range(1, 5):
        episode("Alpha Saga", s, e, f"Alpha {s}x{e}", f"2001-{s * 3:02d}-{e + 1:02d}")
        if e <= (4 if s == 1 else 3): episode("Beta Saga", s, e, f"Beta {s}x{e}", f"2005-{s * 3:02d}-{e + 1:02d}")
for e in (1, 2): episode("Alpha Saga", 0, e, f"Alpha Special {e}", f"2001-12-{e:02d}")
for y in (2003, 2004, 2005):
    for e in range(1, 7): episode("Year Show", y, e, f"Year {y} show {e}", f"{y}-{e:02d}-10")
for n, t in enumerate(("Opening Night", "Second Wind", "Final Hour"), start=1):
    episode("Loose Show", None, n, t, f"2010-0{n}-05", folder="", fname=f"Loose Show {t}")
# Review remediation: Trim Show (hidden episodes, an anchored film, a group, episodes a limited user cannot see) and Marathon Show (720 episodes in one season).
series("Trim Show", 910006, 2018); series("Marathon Show", 910007, 2012)
for s_, n in ((1, 6), (2, 5)):
    for e in range(1, n + 1): episode("Trim Show", s_, e, f"Trim {s_}x{e}", f"2018-{s_ * 2:02d}-{e:02d}", tag="blockme" if (s_, e) in ((1, 3), (1, 6)) else None)
for e in range(1, 721): episode("Marathon Show", 1, e, f"Marathon {e}", f"2012-{(e - 1) // 60 + 1:02d}-{(e - 1) % 28 + 1:02d}")
series("Long Show", 910005, 2015)
for e in range(1, 76): episode("Long Show", 1, e, f"Long 1x{e}", f"2015-{(e - 1) // 28 + 1:02d}-{(e - 1) % 28 + 1:02d}")
for s_, n in ((2, 3), (3, 2)):
    for e in range(1, n + 1): episode("Long Show", s_, e, f"Long {s_}x{e}", f"2016-{s_:02d}-{e:02d}")
for title, year, tmdb in (("Trim Movie", 2018, 910107), ("Trim Extra", 2019, 910108), ("Long Movie", 2015, 910106), ("Alpha Movie", 2004, 910101), ("Beta Movie", 2006, 910102), ("Solo One", 2010, 910103), ("Solo Two", 2012, 910104), ("Solo Three", 2014, 910105)):
    movie(title, year, tmdb)
print("fixtures_93 written")

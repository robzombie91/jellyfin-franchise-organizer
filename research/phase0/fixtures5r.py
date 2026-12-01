"""Synthetic fixtures for the remediation acceptance (P5-R), written under .data/media. Never real media.

Usage: fixtures5r.py <media root>
"""
import os, sys

root = sys.argv[1]
clip = os.path.join(root, ".clip.mkv")


def link(path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    if os.path.exists(path):
        os.remove(path)
    os.link(clip, path)


def show(name, tvdb):
    base = os.path.join(root, "tv", name)
    os.makedirs(base, exist_ok=True)
    ids = f'<uniqueid type="tvdb" default="true">{tvdb}</uniqueid><tvdbid>{tvdb}</tvdbid>'
    open(os.path.join(base, "tvshow.nfo"), "w").write(f'<?xml version="1.0"?>\n<tvshow><title>{name}</title>{ids}</tvshow>\n')
    return base


def episode(base, name, season, number, folder, stem_tail=None, aired=None, tag=""):
    d = os.path.join(base, folder)
    stem = os.path.join(d, f"{name} - S{season:02}E{number:02}" + (stem_tail or ""))
    link(stem + ".mkv")
    ax = f"<aired>{aired}</aired>" if aired else ""
    open(stem + ".nfo", "w").write(f'<?xml version="1.0"?>\n<episodedetails><title>{name} {season}x{number}</title><season>{season}</season><episode>{number}</episode>{ax}{tag}</episodedetails>\n')


def movie(name, year, premiered, tmdb):
    d = os.path.join(root, "movies", f"{name} ({year})")
    link(os.path.join(d, f"{name} ({year}).mkv"))
    open(os.path.join(d, "movie.nfo"), "w").write(f'<?xml version="1.0"?>\n<movie><title>{name}</title><year>{year}</year><premiered>{premiered}</premiered><uniqueid type="tmdb" default="true">{tmdb}</uniqueid></movie>\n')


movie("Fixture Movie A", 2013, "2013-03-30", 990011)
movie("Fixture Movie B", 2015, "2015-04-18", 990012)

# Seasons numbered by year (P5-H-1).
yearly = show("Year Seasons", 990031)
for season in (2019, 2020):
    for e in (1, 2):
        episode(yearly, "Year Seasons", season, e, f"Season {season}", aired=f"{season}-0{e}-01")

# One file holding episodes 5 and 6 (P5-M-1).
multi = show("Multi File", 990032)
for e in (1, 2, 3, 4):
    episode(multi, "Multi File", 1, e, "Season 01", aired=f"2012-0{e}-01")
episode(multi, "Multi File", 1, 5, "Season 01", stem_tail="-E06", aired="2012-05-01")

# Two series, one episode of the first carries a tag for the permission-change check.
for name, tvdb in (("Twin A", 990021), ("Twin B", 990022)):
    base = show(name, tvdb)
    for e in (1, 2, 3):
        episode(base, name, 1, e, "Season 01", aired=f"2012-03-0{e}", tag="<tag>blockme</tag>" if (name == "Twin A" and e == 3) else "")
print("fixtures written")

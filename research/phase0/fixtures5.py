"""Synthetic fixtures for the Phase 5 acceptance, written under .data/media (never real media).

Usage: fixtures5.py <media root>
"""
import os, sys

root = sys.argv[1]
clip = os.path.join(root, ".clip.mkv")


def link(path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    if os.path.exists(path):
        os.remove(path)
    os.link(clip, path)


def series(name, tvdb, episodes, library="tv"):
    """episodes: (season or None, number, aired or None, extra xml, folder or None)."""
    base = os.path.join(root, library, name)
    os.makedirs(base, exist_ok=True)
    ids = f'<uniqueid type="tvdb" default="true">{tvdb}</uniqueid><tvdbid>{tvdb}</tvdbid>' if tvdb else ""
    open(os.path.join(base, "tvshow.nfo"), "w").write(f'<?xml version="1.0"?>\n<tvshow><title>{name}</title>{ids}</tvshow>\n')
    for season, number, aired, extra, folder in episodes:
        d = os.path.join(base, folder) if folder else base
        stem = os.path.join(d, f"{name} - " + (f"S{season:03}E{number:03}" if season is not None else f"E{number:03}"))
        link(stem + ".mkv")
        sx = f"<season>{season}</season>" if season is not None else ""
        ax = f"<aired>{aired}</aired>" if aired else ""
        open(stem + ".nfo", "w").write(f'<?xml version="1.0"?>\n<episodedetails><title>{name} {season}x{number}</title>{sx}<episode>{number}</episode>{ax}{extra}</episodedetails>\n')


def movie(name, year, premiered, tmdb):
    d = os.path.join(root, "movies", f"{name} ({year})")
    link(os.path.join(d, f"{name} ({year}).mkv"))
    open(os.path.join(d, "movie.nfo"), "w").write(f'<?xml version="1.0"?>\n<movie><title>{name}</title><year>{year}</year><premiered>{premiered}</premiered><uniqueid type="tmdb" default="true">{tmdb}</uniqueid></movie>\n')


movie("Fixture Movie A", 2013, "2013-03-30", 990011)
movie("Fixture Movie B", 2015, "2015-04-18", 990012)
movie("Dragon Ball OVA", 2010, "2010-05-05", 990002)

# Identical dates across two series; one episode carries a tag for the blocked-tag check.
for name, tvdb in (("Twin A", 990021), ("Twin B", 990022)):
    series(name, tvdb, [(1, e, f"2012-03-0{e}", "<tag>blockme</tag>" if (name == "Twin A" and e == 3) else "", "Season 01") for e in (1, 2, 3)])
# Missing dates: episodes 2 and 3 have none, so they inherit episode 1's; the whole of Never Dated has none.
series("Undated Show", 990023, [(1, 1, "2012-01-01", "", "Season 01"), (1, 2, None, "", "Season 01"), (1, 3, None, "", "Season 01"), (1, 4, "2012-06-01", "", "Season 01")])
series("Never Dated", 990024, [(1, 1, None, "", "Season 01"), (1, 2, None, "", "Season 01")])
# More than 200 seasons, plus an episode with no season at all.
series("Many Seasons", 990025, [(s, 1, f"2000-{(s % 12) + 1:02}-01", "", f"Season {s:03}") for s in range(1, 251)] + [(None, 1, "2001-01-01", "", None)])
print("fixtures written")

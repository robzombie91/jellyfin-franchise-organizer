"""Synthetic series for the 0.3.1.1 defects (BUG-001 placement among many titles, incl. leading articles and digits), under
.data/media/tv. Never real media. Usage: fixtures_bugs.py <media root>"""
import os, sys
root = sys.argv[1]
clip = os.path.join(root, ".clip.mkv")
names = ["3-gatsu no Lion", "86", "Akira", "The Apothecary Diaries", "Attack on Titan", "Bleach", "Cowboy Bebop", "Death Note",
         "Demon Slayer", "Dr. Stone", "Fullmetal Alchemist", "Gintama", "Hunter x Hunter", "Naruto", "One Piece",
         "The Promised Neverland", "Re Zero", "Steins Gate", "Vinland Saga", "Yu Yu Hakusho"]
for i, name in enumerate(names):
    base = os.path.join(root, "tv", name)
    os.makedirs(os.path.join(base, "Season 1"), exist_ok=True)
    open(os.path.join(base, "tvshow.nfo"), "w").write(f'<?xml version="1.0"?>\n<tvshow><title>{name}</title><uniqueid type="tvdb" default="true">{880000 + i}</uniqueid></tvshow>\n')
    ep = os.path.join(base, "Season 1", f"{name} - S01E01.mkv")
    if os.path.exists(ep): os.remove(ep)
    os.link(clip, ep)

"""Synthetic Pokémon library for the isolated instance (Phase 7.4), built from the read-only metadata snapshot
(tools/pokemon/franchise/snapshot_library.py): the same series, seasons, episode numbers, names, dates, file names and movie folder names
as production, tiny synthetic clips instead of video, generated posters, generated NFOs. Nothing is copied from real media.
Usage: fixtures_pokemon.py <media root> <snapshot.json>      (series -> <root>/tv, movies -> <root>/movies)"""
import json, os, subprocess, sys
from xml.sax.saxutils import escape

root, snap_path = os.path.realpath(sys.argv[1]), sys.argv[2]
if root.startswith("/mnt/"): sys.exit("refusing to write under /mnt")
snap = json.load(open(snap_path, encoding="utf-8"))
os.makedirs(root, exist_ok=True)
clip = os.path.join(root, ".clip.mkv")
if not os.path.exists(clip):
    subprocess.run(["ffmpeg", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=size=160x90:rate=10", "-f", "lavfi", "-i", "sine=frequency=440", "-t", "3", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-shortest", clip], check=True)
poster_cache = {}


def poster(path, hue):
    """A flat-colour 2:3 poster; one generated file per colour, hard-linked."""
    src = poster_cache.get(hue)
    if not src:
        src = os.path.join(root, f".poster{len(poster_cache)}.jpg")
        subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-f", "lavfi", "-i", f"color=c={hue}:s=400x600", "-frames:v", "1", src], check=True)
        poster_cache[hue] = src
    if os.path.exists(path): os.remove(path)
    os.link(src, path)


def w(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    open(path, "w", encoding="utf-8").write(text)


def link(dst):
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    if os.path.exists(dst): os.remove(dst)
    os.link(clip, dst)


colors = ["0xCC3333", "0x3366CC", "0x339966", "0xCC9933", "0x7744AA"]
n_files = 0
for i, s in enumerate(snap["series"]):
    base = os.path.join(root, "tv", os.path.basename(s["path"]))
    ids = f'<uniqueid type="tmdb" default="true">{s["tmdb"]}</uniqueid>' + (f'<uniqueid type="tvdb">{s["tvdb"]}</uniqueid>' if s.get("tvdb") else "")
    w(os.path.join(base, "tvshow.nfo"), f'<?xml version="1.0"?>\n<tvshow><title>{escape(s["name"])}</title><year>{s["year"] or ""}</year><premiered>{s["premiere"]}</premiered>{ids}<plot>{escape((s.get("overview") or "")[:300])}</plot></tvshow>\n')
    poster(os.path.join(base, "folder.jpg"), colors[i % len(colors)])
    for e in s["episodes"]:
        season = e["season"] if e["season"] is not None else 0
        sdir = os.path.join(base, f"Season {season}" if "Pokemon" in s["path"] else f"Season {season:02d}")
        if "Pokemon" in s["path"] and season > 0 and "[Anime Time]" in (e["file"] or ""):
            sdir = os.path.join(base, "Season 0", "Specials")  # production layout: held specials sit in Season 0/Specials but their NFO/metadata say S1E44/S1E48
        f = os.path.join(sdir, e["file"] or f'{s["name"]} - S{season:02d}E{(e["episode"] or 0):02d}.mkv')
        link(f)
        aired = f"<aired>{e['date']}</aired>" if e["date"] else ""
        num = f"<season>{season}</season><episode>{e['episode']}</episode>" if e["episode"] is not None else f"<season>{season}</season>"
        w(os.path.splitext(f)[0] + ".nfo", f'<?xml version="1.0"?>\n<episodedetails><title>{escape(e["name"])}</title>{num}{aired}<runtime>{int(e["minutes"] or 20)}</runtime></episodedetails>\n')
        n_files += 1
for i, m in enumerate(snap["movies"]):
    d = os.path.join(root, "movies", m["folder"])
    link(os.path.join(d, m["file"]))
    w(os.path.join(d, os.path.splitext(m["file"])[0] + ".nfo"),
      f'<?xml version="1.0"?>\n<movie><title>{escape(m["name"])}</title><year>{m["year"] or ""}</year><premiered>{m["date"]}</premiered><runtime>{int(m["minutes"] or 20)}</runtime><uniqueid type="tmdb" default="true">{m["tmdb"]}</uniqueid>' + (f'<uniqueid type="imdb">{m["imdb"]}</uniqueid>' if m.get("imdb") else "") + f'<plot>{escape((m.get("overview") or "")[:300])}</plot></movie>\n')
    poster(os.path.join(d, "poster.jpg"), colors[(i + 2) % len(colors)])
    n_files += 1
print("files", n_files)

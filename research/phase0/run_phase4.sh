#!/usr/bin/env bash
# Phase 4 acceptance on a freshly reset isolated instance. Reads (never writes) the two series folders.
# Usage: run_phase4.sh <DBZ Kai dir> <DBZ Super dir>
set -euo pipefail
cd "$(dirname "$(realpath "$0")")"
[ $# -eq 2 ] || { sed -n 3,4p "$0" >&2; exit 2; }
./harness.sh reset
./harness.sh noft
chmod -f u+w .data/config/data/collections 2>/dev/null || true
rm -rf .data/media .data/noplugin .data/away .data/v1plugin
./harness.sh media --no-wwe --mirror "$1" --mirror "$2"
# A synthetic OVA movie, beside the Saga movie the generator already makes.
d=".data/media/movies/Dragon Ball OVA (2010)"; mkdir -p "$d"
ln -f .data/media/.clip.mkv "$d/Dragon Ball OVA (2010).mkv"
printf '<?xml version="1.0"?>\n<movie><title>Dragon Ball OVA</title><year>2010</year><uniqueid type="tmdb" default="true">990002</uniqueid></movie>\n' > "$d/movie.nfo"
./harness.sh up >/dev/null
export JF="http://$(./harness.sh ip):8096"
python -I jf.py setup
python -I jf.py libs
python -B phase4.py

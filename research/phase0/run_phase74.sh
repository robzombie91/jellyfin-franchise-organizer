#!/usr/bin/env bash
# Phase 7.4 isolated instance: synthetic Pokémon library (Anime = /media/tv, Movies = /media/movies) built from the metadata snapshot,
# File Transformation installed, plugin from dist/. Leaves the instance running. Usage: run_phase74.sh <snapshot.json>
set -euo pipefail
cd "$(dirname "$(realpath "$0")")"
[ $# -ge 1 ] || { sed -n 2,3p "$0" >&2; exit 2; }
SNAP="$(realpath "$1")"
./harness.sh reset
./harness.sh noft
chmod -f u+w .data/config/data/collections 2>/dev/null || true
rm -rf .data/media
mkdir -p .data/media
python3 -I fixtures_pokemon.py "$(pwd)/.data/media" "$SNAP"
./harness.sh ft >/dev/null
rm -rf .data/config/plugins/FtProbe_*
./harness.sh up >/dev/null
export JF="http://$(./harness.sh ip):8096"
python -I jf.py setup
python - <<'PY'
import jf, time
jf.add_library("Anime", "tvshows", "/media/tv")
jf.add_library("Movies", "movies", "/media/movies")
t = time.time(); jf.call("POST", "/Library/Refresh"); jf.wait_scan(); print("scan secs", round(time.time() - t))
PY
echo "READY $JF"

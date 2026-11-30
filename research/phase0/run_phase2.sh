#!/usr/bin/env bash
# Resets the isolated test instance and runs the Phase 2 acceptance checks.
# Usage: run_phase2.sh <series dir to mirror>...   (read-only sources; expects DBZ Kai and Dragonball Super)
set -euo pipefail
cd "$(dirname "$(realpath "$0")")"
./harness.sh reset
./harness.sh noft
rm -rf .data/media .data/noplugin   # synthetic fixtures only
args=(--no-wwe); for d in "$@"; do args+=(--mirror "$d"); done
./harness.sh media "${args[@]}"
# Second library: a restricted series, and a duplicate of "Saga Two" with the same provider ID.
two=.data/media/tv2; mkdir -p "$two"
for pair in "Vault Show:900099" "Saga Two Mirror:900002"; do
  name="${pair%:*}"; id="${pair#*:}"; mkdir -p "$two/$name/Season 01"
  printf '<?xml version="1.0"?>\n<tvshow><title>%s</title><uniqueid type="tvdb" default="true">%s</uniqueid><tvdbid>%s</tvdbid></tvshow>\n' "$name" "$id" "$id" > "$two/$name/tvshow.nfo"
  ln -f .data/media/.clip.mkv "$two/$name/Season 01/$name - S01E001.mkv"
done
./harness.sh up >/dev/null
export JF="http://$(./harness.sh ip):8096"
python -I jf.py setup
python -B -c 'import jf; jf.add_library("Restricted", "tvshows", "/media/tv2")'
python -I jf.py libs
python -B phase2.py

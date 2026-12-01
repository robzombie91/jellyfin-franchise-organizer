#!/usr/bin/env bash
# Resets the isolated test instance and runs the Phase 3 acceptance checks. Purely synthetic media.
set -euo pipefail
cd "$(dirname "$(realpath "$0")")"
./harness.sh reset
./harness.sh noft
chmod -f u+w .data/config/data/collections 2>/dev/null || true
rm -rf .data/media .data/noplugin .data/away   # synthetic fixtures only
./harness.sh media --no-wwe

series() { # library name tvdb-or-empty [extra-xml]
  local d=".data/media/$1/$2" ids=""
  [ -z "$3" ] || ids="<uniqueid type=\"tvdb\" default=\"true\">$3</uniqueid><tvdbid>$3</tvdbid>"
  mkdir -p "$d/Season 01"
  printf '<?xml version="1.0"?>\n<tvshow><title>%s</title>%s%s</tvshow>\n' "$2" "$ids" "${4:-}" > "$d/tvshow.nfo"
  ln -f .data/media/.clip.mkv "$d/Season 01/$2 - S01E001.mkv"
}
series tv "No Ids Show" ""
series tv "Rated Show" 900060 "<mpaa>TV-MA</mpaa><tag>hideshow</tag>"
series tv2 "Vault Show" 900099
series ext "Drive Show" 900050

./harness.sh up >/dev/null
export JF="http://$(./harness.sh ip):8096"
python -I jf.py setup
python -B -c 'import jf; jf.add_library("Restricted", "tvshows", "/media/tv2"); jf.add_library("Removable", "tvshows", "/media/ext")'
python -I jf.py libs
python -B phase3.py

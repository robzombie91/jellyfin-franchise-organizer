#!/usr/bin/env bash
# First-ever collection scenarios, each on a freshly reset instance. Purely synthetic media.
# Usage: run_first_collection.sh [scenario]...
set -uo pipefail
cd "$(dirname "$(realpath "$0")")"
[ $# -gt 0 ] || set -- api startup postscan kill:0.05 kill:0.15 kill:0.4 scan
rc=0
for scenario in "$@"; do
  echo "--- $scenario"
  # The scan scenario needs a scan long enough to act during it.
  wwe=--no-wwe; [ "$scenario" = scan ] && wwe=
  (
    set -e
    ./harness.sh reset >/dev/null 2>&1
    ./harness.sh noft
    chmod -f u+w .data/config/data/collections 2>/dev/null || true
    rm -rf .data/media .data/noplugin .data/away
    ./harness.sh media $wwe >/dev/null
    ./harness.sh up >/dev/null 2>&1
    export JF="http://$(./harness.sh ip):8096"
    python -I jf.py setup >/dev/null
    if [ "$scenario" = scan ]; then
      # The scenario itself starts the first scan.
      python -B -c 'import jf; jf.add_library("Shows", "tvshows", "/media/tv"); jf.add_library("Movies", "movies", "/media/movies")'
    else
      python -I jf.py libs >/dev/null
    fi
    python -B first_collection.py "$scenario"
  ) || rc=1
done
./harness.sh down >/dev/null 2>&1
echo "=== first collection exit $rc"; exit $rc

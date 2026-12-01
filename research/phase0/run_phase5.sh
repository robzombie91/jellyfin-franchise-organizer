#!/usr/bin/env bash
# Phase 5 acceptance on a freshly reset isolated instance. Reads (never writes) the two series folders.
# Includes the thousands-of-episodes timeline fixtures. Usage: run_phase5.sh <DBZ Kai dir> <DBZ Super dir>
set -euo pipefail
cd "$(dirname "$(realpath "$0")")"
[ $# -eq 2 ] || { sed -n 3,4p "$0" >&2; exit 2; }
./harness.sh reset
./harness.sh noft
chmod -f u+w .data/config/data/collections 2>/dev/null || true
rm -rf .data/media .data/noplugin .data/away .data/v1plugin
./harness.sh media --mirror "$1" --mirror "$2"     # includes the two synthetic wrestling shows (3,120 dated episodes)
python3 -I fixtures5.py "$(pwd)/.data/media"
./harness.sh up >/dev/null
export JF="http://$(./harness.sh ip):8096"
python -I jf.py setup
python -I jf.py libs
python -B phase5.py

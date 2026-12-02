#!/usr/bin/env bash
# Phase 6 acceptance instance: File Transformation installed, the two series mirrored read-only (NFOs only) plus synthetic
# fixtures, a franchise set up through the API. Usage: run_phase6.sh <DBZ Kai dir> <DBZ Super dir> [--keep]
# Leaves the instance running; browser checks follow in phase6.mjs.
set -euo pipefail
cd "$(dirname "$(realpath "$0")")"
[ $# -ge 2 ] || { sed -n 3,4p "$0" >&2; exit 2; }
./harness.sh reset
./harness.sh noft
chmod -f u+w .data/config/data/collections 2>/dev/null || true
rm -rf .data/media .data/noplugin .data/away .data/v1plugin
./harness.sh media --mirror "$1" --mirror "$2" --no-wwe
python3 -I fixtures5.py "$(pwd)/.data/media"
python3 -I fixtures5r.py "$(pwd)/.data/media"
./harness.sh ft >/dev/null
rm -rf .data/config/plugins/FtProbe_*
./harness.sh up >/dev/null
export JF="http://$(./harness.sh ip):8096"
python -I jf.py setup
python -I jf.py libs
python -B phase6_setup.py
echo "READY $JF"

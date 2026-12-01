#!/usr/bin/env bash
# Remediation acceptance (P5-R) on a freshly reset isolated instance. Purely synthetic media.
set -euo pipefail
cd "$(dirname "$(realpath "$0")")"
./harness.sh reset
./harness.sh noft
chmod -f u+w .data/config/data/collections 2>/dev/null || true
rm -rf .data/media .data/noplugin .data/away .data/v1plugin
./harness.sh media --no-wwe
python3 -I fixtures5r.py "$(pwd)/.data/media"
./harness.sh up >/dev/null
export JF="http://$(./harness.sh ip):8096"
python -I jf.py setup
python -I jf.py libs
python -B phase5r.py

#!/usr/bin/env bash
# Builds the release artifact from a CLEAN, committed tree in the pinned SDK image (./build.sh runs the unit tests).
# Usage: make-artifact.sh [output parent dir]   default: ~/jellyfin-unified-prod
# The output directory is named artifact-<version>-<commit> and holds the DLL, meta.json and SHA256SUMS.
# The commit is embedded in the DLL's version string, so the artifact identifies its source.
set -euo pipefail
cd "$(dirname "$(realpath "$0")")/../.."
[ -z "$(git status --porcelain)" ] || { echo "ERROR: the working tree is not clean; commit first" >&2; exit 1; }
commit="$(git rev-parse --short=7 HEAD)"
version="$(grep -oE '<Version>[^<]+' src/Jellyfin.Plugin.FranchiseOrganizer/Jellyfin.Plugin.FranchiseOrganizer.csproj | cut -d'>' -f2)"
out="${1:-$HOME/jellyfin-unified-prod}/artifact-$version-$commit"
[ ! -e "$out" ] || { echo "ERROR: $out already exists" >&2; exit 1; }
./build.sh >/dev/null
mkdir -p "$out"
cp dist/FranchiseOrganizer/Jellyfin.Plugin.FranchiseOrganizer.dll dist/FranchiseOrganizer/meta.json "$out/"
(cd "$out" && sha256sum Jellyfin.Plugin.FranchiseOrganizer.dll meta.json > SHA256SUMS)
chmod a-w "$out"/* "$out"   # archived artifacts are read-only; nothing may write into one (Jellyfin rewrites meta.json in any plugin directory it loads)
echo "artifact: $out"; cat "$out/SHA256SUMS"

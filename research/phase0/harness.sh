#!/usr/bin/env bash
# Controls the isolated test instance (docker-compose.yml). Test instance only.
#   harness.sh media [gen_media.sh options]   generate synthetic media into .data/media
#   harness.sh ft | noft                      install / remove File Transformation + probe
#   harness.sh up | down | restart | ip | logs
#   harness.sh reset                          delete server config and cache (keeps media)
set -euo pipefail
cd "$(dirname "$(realpath "$0")")"
export JF_UID="$(id -u)" JF_GID="$(id -g)"
DATA="$PWD/.data"
PLUGINS="$DATA/config/plugins"
FT_VER=3.0.3.0   # tag commit 2dd4279, the source audited in FEASIBILITY W1
FT_SHA=c608b2ccf802a2cd5fa48632565488a3f0d3ac52cbb51a9ea0c1b8849f8819e9
FT_URL="https://github.com/IAmParadox27/jellyfin-plugin-file-transformation/releases/download/$FT_VER/Release-12.4.0.zip"

prepare() {
  # Pre-create every mount point so Docker does not create any of them as root.
  mkdir -p "$PLUGINS/FranchiseOrganizer_0.1.0.0" "$DATA/cache" "$DATA/media" "$DATA/downloads"
  [ -f ../../dist/FranchiseOrganizer/meta.json ] || { echo "run ./build.sh first" >&2; exit 1; }
}
ip() { docker inspect jf-test --format '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}'; }

case "${1:-}" in
  media) shift; ./gen_media.sh "$DATA/media" "$@" ;;
  ft)
    prepare
    zip="$DATA/downloads/ft-$FT_VER.zip"
    [ -f "$zip" ] || curl -sSfL -o "$zip" "$FT_URL"
    echo "$FT_SHA  $zip" | sha256sum -c - >/dev/null
    dir="$PLUGINS/FileTransformation_$FT_VER"; rm -rf "$dir"; mkdir -p "$dir"
    unzip -qo "$zip" -d "$dir"
    (cd ../.. && ./build.sh dotnet publish research/phase0/ft-probe -c Release -o research/phase0/.data/probe-build >/dev/null)
    probe="$PLUGINS/FtProbe_0.0.0.1"; rm -rf "$probe"; mkdir -p "$probe"
    cp "$DATA/probe-build/FtProbe.dll" "$probe/"
    echo "installed; restart the instance" ;;
  hss)  # Home Screen Sections 3.0.4.0 (the production version) for the compatibility check; restart afterwards
    prepare
    zip="$DATA/downloads/hss-3.0.4.0.zip"
    [ -f "$zip" ] || curl -sSfL -o "$zip" "https://github.com/IAmParadox27/jellyfin-plugin-home-sections/releases/download/3.0.4.0/Release-12.4.0.zip"
    echo "4159d80ec83bc36dc9ab018ae805ef7919a5c113b3ee8ad160d9fb8525844ca8  $zip" | sha256sum -c - >/dev/null
    dir="$PLUGINS/HomeScreenSections_3.0.4.0"; rm -rf "$dir"; mkdir -p "$dir"; unzip -qo "$zip" -d "$dir"
    echo "installed; restart the instance" ;;
  noft) rm -rf "$PLUGINS"/FileTransformation_* "$PLUGINS"/FtProbe_* ;;
  up) prepare; docker compose up -d; ip ;;
  restart) prepare; docker compose up -d --force-recreate; ip ;;
  down) docker compose down ;;
  ip) ip ;;
  logs) docker logs jf-test 2>&1 ;;
  reset) docker compose down; rm -rf "$DATA/config" "$DATA/cache"; rm -f .token ;;
  *) sed -n '2,6p' "$0" >&2; exit 2 ;;
esac

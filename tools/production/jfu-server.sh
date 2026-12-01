#!/usr/bin/env bash
# Server-side steps for installing Franchise Organizer. Run with sudo. See PRODUCTION_INSTALL.md.
#
#   jfu-server.sh preflight                  read-only report
#   jfu-server.sh backup                     stop Jellyfin, archive data and config, verify, start
#   jfu-server.sh install <artifact dir>     requires a backup made in the last 24 hours
#   jfu-server.sh uninstall                  move the plugin and its data aside (run "jfu-api.py cleanup" first)
#   jfu-server.sh restore <backup dir>       replace data and config with a backup (loses later changes)
#
# Never touches media, jellyfin-web, other plugins or server settings.
set -euo pipefail

DATA="${JFU_DATA:-/var/lib/jellyfin}"
CONFIG="${JFU_CONFIG:-/etc/jellyfin}"
OWNER="${JFU_OWNER:-jellyfin:jellyfin}"
BACKUPS="${JFU_BACKUPS:-/var/backups/jellyfin-unified}"
URL="${JFU_URL:-http://127.0.0.1:8096}"
SERVICE="${JFU_SERVICE:-jellyfin.service}"
STOP="${JFU_STOP:-systemctl stop $SERVICE}"
START="${JFU_START:-systemctl start $SERVICE}"
RUNNING="${JFU_RUNNING:-systemctl is-active --quiet $SERVICE}"
PLUGIN_NAME=FranchiseOrganizer_0.1.0.0
DLL=Jellyfin.Plugin.FranchiseOrganizer.dll
# The artifact built from commit 70bf4b1 and tested in the isolated instance.
DLL_SHA=b5ffa54f35b582319ec1b3fd034e0b91c176ceaa220cbc7022db9bc110c60b88
META_SHA=ea8df25d8bc7d74fea5f48df00c4f631641d4894ba0e24114599755c32dd2839
PLUGIN="$DATA/plugins/$PLUGIN_NAME"

die() { echo "ERROR: $*" >&2; exit 1; }
say() { echo "== $*"; }
[ "${JFU_REHEARSAL:-0}" = 1 ] || [ "$(id -u)" = 0 ] || die "run with sudo"
[ -d "$DATA/plugins" ] && [ -d "$DATA/data" ] || die "$DATA does not look like a Jellyfin data directory"
[ -f "$CONFIG/system.xml" ] || die "$CONFIG/system.xml not found"

healthy() { [ "$(curl -s -m 3 "$URL/health" || true)" = Healthy ]; }
wait_healthy() { for _ in $(seq 1 180); do healthy && return 0; sleep 1; done; return 1; }
version() { curl -s -m 5 "$URL/System/Info/Public" | grep -oE '"Version":"[^"]*"' | cut -d'"' -f4; }
require_version() { local v; v="$(version)"; case "$v" in 12.4.*) say "server version $v" ;; *) die "server version '${v:-unknown}' is not 12.4" ;; esac; }

STOPPED=0
stop_server() {
  say "stopping Jellyfin"
  STOPPED=1
  eval "$STOP"
  ! eval "$RUNNING" || die "Jellyfin is still running"
}
start_server() {
  say "starting Jellyfin"
  eval "$START"
  wait_healthy || return 1
  STOPPED=0
  say "healthy"
}
# Whatever fails while the server is stopped, try to start it again.
trap 'if [ "$STOPPED" = 1 ]; then echo "== restarting Jellyfin after an interruption" >&2; eval "$START" || true; fi' EXIT

library_options() {
  local f
  for f in "$DATA"/root/default/*/options.xml; do
    [ -f "$f" ] || continue
    local name; name="$(basename "$(dirname "$f")")"
    local savers="unset (server default applies)"
    if grep -q '<MetadataSavers' "$f"; then
      savers="$(tr -d '\n\r' < "$f" | grep -oE '<MetadataSavers( />|>.*</MetadataSavers>)' | grep -oE '<string>[^<]*' | cut -d'>' -f2 | paste -sd, - || true)"
      savers="[$savers]"
    fi
    local local_; local_="$(grep -oE '<SaveLocalMetadata>[^<]*' "$f" | cut -d'>' -f2 || true)"
    local realtime; realtime="$(grep -oE '<EnableRealtimeMonitor>[^<]*' "$f" | cut -d'>' -f2 || true)"
    echo "library '$name': MetadataSavers=${savers} SaveLocalMetadata=${local_:-unset} RealtimeMonitor=${realtime:-unset}"
  done
}

preflight() {
  require_version
  healthy && say "health: Healthy" || die "server is not healthy"
  say "libraries"; library_options
  if compgen -G "$DATA/root/default/*/boxsets.collection" >/dev/null; then
    say "Collections library: present"
  else
    say "Collections library: ABSENT (the plugin would create the first one)"
  fi
  say "collections on disk: $(find "$DATA/data/collections" -mindepth 1 -maxdepth 1 -type d 2>/dev/null | wc -l)"
  say "plugin directories"; find "$DATA/plugins" -mindepth 1 -maxdepth 1 -type d -printf '%f\n' | sort
  [ ! -e "$PLUGIN" ] && say "Franchise Organizer: not installed" || say "Franchise Organizer: ALREADY PRESENT"
  [ ! -e "$DATA/plugins/configurations/FranchiseOrganizer" ] || say "Franchise Organizer data directory already exists"
  say "server settings"
  grep -hoE '<(EnableGrouping[A-Za-z]+|DisplaySpecialsWithinSeasons|EnableCaseSensitiveItemIds)>[^<]*' "$CONFIG/system.xml" | tr -d '<' | tr '>' '='
  if [ -f "$CONFIG/metadata.xml" ] || [ -f "$CONFIG/xbmcmetadata.xml" ]; then
    say "NFO saver settings"
    grep -hoE '<(SaveImagePathsInNfo|ReleaseDateFormat|UserId|EnablePathSubstitution)>[^<]*' "$CONFIG/xbmcmetadata.xml" 2>/dev/null | sed -E 's/<UserId>.+/<UserId>(set: watched state is written into NFO files)/' | tr -d '<' | tr '>' '=' || true
  fi
  say "sizes"; du -sh "$DATA" "$CONFIG" 2>/dev/null
  du -sh "$DATA/data" "$DATA/metadata" "$DATA/transcodes" 2>/dev/null || true
  say "free space for backups"; local at="$BACKUPS"; while [ ! -e "$at" ]; do at="$(dirname "$at")"; done; df -h "$at" | tail -1
}

backup() {
  require_version
  local dir; dir="$BACKUPS/$(date +%Y%m%d-%H%M%S)"
  mkdir -p "$dir"; chmod 700 "$BACKUPS" "$dir"
  local need free
  need=$(du -sk --exclude=transcodes "$DATA" "$CONFIG" | awk '{s+=$1} END {print s}')
  free=$(df -Pk "$dir" | awk 'NR==2 {print $4}')
  [ "$free" -gt $((need * 12 / 10)) ] || die "not enough free space for a backup (need about ${need} KiB, have ${free})"
  stop_server
  say "archiving to $dir"
  tar --create --gzip --file "$dir/data.tar.gz" --exclude=./transcodes --directory "$DATA" .
  tar --create --gzip --file "$dir/config.tar.gz" --directory "$CONFIG" .
  say "verifying the archives against the stopped server's files"
  tar --compare --gzip --file "$dir/data.tar.gz" --directory "$DATA" || die "data archive differs"
  tar --compare --gzip --file "$dir/config.tar.gz" --directory "$CONFIG" || die "config archive differs"
  (cd "$dir" && sha256sum data.tar.gz config.tar.gz > SHA256SUMS)
  touch "$dir/COMPLETE"
  start_server || die "Jellyfin did not become healthy after the backup"
  say "backup complete: $dir"; ls -lh "$dir"
}

recent_backup() {
  find "$BACKUPS" -mindepth 2 -maxdepth 2 -name COMPLETE -mmin -1440 2>/dev/null | sort | tail -1 | xargs -r dirname
}

install_plugin() {
  local from="${1:?usage: jfu-server.sh install <artifact dir>}"
  require_version
  echo "$DLL_SHA  $from/$DLL" | sha256sum -c - >/dev/null || die "plugin DLL is not the tested build"
  echo "$META_SHA  $from/meta.json" | sha256sum -c - >/dev/null || die "meta.json is not the tested file"
  [ ! -e "$PLUGIN" ] || die "$PLUGIN already exists"
  local backup_dir; backup_dir="$(recent_backup)"
  [ -n "$backup_dir" ] || die "no completed backup from the last 24 hours in $BACKUPS"
  (cd "$backup_dir" && sha256sum -c SHA256SUMS >/dev/null) || die "the latest backup fails its checksum"
  say "using backup $backup_dir"
  local since; since="$(date '+%Y-%m-%d %H:%M:%S')"
  stop_server
  mkdir "$PLUGIN"
  cp "$from/$DLL" "$from/meta.json" "$PLUGIN/"
  chown -R "$OWNER" "$PLUGIN"; chmod 755 "$PLUGIN"; chmod 644 "$PLUGIN"/*
  if ! start_server; then
    say "server did not become healthy; rolling back"
    eval "$STOP" || true; rm -rf "$PLUGIN"; STOPPED=1; start_server || die "still unhealthy: use restore"
    die "installation rolled back"
  fi
  [ "$(curl -s -o /dev/null -w '%{http_code}' -m 5 "$URL/FranchiseOrganizer/Health")" = 401 ] \
    || die "the plugin's Health route does not answer; run: jfu-server.sh uninstall"
  say "installed; Health route answers (401 without credentials, as expected)"
  if [ "${JFU_REHEARSAL:-0}" != 1 ]; then
    journalctl -u "$SERVICE" --since "$since" --no-pager -o cat | grep -E 'Franchise Organizer|FranchiseOrganizer|\[(ERR|FTL)\]' || true
  fi
}

uninstall() {
  [ -d "$PLUGIN" ] || die "the plugin is not installed"
  if compgen -G "$DATA/data/collections/*\[fo-*" >/dev/null; then
    [ "${1:-}" = --keep-collections ] \
      || die "franchise collections still exist; run 'jfu-api.py cleanup' first, or pass --keep-collections"
  fi
  local aside; aside="$BACKUPS/uninstalled-$(date +%Y%m%d-%H%M%S)"
  mkdir -p "$aside"; chmod 700 "$aside"
  stop_server
  mv "$PLUGIN" "$aside/"
  [ ! -e "$DATA/plugins/configurations/FranchiseOrganizer" ] || mv "$DATA/plugins/configurations/FranchiseOrganizer" "$aside/data"
  [ ! -e "$DATA/plugins/configurations/Jellyfin.Plugin.FranchiseOrganizer.xml" ] || mv "$DATA/plugins/configurations/Jellyfin.Plugin.FranchiseOrganizer.xml" "$aside/"
  start_server || die "Jellyfin did not become healthy: use restore"
  say "uninstalled; files kept in $aside"
}

restore() {
  local dir="${1:?usage: jfu-server.sh restore <backup dir>}"
  [ -f "$dir/COMPLETE" ] || die "$dir is not a completed backup"
  (cd "$dir" && sha256sum -c SHA256SUMS >/dev/null) || die "backup fails its checksum"
  echo "This replaces $DATA and $CONFIG with $dir."
  echo "Watch history and every other change made since that backup will be lost."
  [ "${JFU_REHEARSAL:-0}" = 1 ] || { read -r -p "Type RESTORE to continue: " answer; [ "$answer" = RESTORE ] || die "cancelled"; }
  local aside; aside="$BACKUPS/replaced-$(date +%Y%m%d-%H%M%S)"
  mkdir -p "$aside/data" "$aside/config"; chmod 700 "$aside"
  stop_server
  # Contents are moved, not the directories, so their ownership and any mount stay as they are.
  # transcodes is not in the backup; CONFIG may sit inside DATA in a rehearsal layout.
  find "$CONFIG" -mindepth 1 -maxdepth 1 -exec mv -t "$aside/config" {} +
  find "$DATA" -mindepth 1 -maxdepth 1 ! -name transcodes ! -path "$CONFIG" -exec mv -t "$aside/data" {} +
  tar --extract --gzip --same-permissions --file "$dir/data.tar.gz" --directory "$DATA"
  tar --extract --gzip --same-permissions --file "$dir/config.tar.gz" --directory "$CONFIG"
  start_server || die "Jellyfin did not become healthy after the restore; replaced files are in $aside"
  say "restored from $dir; the replaced files are in $aside"
}

case "${1:-}" in
  preflight) preflight ;;
  backup) backup ;;
  install) install_plugin "${2:-}" ;;
  uninstall) uninstall "${2:-}" ;;
  restore) restore "${2:-}" ;;
  *) sed -n '2,10p' "$0" >&2; exit 2 ;;
esac

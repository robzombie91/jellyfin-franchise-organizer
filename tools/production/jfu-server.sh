#!/usr/bin/env bash
# Server-side steps for installing Franchise Organizer. Run with sudo. See PRODUCTION_INSTALL.md.
#
#   jfu-server.sh preflight                  read-only report
#   jfu-server.sh backup                     stop Jellyfin, archive data and config, verify, start
#   jfu-server.sh install <artifact dir>     first installation of a known build; requires a backup from the last 24 hours
#   jfu-server.sh upgrade <artifact dir>     0.1.0.0 -> 0.3.0.0, 0.3.1.0 -> 0.3.1.1 or 0.3.1.1 -> 0.3.2.0 or 0.3.2.0 -> 0.3.2.1 or 0.3.2.1 -> 0.3.2.2 or 0.3.2.2 -> 0.4.0.0; requires a backup, snapshots the old plugin and its franchise data
#   jfu-server.sh rollback-upgrade <dir>     back to the snapshot made by 'upgrade' (0.3.1.1 -> 0.3.1.0 keeps all current data: same schema)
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
DLL=Jellyfin.Plugin.FranchiseOrganizer.dll
# Known builds: name, DLL and meta.json checksums. Only these are installed. (The hash of the source commit is embedded in each DLL.)
V1_NAME=FranchiseOrganizer_0.1.0.0   # commit 70bf4b1, installed in production on 2026-12-01
V1_DLL_SHA=b5ffa54f35b582319ec1b3fd034e0b91c176ceaa220cbc7022db9bc110c60b88
V1_META_SHA=ea8df25d8bc7d74fea5f48df00c4f631641d4894ba0e24114599755c32dd2839
V3_NAME=FranchiseOrganizer_0.3.0.0   # commit 981ed31 (Phase 6), reproducible with tools/production/make-artifact.sh
V3_DLL_SHA=d1b679ea18e71320b5e3dfcb3936058530dd7940eb6a92cc1718aed6ecd1941a
V3_META_SHA=761b371241eab2ca06dcfa5fc71efc3cc89d11e5de71bfffca6a69fdc3d05646
V31_NAME=FranchiseOrganizer_0.3.1.0  # commit 7296cf9 (Phase 6.1), installed in production (confirmed by the user 2026-12-02)
V31_DLL_SHA=4c17a992eec921c080b44eb589a031d7af504446a9d226d7bf567bbe01208c1e
V31_META_SHA=ac2e4dbddeec058e66271338b0540b2092f055d72b31746b844c16a233f6e0e8
V311_NAME=FranchiseOrganizer_0.3.1.1  # commit 7935392 (maintenance: BUG-001, BUG-002, BUG-003), reproducible with tools/production/make-artifact.sh
V311_DLL_SHA=2b72bcf42ea2e669706c12fea3cf9324bc791a5a93445ccc9f1f5a599c953529
V311_META_SHA=027f25521ca5a222ec2763e3afe98c1e42aab8dcc9e63bdde6d72319229c6d91
V312_NAME=FranchiseOrganizer_0.3.2.0  # commit 3a72aed (BUG-004: explicit display libraries), reproducible with tools/production/make-artifact.sh (built twice: identical)
V312_DLL_SHA=a40c11b8f0f3a3f9deca619164c54f5dce4851067d6efe017907dfff90b0bb15
V312_META_SHA=4d775b6e70d2f0b8b244b8cc6f671b7422c41034d392ab801276c64954698135
V3121_NAME=FranchiseOrganizer_0.3.2.1  # commit 2dd913f (BUG-006/007/008, frontend only), reproducible with tools/production/make-artifact.sh (built twice: identical)
V3121_DLL_SHA=30260e839884993d001d640cb81b0f4fdd5bd9a0506f40e1e09b68c0d1147458
V3121_META_SHA=4de896bc1da6a01abdc660aa2d99ac3538fb920064d666aa2b85e40467c20d30
V3122_NAME=FranchiseOrganizer_0.3.2.2  # commit 19c5a24 (BUG-006 SortName placement, frontend only), reproducible with tools/production/make-artifact.sh (built twice: identical)
V3122_DLL_SHA=1fda2c35c292627ac2ee180b4924eb7f6c2708593a8e4955e43436af60bb2f76
V3122_META_SHA=7c0c5f0ac73bc700a22d58a374dc7c6bf5771218db75b2b4043b474270eb6c2b
V400_NAME=FranchiseOrganizer_0.4.0.0  # commit e7fe138 (Phase 9.1 administration workspace, safer settings), reproducible with tools/production/make-artifact.sh (built twice: identical)
V400_DLL_SHA=0110fee0daf76166d8abccf4461461156c08c9e30f61145e0ee8e029083d1e4b
V400_META_SHA=4e1f662b87da9b0f4eb4751739636536bc84d434db2096c00483ab0406e0564e
V410_NAME=FranchiseOrganizer_0.4.1.0  # commit 49d90a5 (Phase 9.1.1 custom franchise artwork, reviewed), reproducible with tools/production/make-artifact.sh (built twice: identical)
V410_DLL_SHA=76194e0992f6dacf72ee7d3c051c05d614ee8de582bd55e74ed1a5e0dddc6c17
V410_META_SHA=3bd0d0c3718dc80df19e6cb165998ac60bb76ffdf4ae34b7f0a78fd3d908b47d
V500_NAME=FranchiseOrganizer_0.5.0.0  # commit 500a89d (Phase 9.3 franchise page and inline episode browser, reviewed and remediated), reproducible with tools/production/make-artifact.sh (built twice: identical)
V500_DLL_SHA=4eb4727997291ba54554e058e6ee172d7ccbbd06ebf38a6fdd1392000f462cec
V500_META_SHA=9bbb619eb5b6c91cb573ef5e8679e326dfa4041e37fa74066c404ca67c5c6626
V600_NAME=FranchiseOrganizer_0.6.0.0  # commit 6b8df7d (Phase 9.2 visual viewing-order editor and saved viewing preferences, reviewed and remediated), reproducible with tools/production/make-artifact.sh (built twice from clean clones: identical)
V600_DLL_SHA=6ad3391ab8da5332d51a4d60f3e51aed2c0f7bdfb0484faef2f26a20baaf5bed
V600_META_SHA=30c699a98c5292bb0f5349d4ead610d425d52c124c1a74fbdae4c0cbee45766f
FO_DATA="$DATA/plugins/configurations/FranchiseOrganizer"
FO_XML="$DATA/plugins/configurations/Jellyfin.Plugin.FranchiseOrganizer.xml"

die() { echo "ERROR: $*" >&2; exit 1; }
say() { echo "== $*"; }
[ "${JFU_REHEARSAL:-0}" = 1 ] || [ "$(id -u)" = 0 ] || die "run with sudo"
[ -d "$DATA/plugins" ] && [ -d "$DATA/data" ] || die "$DATA does not look like a Jellyfin data directory"
[ -f "$CONFIG/system.xml" ] || die "$CONFIG/system.xml not found"

# Which known build is this artifact directory? Prints its plugin directory name; dies for anything else.
identify() {
  local from="$1" dll meta
  dll="$(sha256sum "$from/$DLL" 2>/dev/null | cut -d' ' -f1)"; meta="$(sha256sum "$from/meta.json" 2>/dev/null | cut -d' ' -f1)"
  if [ "$dll" = "$V1_DLL_SHA" ] && [ "$meta" = "$V1_META_SHA" ]; then echo "$V1_NAME"
  elif [ "$dll" = "$V3_DLL_SHA" ] && [ "$meta" = "$V3_META_SHA" ]; then echo "$V3_NAME"
  elif [ "$dll" = "$V31_DLL_SHA" ] && [ "$meta" = "$V31_META_SHA" ]; then echo "$V31_NAME"
  elif [ "$dll" = "$V311_DLL_SHA" ] && [ "$meta" = "$V311_META_SHA" ]; then echo "$V311_NAME"
  elif [ "$dll" = "$V312_DLL_SHA" ] && [ "$meta" = "$V312_META_SHA" ]; then echo "$V312_NAME"
  elif [ "$dll" = "$V3121_DLL_SHA" ] && [ "$meta" = "$V3121_META_SHA" ]; then echo "$V3121_NAME"
  elif [ "$dll" = "$V3122_DLL_SHA" ] && [ "$meta" = "$V3122_META_SHA" ]; then echo "$V3122_NAME"
  elif [ "$dll" = "$V400_DLL_SHA" ] && [ "$meta" = "$V400_META_SHA" ]; then echo "$V400_NAME"
  elif [ "$dll" = "$V410_DLL_SHA" ] && [ "$meta" = "$V410_META_SHA" ]; then echo "$V410_NAME"
  elif [ "$dll" = "$V500_DLL_SHA" ] && [ "$meta" = "$V500_META_SHA" ]; then echo "$V500_NAME"
  elif [ "$dll" = "$V600_DLL_SHA" ] && [ "$meta" = "$V600_META_SHA" ]; then echo "$V600_NAME"
  else die "$from is not a known, tested build (DLL or meta.json checksum differs)"; fi
}
# DLL checksum of a known build, by plugin directory name.
known_dll_sha() { case "$1" in "$V1_NAME") echo "$V1_DLL_SHA" ;; "$V3_NAME") echo "$V3_DLL_SHA" ;; "$V31_NAME") echo "$V31_DLL_SHA" ;; "$V311_NAME") echo "$V311_DLL_SHA" ;; "$V312_NAME") echo "$V312_DLL_SHA" ;; "$V3121_NAME") echo "$V3121_DLL_SHA" ;; "$V3122_NAME") echo "$V3122_DLL_SHA" ;; "$V400_NAME") echo "$V400_DLL_SHA" ;; "$V410_NAME") echo "$V410_DLL_SHA" ;; "$V500_NAME") echo "$V500_DLL_SHA" ;; "$V600_NAME") echo "$V600_DLL_SHA" ;; *) die "unknown plugin directory $1" ;; esac; }
# The installed plugin directories of this plugin (any version).
installed() { find "$DATA/plugins" -mindepth 1 -maxdepth 1 -type d -name 'FranchiseOrganizer_*' -printf '%f\n' | sort; }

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
  [ -z "$(installed)" ] && say "Franchise Organizer: not installed" || say "Franchise Organizer installed: $(installed | paste -sd' ')"
  if [ -d "$FO_DATA" ]; then say "franchise files (schema versions)"; grep -ho '"[Ss]chemaVersion": *[0-9]*' "$FO_DATA"/franchises/*.json 2>/dev/null | sort | uniq -c || true; fi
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

# The newest FULL backup (made by 'backup': both archives present) from the last 24 hours. Pre-upgrade snapshots also carry a COMPLETE
# marker but hold only the plugin and its data; they are never a backup of the server, whatever their name sorts like.
recent_backup() {
  find "$BACKUPS" -mindepth 2 -maxdepth 2 -name COMPLETE -mmin -1440 -execdir test -f data.tar.gz -a -f config.tar.gz \; -printf '%T@ %h\n' 2>/dev/null \
    | sort -n | tail -1 | cut -d' ' -f2-
}

put_plugin() {  # put_plugin <artifact dir> <plugin dir name>: copy a verified artifact into place with the right owner and modes
  local dir="$DATA/plugins/$2"
  mkdir "$dir"
  cp "$1/$DLL" "$1/meta.json" "$dir/"
  chown -R "$OWNER" "$dir"; chmod 755 "$dir"; chmod 644 "$dir"/*
}
require_backup() {
  local backup_dir; backup_dir="$(recent_backup)"
  [ -n "$backup_dir" ] || die "no completed backup from the last 24 hours in $BACKUPS"
  (cd "$backup_dir" && sha256sum -c SHA256SUMS >/dev/null) || die "the latest backup fails its checksum"
  say "using backup $backup_dir"
}
health_route_ok() { [ "$(curl -s -o /dev/null -w '%{http_code}' -m 5 "$URL/FranchiseOrganizer/Health")" = 401 ]; }
show_log() { [ "${JFU_REHEARSAL:-0}" = 1 ] || journalctl -u "$SERVICE" --since "$1" --no-pager -o cat | grep -E 'Franchise Organizer|FranchiseOrganizer|FileTransformation|HomeScreenSections|\[(ERR|FTL)\]' || true; }

install_plugin() {
  local from="${1:?usage: jfu-server.sh install <artifact dir>}"
  require_version
  local name; name="$(identify "$from")"
  [ -z "$(installed)" ] || die "Franchise Organizer is already installed ($(installed | paste -sd' ')); use upgrade"
  [ ! -e "$FO_DATA" ] || [ "$name" != "$V1_NAME" ] || die "$FO_DATA already exists"
  require_backup
  local since; since="$(date '+%Y-%m-%d %H:%M:%S')"
  stop_server
  put_plugin "$from" "$name"
  if ! start_server; then
    say "server did not become healthy; rolling back"
    eval "$STOP" || true; rm -rf "$DATA/plugins/$name"; STOPPED=1; start_server || die "still unhealthy: use restore"
    die "installation rolled back"
  fi
  health_route_ok || die "the plugin's Health route does not answer; run: jfu-server.sh uninstall"
  say "installed $name; Health route answers (401 without credentials, as expected)"
  show_log "$since"
}

# Upgrade 0.1.0.0 -> 0.3.0.0, 0.3.1.0 -> 0.3.1.1 or 0.3.1.1 -> 0.3.2.0. The old plugin and its franchise data are copied to a snapshot first, so that
# rollback-upgrade can return to the previous version. Nothing else is touched: no media, no database.
upgrade() {
  local from="${1:?usage: jfu-server.sh upgrade <artifact dir>}"
  require_version
  local to cur; to="$(identify "$from")"; cur="$(installed)"
  case "$cur>$to" in
    "$V1_NAME>$V3_NAME"|"$V3_NAME>$V31_NAME"|"$V31_NAME>$V311_NAME"|"$V311_NAME>$V312_NAME"|"$V312_NAME>$V3121_NAME"|"$V3121_NAME>$V3122_NAME"|"$V3122_NAME>$V400_NAME"|"$V400_NAME>$V410_NAME"|"$V410_NAME>$V500_NAME"|"$V500_NAME>$V600_NAME") ;;
    *) die "unsupported upgrade: installed '$(echo "$cur" | paste -sd' ')' -> artifact $to (allowed: $V1_NAME -> $V3_NAME, $V3_NAME -> $V31_NAME, $V31_NAME -> $V311_NAME, $V311_NAME -> $V312_NAME, $V312_NAME -> $V3121_NAME, $V3121_NAME -> $V3122_NAME, $V3122_NAME -> $V400_NAME, $V400_NAME -> $V410_NAME, $V410_NAME -> $V500_NAME, $V500_NAME -> $V600_NAME)" ;;
  esac
  echo "$(known_dll_sha "$cur")  $DATA/plugins/$cur/$DLL" | sha256sum -c - >/dev/null || die "the installed plugin is not the known $cur build"
  [ -d "$FO_DATA" ] || die "$FO_DATA not found: nothing to upgrade"
  require_backup
  local snap; snap="$BACKUPS/pre-upgrade-$(date +%Y%m%d-%H%M%S)"
  local since; since="$(date '+%Y-%m-%d %H:%M:%S')"
  stop_server
  mkdir -p "$snap"; chmod 700 "$snap"
  cp -a "$DATA/plugins/$cur" "$snap/plugin"
  cp -a "$FO_DATA" "$snap/data"
  [ ! -e "$FO_XML" ] || cp -a "$FO_XML" "$snap/plugin-config.xml"
  echo "$cur" > "$snap/PREVIOUS"; echo "$to" > "$snap/UPGRADED_TO"
  (cd "$snap" && find . -type f ! -name SHA256SUMS -print0 | sort -z | xargs -0 sha256sum > SHA256SUMS)
  touch "$snap/COMPLETE"
  say "snapshot of the old plugin and its franchise data: $snap"
  mv "$DATA/plugins/$cur" "$snap/removed-plugin"   # two versions never sit side by side
  put_plugin "$from" "$to"
  if ! start_server; then
    say "server did not become healthy; returning to the old version"
    eval "$STOP" || true; STOPPED=1
    rm -rf "$DATA/plugins/$to"; mv "$snap/removed-plugin" "$DATA/plugins/$cur"
    start_server || die "still unhealthy: use restore with the full backup"
    die "upgrade rolled back (franchise data was not changed)"
  fi
  health_route_ok || die "the plugin's Health route does not answer; run: jfu-server.sh rollback-upgrade $snap"
  say "upgraded to $to; the snapshot for rollback is $snap"
  show_log "$since"
}

# Back to the version in a snapshot made by 'upgrade'. Rolling back 0.3.1.1 -> 0.3.1.0 swaps only the plugin: both write the same
# franchise schema, so every franchise file, setting (hiding, library cards, descriptions) and edit stays; 0.3.0.0 ignores the
# settings it does not know. Any other rollback (0.3.0.0 -> 0.1.0.0) also restores the snapshot's franchise files, because 0.1.0.0 cannot
# read what 0.3.0.0 writes; the newer files are moved aside, not deleted. Collections and watch history are never touched.
rollback_upgrade() {
  local snap="${1:?usage: jfu-server.sh rollback-upgrade <pre-upgrade dir>}"
  [ -f "$snap/COMPLETE" ] || die "$snap is not a completed pre-upgrade snapshot"
  (cd "$snap" && sha256sum -c SHA256SUMS >/dev/null) || die "the snapshot fails its checksum"
  local prev to
  prev="$(cat "$snap/PREVIOUS" 2>/dev/null || echo "$V1_NAME")"; to="$(cat "$snap/UPGRADED_TO" 2>/dev/null || echo "$V3_NAME")"
  [ "$(installed)" = "$to" ] || die "expected exactly $to to be installed, found: $(installed | paste -sd' ')"
  local compat=0; [ "$prev>$to" = "$V3_NAME>$V31_NAME" ] || [ "$prev>$to" = "$V31_NAME>$V311_NAME" ] || [ "$prev>$to" = "$V311_NAME>$V312_NAME" ] || [ "$prev>$to" = "$V312_NAME>$V3121_NAME" ] || [ "$prev>$to" = "$V3121_NAME>$V3122_NAME" ] || [ "$prev>$to" = "$V3122_NAME>$V400_NAME" ] || [ "$prev>$to" = "$V400_NAME>$V410_NAME" ] || [ "$prev>$to" = "$V410_NAME>$V500_NAME" ] || [ "$prev>$to" = "$V500_NAME>$V600_NAME" ] && compat=1
  echo "This returns to ${prev#FranchiseOrganizer_}."
  if [ "$compat" = 1 ]; then
    echo "Franchise files, presentation settings and edits made since the upgrade are kept (same schema); only the plugin is replaced."
  else
    echo "The franchise files saved in $snap are restored; edits made since the upgrade are kept aside (not applied)."
  fi
  if [ "$prev>$to" = "$V3122_NAME>$V400_NAME" ]; then
    echo "NOTE: 0.3.2.2 does not know custom sort names or chosen artwork: they are forgotten the next time 0.3.2.2 saves a setting. Everything else is kept."
  fi
  if [ "$prev>$to" = "$V400_NAME>$V410_NAME" ]; then
    echo "NOTE: 0.4.0.0 does not know uploaded franchise artwork: it stops showing it and forgets it the next time 0.4.0.0 saves a setting (the image files stay in $FO_DATA/artwork, harmless). Everything else is kept."
  fi
  if [ "$prev>$to" = "$V500_NAME>$V600_NAME" ]; then
    echo "NOTE: 0.5.0.0 does not read viewing preferences: it ignores the preferences folder (the files stay in $FO_DATA/preferences, untouched) and they are available again after the next upgrade to 0.6.0.0. Franchise edits made under 0.6.0.0 are kept."
  fi
  echo "Collections and watch history are not changed."
  [ "${JFU_REHEARSAL:-0}" = 1 ] || { read -r -p "Type ROLLBACK to continue: " answer; [ "$answer" = ROLLBACK ] || die "cancelled"; }
  local aside; aside="$BACKUPS/rolled-back-$(date +%Y%m%d-%H%M%S)"
  mkdir -p "$aside"; chmod 700 "$aside"
  local since; since="$(date '+%Y-%m-%d %H:%M:%S')"
  stop_server
  mv "$DATA/plugins/$to" "$aside/plugin"
  if [ "$compat" = 1 ]; then
    cp -a "$FO_DATA" "$aside/data-at-rollback"   # a record only; the live files stay
  else
    [ ! -e "$FO_DATA" ] || mv "$FO_DATA" "$aside/data"
    [ ! -e "$FO_XML" ] || mv "$FO_XML" "$aside/plugin-config.xml"
  fi
  cp -a "$snap/plugin" "$DATA/plugins/$prev"
  if [ "$compat" != 1 ]; then
    cp -a "$snap/data" "$FO_DATA"
    [ ! -e "$snap/plugin-config.xml" ] || cp -a "$snap/plugin-config.xml" "$FO_XML"
    chown -R "$OWNER" "$FO_DATA"
  fi
  chown -R "$OWNER" "$DATA/plugins/$prev"
  start_server || die "Jellyfin did not become healthy: use restore with the full backup (newer files are in $aside)"
  health_route_ok || die "the old plugin's Health route does not answer"
  say "rolled back to $prev; the $to plugin is in $aside"
  show_log "$since"
}

uninstall() {
  [ -n "$(installed)" ] || die "the plugin is not installed"
  [ "$(installed | wc -l)" = 1 ] || die "more than one version is installed: $(installed | paste -sd' ')"
  local PLUGIN="$DATA/plugins/$(installed)"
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
  upgrade) upgrade "${2:-}" ;;
  rollback-upgrade) rollback_upgrade "${2:-}" ;;
  uninstall) uninstall "${2:-}" ;;
  restore) restore "${2:-}" ;;
  *) sed -n '2,12p' "$0" >&2; exit 2 ;;
esac

#!/usr/bin/env bash
# Rehearses the supervised upgrade 0.1.0.0 -> 0.3.0.0 and its rollbacks on a disposable, production-like instance
# (NFO saver on, no Collections library at first, File Transformation 3.0.3.0 and Home Screen Sections 3.0.4.0 installed).
# Usage: rehearse_upgrade.sh <work dir> <old artifact dir> <new artifact dir> <series dir A> <series dir B>
# The series folders are read only: their NFO text is copied beside synthetic video. Never touches production.
set -euo pipefail
[ $# -eq 5 ] || { sed -n '2,6p' "$0" >&2; exit 2; }
here="$(dirname "$(realpath "$0")")"; repo="$(realpath "$here/../..")"
R="$(realpath -m "$1")"; old="$(realpath -e "$2")"; new="$(realpath -e "$3")"; a="$4"; b="$5"
case "$R/" in /mnt/*|/var/lib/*|/etc/*) echo "refusing work dir $R" >&2; exit 1 ;; esac
dl="$repo/research/phase0/.data/downloads"
[ -f "$dl/ft-3.0.3.0.zip" ] && [ -f "$dl/hss-3.0.4.0.zip" ] || { echo "run research/phase0/harness.sh ft and hss once to cache the plugin downloads" >&2; exit 1; }
export JFU_R="$R" JF_UID="$(id -u)" JF_GID="$(id -g)"
compose() { docker compose -f "$here/docker-compose.rehearsal.yml" "$@"; }
compose down >/dev/null 2>&1 || true
rm -rf "$R"; mkdir -p "$R/config/plugins" "$R/cache" "$R/out"; chmod 700 "$R/out"
for z in "ft-3.0.3.0:FileTransformation_3.0.3.0" "hss-3.0.4.0:HomeScreenSections_3.0.4.0"; do
  mkdir -p "$R/config/plugins/${z#*:}"; unzip -qo "$dl/${z%%:*}.zip" -d "$R/config/plugins/${z#*:}"
done
"$repo/research/phase0/gen_media.sh" "$R/media" --no-wwe --mirror "$a" --mirror "$b" >/dev/null
compose up -d >/dev/null 2>&1

export JFU_REHEARSAL=1 JFU_PROD_LIKE=1 JFU_DATA="$R/config" JFU_CONFIG="$R/config/config" JFU_BACKUPS="$R/backups" \
  JFU_OWNER="$(id -un):$(id -gn)" JFU_URL=http://172.31.250.10:8096 JFU_OUT="$R/out" JFU_KEY_FILE="$R/out/api-key" \
  JFU_STOP="docker stop jfu-rehearsal >/dev/null" JFU_START="docker start jfu-rehearsal >/dev/null" \
  JFU_RUNNING="docker ps -q --filter name=^jfu-rehearsal\$ | grep -q ."
server="$here/jfu-server.sh"; api="$here/jfu-api.py"; media="$here/jfu-media.py"; helper="$here/rehearse_helper.py"
fail=0
ok() { echo "PASS upgrade-rehearsal $*"; }
no() { echo "FAIL upgrade-rehearsal $*"; fail=1; }
check() { local what="$1"; shift; if "$@"; then ok "$what"; else no "$what"; fi; }
expect_refusal() { local what="$1"; shift; if "$@" >/dev/null 2>&1; then no "$what"; else ok "$what"; fi; }
FR="$R/config/plugins/configurations/FranchiseOrganizer/franchises"
files() { (cd "$FR" && sha256sum -- *.json | sort); }
settle() { sleep 20; python3 -B "$helper" wait; }
restart() { docker restart jfu-rehearsal >/dev/null; python3 -B "$helper" wait; }
browser() { node "$here/rehearse_upgrade.mjs" "$JFU_URL" "$R/out" "$1"; }
latest_snap() { ls -d "$R"/backups/pre-upgrade-*/ | sort | tail -1 | sed 's#/$##'; }
verify_all() {  # $1 = expected plugin version
  check "verify (collection, membership, media, metadata, playback, watch state, counts) with $1" python3 -I "$api" verify
  check "verify-upgrade for $1" python3 -I "$api" verify-upgrade "$1"
}

python3 -B "$helper" setup
manifest="$R/out/media-before.json"
python3 -I "$media" record "$manifest" "$R/media"

echo "--- starting state: 0.1.0.0 installed and the franchise created, as in production"
"$server" preflight
"$server" backup
expect_refusal "upgrade refused when nothing is installed" "$server" upgrade "$new"
"$server" install "$old"
python3 -I "$api" check
python3 -I "$api" baseline "/media/tv/$(basename "$a")" "/media/tv/$(basename "$b")"
python3 -I "$api" create --nfo-savers-reviewed
sleep 45
check "0.1.0.0 state verifies (pre-install baseline)" python3 -I "$api" verify
# Production procedure step 4 re-takes the baseline once the franchise exists; the checks must accept that baseline too.
python3 -I "$api" baseline "/media/tv/$(basename "$a")" "/media/tv/$(basename "$b")"
check "0.1.0.0 state verifies (post-install baseline, as in production)" python3 -I "$api" verify
python3 -I "$api" export
before_files="$(files)"; echo "$before_files"
grep -ho '"schemaVersion": *[0-9]*' "$FR"/*.json || true

echo "--- guards"
expect_refusal "install refused while a version is installed" "$server" install "$new"
expect_refusal "upgrade refused for the old artifact" "$server" upgrade "$old"
mkdir "$R/bad"; cp "$new"/* "$R/bad/"; echo x >> "$R/bad/Jellyfin.Plugin.FranchiseOrganizer.dll"
expect_refusal "upgrade refused for a modified build" "$server" upgrade "$R/bad"
"$server" backup   # a fresh backup immediately before the upgrade
snapshot_hash_of_backup="$(ls -d "$R"/backups/2*/ | sort | tail -1)"

echo "--- upgrade 1: 0.1.0.0 -> 0.3.0.0 (no edits)"
"$server" upgrade "$new"
settle
verify_all 0.3.0.0
check "franchise files byte-identical after the upgrade (not rewritten by reading)" test "$(files)" = "$before_files"
check "browser: unified browser, hiding off, Home Screen Sections, editor opens" browser read
restart
verify_all 0.3.0.0
check "franchise files byte-identical after a restart" test "$(files)" = "$before_files"
check "no media or NFO change after the upgrade" python3 -I "$media" compare "$manifest"

echo "--- rollback 1: simple, no edits made in 0.3.0.0"
"$server" rollback-upgrade "$(latest_snap)"
settle
verify_all 0.1.0.0
check "franchise files identical to the pre-upgrade files" test "$(files)" = "$before_files"
check "no media or NFO change after rollback 1" python3 -I "$media" compare "$manifest"

echo "--- upgrade 2, then edits in the newer version"
"$server" upgrade "$new"
settle
check "browser: edit views and entries" browser edit
sleep 5
python3 -I "$api" export
grep -ho '"schemaVersion": *[0-9]*' "$FR"/*.json || true
check "the edited files differ from the original ones" test "$(files)" != "$before_files"
check "edited franchise: membership now includes the added movie" python3 -I "$api" verify --edited
restart
check "edits persist across a restart" python3 -I "$api" verify-upgrade 0.3.0.0
check "verify after edits and restart (edited franchise: both series still members)" python3 -I "$api" verify --edited

echo "--- rollback 2: after editing in 0.3.0.0"
"$server" rollback-upgrade "$(latest_snap)"
settle
verify_all 0.1.0.0
check "franchise files identical to the pre-upgrade files" test "$(files)" = "$before_files"
check "no media or NFO change after rollback 2" python3 -I "$media" compare "$manifest"
ls "$R"/backups/rolled-back-*/data/franchises/ | head

echo "--- last resort: restore the full backup taken before the upgrade"
"$server" upgrade "$new"; settle
"$server" restore "${snapshot_hash_of_backup%/}"
settle
verify_all 0.1.0.0
check "no media or NFO change after restore" python3 -I "$media" compare "$manifest"

compose down >/dev/null 2>&1
echo "=== upgrade rehearsal exit $fail"; exit $fail

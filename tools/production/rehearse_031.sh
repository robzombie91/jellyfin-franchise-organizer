#!/usr/bin/env bash
# Rehearses the supervised upgrade 0.3.0.0 -> 0.3.1.0 (the exact production 0.3.0.0 artifact) and its rollbacks on a disposable, production-like instance
# (NFO saver on, no Collections library at first, File Transformation 3.0.3.0 and Home Screen Sections 3.0.4.0 installed).
# Usage: rehearse_031.sh <work dir> <0.3.0.0 artifact dir> <0.3.1.0 artifact dir> <series dir A> <series dir B>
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
browser() { node "$here/rehearse_031.mjs" "$JFU_URL" "$R/out" "$1"; }
latest_snap() { ls -d "$R"/backups/pre-upgrade-*/ | sort | tail -1 | sed 's#/$##'; }
verify_all() {  # $1 = expected plugin version, $2 = optional verify flag
  check "verify (collection, membership, media, metadata, playback, watch state, counts) with $1" python3 -I "$api" verify ${2:-}
  check "verify-upgrade for $1" python3 -I "$api" verify-upgrade "$1"
}

python3 -B "$helper" setup
manifest="$R/out/media-before.json"
python3 -I "$media" record "$manifest" "$R/media"
A="/media/tv/$(basename "$a")"; B="/media/tv/$(basename "$b")"
SETTINGS="$R/config/plugins/configurations/FranchiseOrganizer/settings.json"

echo "--- starting state: the exact production 0.3.0.0 installed, the franchise created, baseline re-taken after install (procedure step 4)"
"$server" preflight
"$server" backup
"$server" install "$old"
python3 -I "$api" check
python3 -I "$api" baseline "$A" "$B"
python3 -I "$api" create --nfo-savers-reviewed
sleep 45
check "0.3.0.0 state verifies against the pre-install baseline" python3 -I "$api" verify
python3 -I "$api" baseline "$A" "$B"
check "0.3.0.0 state verifies against the post-install baseline (baseline already holds the franchise collection)" python3 -I "$api" verify
python3 -I "$api" export
before_files="$(files)"; echo "$before_files"
grep -ho '"schemaVersion": *[0-9]*' "$FR"/*.json || true

echo "--- guards"
expect_refusal "install refused while a version is installed" "$server" install "$new"
expect_refusal "upgrade refused for the same version" "$server" upgrade "$old"
expect_refusal "upgrade refused for an unknown artifact" "$server" upgrade "$R/bad-missing"
mkdir "$R/bad"; cp "$new"/* "$R/bad/"; echo x >> "$R/bad/Jellyfin.Plugin.FranchiseOrganizer.dll"
expect_refusal "upgrade refused for a modified build" "$server" upgrade "$R/bad"
old_v1="${OLD_V1:-}"; [ -z "$old_v1" ] || expect_refusal "upgrade refused for the 0.1.0.0 build (unsupported path)" "$server" upgrade "$old_v1"
"$server" backup   # a fresh backup immediately before the upgrade
full_backup="$(ls -d "$R"/backups/2*/ | sort | tail -1)"

echo "--- upgrade 0.3.0.0 -> 0.3.1.0 (no edits)"
"$server" upgrade "$new"
settle
verify_all 0.3.1.0
check "franchise files byte-identical after the upgrade" test "$(files)" = "$before_files"
check "no settings file is created by reading" test ! -e "$SETTINGS"
check "browser: cards, direct navigation, collection URL, dashboard, Home Screen Sections" browser read
restart
verify_all 0.3.1.0
check "franchise files byte-identical after a restart" test "$(files)" = "$before_files"
check "no media or NFO change after the upgrade" python3 -I "$media" compare "$manifest"

echo "--- edits in 0.3.1.0 through the dashboard"
check "browser: hiding on/off, description, create view, card off/on" browser edit
sleep 5
check "settings.json holds the description and no hiding is left on" python3 -I -c "import json,sys; d=json.load(open(sys.argv[1])); sys.exit(0 if d.get('hideOriginals')==[] and 'Rehearsal description' in json.dumps(d.get('descriptions')) else 1)" "$SETTINGS"
edited_files="$(files)"; echo "$edited_files"
check "the franchise file changed only by the new view" test "$edited_files" != "$before_files"
grep -ho '"schemaVersion": *[0-9]*' "$FR"/*.json || true
check "edited franchise verifies (both series still members, no duplicate items)" python3 -I "$api" verify --edited
restart
check "edits and settings persist across a restart" python3 -I "$api" verify-upgrade 0.3.1.0
check "franchise files unchanged by the restart" test "$(files)" = "$edited_files"
settings_before_rollback="$(sha256sum "$SETTINGS" | cut -d' ' -f1)"

echo "--- rollback to 0.3.0.0 after the edits (compatible: data and settings are kept)"
"$server" rollback-upgrade "$(latest_snap)"
settle
verify_all 0.3.0.0 --edited
check "franchise files and edits kept (same schema)" test "$(files)" = "$edited_files"
check "presentation settings kept" test "$(sha256sum "$SETTINGS" | cut -d' ' -f1)" = "$settings_before_rollback"
check "0.3.0.0 still reports the kept hiding setting (off)" python3 -I "$api" verify-upgrade 0.3.0.0
check "no media or NFO change after the rollback" python3 -I "$media" compare "$manifest"

echo "--- upgrade again, then the last resort: restore the full backup taken before the first upgrade"
"$server" upgrade "$new"; settle
verify_all 0.3.1.0 --edited
"$server" restore "${full_backup%/}"
settle
verify_all 0.3.0.0
check "franchise files identical to the pre-upgrade files after the restore" test "$(files)" = "$before_files"
check "no media or NFO change after restore" python3 -I "$media" compare "$manifest"

compose down >/dev/null 2>&1
echo "=== 0.3.0.0 -> 0.3.1.0 rehearsal exit $fail"; exit $fail

#!/usr/bin/env bash
# Rehearses the supervised upgrade 0.3.1.0 -> 0.3.1.1 (the exact released 0.3.1.0 artifact, which is what production runs) and its rollbacks on a disposable, production-like instance
# (NFO saver on, no Collections library at first, File Transformation 3.0.3.0 and Home Screen Sections 3.0.4.0 installed).
# Usage: rehearse_0311.sh <work dir> <0.3.1.0 artifact dir> <0.3.1.1 artifact dir> <series dir A> <series dir B> [0.3.0.0 artifact dir]
# The series folders are read only: their NFO text is copied beside synthetic video. Never touches production.
set -euo pipefail
[ $# -eq 5 ] || [ $# -eq 6 ] || { sed -n '2,6p' "$0" >&2; exit 2; }
here="$(dirname "$(realpath "$0")")"; repo="$(realpath "$here/../..")"
R="$(realpath -m "$1")"; old="$(realpath -e "$2")"; new="$(realpath -e "$3")"; a="$4"; b="$5"; older="${6:-}"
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
browser() { node "$here/rehearse_0311.mjs" "$JFU_URL" "$R/out" "$1"; }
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
kept() { python3 -I "$api" state | python3 -I -c "import json,sys; d=json.load(sys.stdin); d.pop('plugin'); print(json.dumps(d, sort_keys=True))"; }
plugin_is() { python3 -I "$api" state | python3 -I -c "import json,sys; sys.exit(0 if json.load(sys.stdin)['plugin'] == [['Franchise Organizer', sys.argv[1], 'Active']] else 1)" "$1"; }
DESC='Pre-upgrade description (kept)'

echo "--- starting state: the exact released 0.3.1.0 installed, the franchise created (defaults), then its settings changed away from the defaults"
"$server" preflight
"$server" backup
"$server" install "$old"
python3 -I "$api" check
python3 -I "$api" baseline "$A" "$B"
python3 -I "$api" create --nfo-savers-reviewed
sleep 45
verify_all 0.3.1.0
python3 -I "$api" baseline "$A" "$B"
check "0.3.1.0 state verifies against the post-install baseline" python3 -I "$api" verify
python3 -I "$api" export
python3 -I "$api" presentation-set "{\"ShowInLibrary\": true, \"HideOriginals\": true, \"Description\": \"$DESC\"}"
sleep 10
before_files="$(files)"; echo "$before_files"
before_kept="$(kept)"; echo "$before_kept"
before_settings="$(sha256sum "$SETTINGS" | cut -d' ' -f1)"
check "0.3.1.0 holds the non-default settings (hiding on, description)" python3 -I -c "import json,sys; d=json.load(open(sys.argv[1])); sys.exit(0 if d.get('hideOriginals') and sys.argv[2] in json.dumps(d.get('descriptions')) else 1)" "$SETTINGS" "$DESC"
check "browser on 0.3.1.0: card, hidden originals, description" browser old
check "0.3.1.0 plugin Active" plugin_is 0.3.1.0

same_as_before() {  # $1 = label
  check "$1: franchise files byte-identical" test "$(files)" = "$before_files"
  check "$1: settings.json byte-identical" test "$(sha256sum "$SETTINGS" | cut -d' ' -f1)" = "$before_settings"
  check "$1: same franchise, collection ID, sources, description, visibility settings" test "$(kept)" = "$before_kept"
  check "$1: no media or NFO change" python3 -I "$media" compare "$manifest"
}

echo "--- guards"
expect_refusal "install refused while a version is installed" "$server" install "$new"
expect_refusal "upgrade refused for the same version" "$server" upgrade "$old"
expect_refusal "upgrade refused for an unknown artifact" "$server" upgrade "$R/bad-missing"
mkdir "$R/bad"; cp "$new"/* "$R/bad/"; echo x >> "$R/bad/Jellyfin.Plugin.FranchiseOrganizer.dll"
expect_refusal "upgrade refused for a modified build" "$server" upgrade "$R/bad"
[ -z "$older" ] || expect_refusal "upgrade refused for the older 0.3.0.0 build" "$server" upgrade "$older"
"$server" backup   # a fresh backup immediately before the upgrade
full_backup="$(ls -d "$R"/backups/2*/ | sort | tail -1)"

echo "--- upgrade 0.3.1.0 -> 0.3.1.1"
"$server" upgrade "$new"
settle
check "0.3.1.1 plugin Active, exactly one" plugin_is 0.3.1.1
check "verify (collection, membership, media, metadata, playback, watch state, counts)" python3 -I "$api" verify
same_as_before "after the upgrade"
check "browser on 0.3.1.1: card, hidden originals, description, router navigation, Watchlist paths" browser new
restart
check "0.3.1.1 plugin Active after a restart" plugin_is 0.3.1.1
same_as_before "after a restart"

echo "--- rollback to 0.3.1.0 (compatible: data and settings are kept)"
"$server" rollback-upgrade "$(latest_snap)"
settle
check "0.3.1.0 plugin Active after the rollback, exactly one" plugin_is 0.3.1.0
check "verify after the rollback" python3 -I "$api" verify
same_as_before "after the rollback"
check "browser on 0.3.1.0 after the rollback: card, hidden originals, description" browser old

echo "--- upgrade again, then the last resort: restore the full backup taken before the upgrade"
"$server" upgrade "$new"; settle
check "0.3.1.1 plugin Active again" plugin_is 0.3.1.1
same_as_before "after the second upgrade"
"$server" restore "${full_backup%/}"
settle
check "0.3.1.0 plugin Active after the full restore" plugin_is 0.3.1.0
same_as_before "after the full restore"

compose down >/dev/null 2>&1
echo "=== 0.3.1.0 -> 0.3.1.1 rehearsal exit $fail"; exit $fail

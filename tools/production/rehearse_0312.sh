#!/usr/bin/env bash
# Rehearses the supervised upgrade 0.3.1.1 -> 0.3.2.0 (the exact released 0.3.1.1 artifact, which is what production runs) and its rollback, on a
# disposable, production-like instance (NFO saver on, no Collections library at first, File Transformation 3.0.3.0 and Home Screen Sections 3.0.4.0).
# Two franchises with different settings exist before the upgrade (the first with hiding on and a description; the second at the defaults).
# Usage: rehearse_0312.sh <work dir> <0.3.1.1 artifact dir> <0.3.2.0 artifact dir> <series dir A> <series dir B> [0.3.1.0 artifact dir]
# The series folders are read only: their NFO text is copied beside synthetic video. Never touches production.
set -euo pipefail
[ $# -eq 5 ] || [ $# -eq 6 ] || { sed -n '2,7p' "$0" >&2; exit 2; }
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
server="$here/jfu-server.sh"; api="$here/jfu-api.py"; media="$here/jfu-media.py"; helper="$here/rehearse_helper.py"; h12="$here/rehearse_0312.py"
fail=0
ok() { echo "PASS upgrade-rehearsal $*"; }
no() { echo "FAIL upgrade-rehearsal $*"; fail=1; }
check() { local what="$1"; shift; if "$@"; then ok "$what"; else no "$what"; fi; }
expect_refusal() { local what="$1"; shift; if "$@" >/dev/null 2>&1; then no "$what"; else ok "$what"; fi; }
FR="$R/config/plugins/configurations/FranchiseOrganizer/franchises"
SETTINGS="$R/config/plugins/configurations/FranchiseOrganizer/settings.json"
files() { (cd "$FR" && sha256sum -- *.json | sort); }
sethash() { sha256sum "$SETTINGS" | cut -d' ' -f1; }
settle() { sleep 20; python3 -B "$helper" wait; }
restart() { docker restart jfu-rehearsal >/dev/null; python3 -B "$helper" wait; }
browser() { node "$here/rehearse_0312.mjs" "$JFU_URL" "$R/out" "$1"; }
latest_snap() { ls -d "$R"/backups/pre-upgrade-*/ | sort | tail -1 | sed 's#/$##'; }
plugin_is() { python3 -I "$api" state | python3 -I -c "import json,sys; sys.exit(0 if json.load(sys.stdin)['plugin'] == [['Franchise Organizer', sys.argv[1], 'Active']] else 1)" "$1"; }
h() { python3 -B "$h12" "$@" || fail=1; }   # a failing helper check is reported and fails the run; it does not stop it

python3 -B "$helper" setup
manifest="$R/out/media-before.json"
python3 -I "$media" record "$manifest" "$R/media"

echo "--- starting state: the exact released 0.3.1.1 installed; two franchises; the first with non-default settings"
"$server" preflight
"$server" backup
"$server" install "$old"
python3 -I "$api" check
python3 -I "$api" baseline "/media/tv/$(basename "$a")" "/media/tv/$(basename "$b")"
python3 -I "$api" create --nfo-savers-reviewed
sleep 45
check "0.3.1.1 verify-upgrade" python3 -I "$api" verify-upgrade 0.3.1.1
h add-franchise; sleep 30
h legacy-settings; sleep 10
check "0.3.1.1 plugin Active" plugin_is 0.3.1.1
check "browser on 0.3.1.1 (legacy settings)" browser legacy
python3 -I "$api" export
python3 -I "$api" config-baseline
before_files="$(files)"; before_settings="$(sethash)"; echo "$before_files"
check "settings.json holds the legacy settings and no display libraries" python3 -I -c "import json,sys; d=json.load(open(sys.argv[1])); sys.exit(0 if d.get('hideOriginals') and not d.get('displayLibraries') else 1)" "$SETTINGS"

echo "--- guards"
expect_refusal "install refused while a version is installed" "$server" install "$new"
expect_refusal "upgrade refused for the same version" "$server" upgrade "$old"
mkdir "$R/bad"; cp "$new"/* "$R/bad/"; echo x >> "$R/bad/Jellyfin.Plugin.FranchiseOrganizer.dll"
expect_refusal "upgrade refused for a modified build" "$server" upgrade "$R/bad"
[ -z "$older" ] || expect_refusal "upgrade refused for the older 0.3.1.0 build" "$server" upgrade "$older"
"$server" backup
full_backup="$(ls -d "$R"/backups/2*/ | sort | tail -1)"

echo "--- upgrade 0.3.1.1 -> 0.3.2.0"
"$server" upgrade "$new"
settle
check "the upgrade used the FULL backup, not a snapshot" test -f "$full_backup/data.tar.gz"
check "0.3.2.0 plugin Active, exactly one" plugin_is 0.3.2.0
check "config-verify: every franchise, setting, collection, media item and watch state as before; automatic placement" python3 -I "$api" config-verify 0.3.2.0
check "franchise files byte-identical" test "$(files)" = "$before_files"
check "settings.json byte-identical (the upgrade migrates nothing)" test "$(sethash)" = "$before_settings"
check "no media or NFO change" python3 -I "$media" compare "$manifest"
check "browser on 0.3.2.0: legacy settings behave as before" browser legacy
restart
check "0.3.2.0 Active after a restart" plugin_is 0.3.2.0
check "config-verify after a restart" python3 -I "$api" config-verify 0.3.2.0
check "settings.json still byte-identical after a restart" test "$(sethash)" = "$before_settings"

echo "--- explicit display library (cross-library hiding), restart persistence"
h explicit; sleep 5
explicit_settings="$(sethash)"
check "config-verify (display libraries allowed to differ)" python3 -I "$api" config-verify 0.3.2.0 --display-set
check "franchise files still byte-identical (only settings.json changed)" test "$(files)" = "$before_files"
check "settings.json holds the explicit choice" python3 -I -c "import json,sys; d=json.load(open(sys.argv[1])); sys.exit(0 if d.get('displayLibraries') else 1)" "$SETTINGS"
h expect-explicit
check "browser: card in Movies, none in Anime, originals still hidden" browser explicit
restart
check "explicit choice survives a restart (settings.json unchanged)" test "$(sethash)" = "$explicit_settings"
h expect-explicit
check "browser after the restart" browser explicit
h restricted
h native
check "no media or NFO change" python3 -I "$media" compare "$manifest"

echo "--- fail open: unreadable settings.json (a copy is restored afterwards)"
cp "$SETTINGS" "$R/out/settings.good"
h failopen-corrupt; restart
h failopen-check
check "browser: nothing hidden, cards where the members are" browser failopen
cp "$R/out/settings.good" "$SETTINGS"; restart
check "settings.json restored; explicit choice back" test "$(sethash)" = "$explicit_settings"
h expect-explicit

echo "--- rollback to 0.3.1.1 (compatible: data and settings are kept)"
"$server" rollback-upgrade "$(latest_snap)"
settle
check "0.3.1.1 plugin Active after the rollback, exactly one" plugin_is 0.3.1.1
check "config-verify after the rollback (documents and legacy settings as before; display libraries not part of 0.3.1.1)" python3 -I "$api" config-verify 0.3.1.1 --display-set
check "franchise files byte-identical after the rollback" test "$(files)" = "$before_files"
check "settings.json untouched by the rollback" test "$(sethash)" = "$explicit_settings"
check "browser on 0.3.1.1 after the rollback: automatic placement, legacy hiding" browser legacy
check "no media or NFO change" python3 -I "$media" compare "$manifest"

echo "--- upgrade again: the explicit choice returns; then the last resort, the full backup taken before the upgrade"
"$server" upgrade "$new"; settle
check "0.3.2.0 Active again" plugin_is 0.3.2.0
check "settings.json byte-identical to the explicit state" test "$(sethash)" = "$explicit_settings"
h expect-explicit
"$server" restore "${full_backup%/}"
settle
check "0.3.1.1 Active after the full restore" plugin_is 0.3.1.1
check "config-verify after the full restore: exactly the original configuration" python3 -I "$api" config-verify 0.3.1.1
check "settings.json as before the upgrade" test "$(sethash)" = "$before_settings"

compose down >/dev/null 2>&1
echo "=== 0.3.1.1 -> 0.3.2.0 rehearsal exit $fail"; exit $fail

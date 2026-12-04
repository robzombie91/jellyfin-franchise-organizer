#!/usr/bin/env bash
# rehearsal of 0.3.2.2 -> 0.4.0.0 (the exact released 0.3.2.2 artifact, which is what production runs): upgrade, compatible rollback, second upgrade, the new
# version-checked Presentation API with sort name and artwork, forward-compatible settings, and the documented loss when 0.3.2.2 next writes settings.json.
# Disposable instance, synthetic media, two franchises (legacy settings; an explicit display library). No browser (the workspace has its own phase91.mjs run).
# Usage: rehearse_0400.sh <work dir> <0.3.2.2 artifact dir> <0.4.0.0 artifact dir> <series dir A> <series dir B>
# The series folders are read only: their NFO text is copied beside synthetic video. Never touches production.
set -euo pipefail
[ $# -eq 5 ] || { sed -n '2,6p' "$0" >&2; exit 2; }
here="$(dirname "$(realpath "$0")")"; repo="$(realpath "$here/../..")"
R="$(realpath -m "$1")"; old="$(realpath -e "$2")"; new="$(realpath -e "$3")"; a="$4"; b="$5"; 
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
python3 -I "$repo/research/phase0/fixtures_movies.py" "$R/media" >/dev/null   # 285 synthetic films (paged Movies library) and two small series
compose up -d >/dev/null 2>&1

export JFU_REHEARSAL=1 JFU_PROD_LIKE=1 JFU_DATA="$R/config" JFU_CONFIG="$R/config/config" JFU_BACKUPS="$R/backups" \
  JFU_OWNER="$(id -un):$(id -gn)" JFU_URL=http://172.31.250.10:8096 JFU_OUT="$R/out" JFU_KEY_FILE="$R/out/api-key" \
  JFU_STOP="docker stop jfu-rehearsal >/dev/null" JFU_START="docker start jfu-rehearsal >/dev/null" \
  JFU_RUNNING="docker ps -q --filter name=^jfu-rehearsal\$ | grep -q ."
server="$here/jfu-server.sh"; api="$here/jfu-api.py"; media="$here/jfu-media.py"; helper="$here/rehearse_helper.py"; h12="$here/rehearse_0400.py"
fail=0
ok() { echo "PASS upgrade-rehearsal $*"; }
no() { echo "FAIL upgrade-rehearsal $*"; fail=1; }
check() { local what="$1"; shift; if "$@"; then ok "$what"; else no "$what"; fi; }
expect_refusal() { local what="$1"; shift; if "$@" >/dev/null 2>&1; then no "$what"; else ok "$what"; fi; }
FR="$R/config/plugins/configurations/FranchiseOrganizer/franchises"
SETTINGS="$R/config/plugins/configurations/FranchiseOrganizer/settings.json"
files() { (cd "$FR" && sha256sum -- *.json | sort); }
files_now() { files; }
export -f files files_now; export FR
sethash() { sha256sum "$SETTINGS" | cut -d' ' -f1; }
settle() { sleep 20; python3 -B "$helper" wait; }
restart() { docker restart jfu-rehearsal >/dev/null; python3 -B "$helper" wait; }
latest_snap() { ls -d "$R"/backups/pre-upgrade-*/ | sort | tail -1 | sed 's#/$##'; }
plugin_is() { python3 -I "$api" state | python3 -I -c "import json,sys; sys.exit(0 if json.load(sys.stdin)['plugin'] == [['Franchise Organizer', sys.argv[1], 'Active']] else 1)" "$1"; }
h() { python3 -B "$h12" "$@" || fail=1; }   # a failing helper check is reported and fails the run; it does not stop it

python3 -B "$helper" setup
manifest="$R/out/media-before.json"
python3 -I "$media" record "$manifest" "$R/media"

echo "--- starting state: the exact released 0.3.2.2 installed; two franchises; the second placed explicitly in Movies"
"$server" preflight
"$server" backup
"$server" install "$old"
python3 -I "$api" check
python3 -I "$api" baseline "/media/tv/$(basename "$a")" "/media/tv/$(basename "$b")"
python3 -I "$api" create --nfo-savers-reviewed
sleep 45
check "0.3.2.2 verify-upgrade" python3 -I "$api" verify-upgrade 0.3.2.2
h add-franchise; sleep 30
check "0.3.2.2 plugin Active" plugin_is 0.3.2.2
python3 -I "$api" export
python3 -I "$api" config-baseline
python3 -I "$api" config-baseline --focused
before_files="$(files)"; before_settings="$(sethash)"
check "settings.json holds an explicit display library" python3 -I -c "import json,sys; d=json.load(open(sys.argv[1])); sys.exit(0 if d.get('displayLibraries') else 1)" "$SETTINGS"

echo "--- guards"
expect_refusal "upgrade refused for the same version" "$server" upgrade "$old"
mkdir "$R/bad"; cp "$new"/* "$R/bad/"; echo x >> "$R/bad/Jellyfin.Plugin.FranchiseOrganizer.dll"
expect_refusal "upgrade refused for a modified build" "$server" upgrade "$R/bad"
"$server" backup
full_backup="$(ls -d "$R"/backups/2*/ | sort | tail -1)"
check "the selected backup is the full backup, not a snapshot" test -f "$full_backup/data.tar.gz"

same_as_before() {  # $1 = label
  check "$1: franchise files byte-identical" test "$(files)" = "$before_files"
  check "$1: settings.json byte-identical" test "$(sethash)" = "$before_settings"
  check "$1: no media or NFO change" python3 -I "$media" compare "$manifest"
}

echo "--- upgrade 0.3.2.2 -> 0.4.0.0"
"$server" upgrade "$new"
settle
check "0.4.0.0 plugin Active, exactly one" plugin_is 0.4.0.0
same_as_before "after the upgrade"
check "full config-verify" python3 -I "$api" config-verify 0.4.0.0
check "FOCUSED config-verify (served scripts are the 0.4.0.0 ones, workspace.js included)" python3 -I "$api" config-verify 0.4.0.0 --focused
h second-kept
h native
restart
check "0.4.0.0 Active after a restart" plugin_is 0.4.0.0
same_as_before "after a restart"
check "FOCUSED config-verify after a restart" python3 -I "$api" config-verify 0.4.0.0 --focused

echo "--- rollback to 0.3.2.2 (compatible: data and settings are kept)"
"$server" rollback-upgrade "$(latest_snap)"
settle
check "0.3.2.2 plugin Active after the rollback, exactly one" plugin_is 0.3.2.2
same_as_before "after the rollback"
check "full config-verify after the rollback" python3 -I "$api" config-verify 0.3.2.2
check "FOCUSED config-verify after the rollback" python3 -I "$api" config-verify 0.3.2.2 --focused
h second-kept

echo "--- upgrade again, then use the new features (these write settings.json, so they come last)"
"$server" upgrade "$new"; settle
check "0.4.0.0 Active again" plugin_is 0.4.0.0
same_as_before "after the second upgrade"
check "FOCUSED config-verify after the second upgrade" python3 -I "$api" config-verify 0.4.0.0 --focused
h workspace
check "franchise files still byte-identical (the workspace edits touch settings.json only)" test "$(files)" = "$before_files"
check "no media or NFO change" python3 -I "$media" compare "$manifest"

echo "--- rollback again, now with sort name and artwork in settings.json"
"$server" rollback-upgrade "$(latest_snap)"
settle
check "0.3.2.2 Active after the second rollback" plugin_is 0.3.2.2
check "franchise files byte-identical after the second rollback" test "$(files)" = "$before_files"
h fields-kept
h old-write

echo "--- final upgrade: 0.4.0.0 reads what 0.3.2.2 left"
"$server" upgrade "$new"; settle
check "0.4.0.0 Active, exactly one" plugin_is 0.4.0.0
check "franchise files byte-identical" test "$(files)" = "$before_files"
check "no media or NFO change" python3 -I "$media" compare "$manifest"
check "FOCUSED config-verify (reconciliation InSync for every franchise)" python3 -I "$api" config-verify 0.4.0.0 --focused
compose down >/dev/null 2>&1
echo "=== 0.3.2.2 -> 0.4.0.0 rehearsal exit $fail"; exit $fail

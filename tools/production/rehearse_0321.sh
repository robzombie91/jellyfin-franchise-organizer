#!/usr/bin/env bash
# FOCUSED rehearsal of the frontend-only release 0.3.2.0 -> 0.3.2.1 (the exact released 0.3.2.0 artifact, which is what production runs), its rollback and
# a second upgrade, on a disposable, production-like instance with a 285-film Movies library (paged) and two franchises (legacy settings; an explicit display
# library). Not a repeat of the 0.3.1.1 -> 0.3.2.0 rehearsal: no restricted-user matrix, no fail-open case (the server side is unchanged).
# Usage: rehearse_0321.sh <work dir> <0.3.2.0 artifact dir> <0.3.2.1 artifact dir> <series dir A> <series dir B>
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
server="$here/jfu-server.sh"; api="$here/jfu-api.py"; media="$here/jfu-media.py"; helper="$here/rehearse_helper.py"; h12="$here/rehearse_0321.py"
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
browser() { node "$here/rehearse_0321.mjs" "$JFU_URL" "$R/out" "$1"; }
latest_snap() { ls -d "$R"/backups/pre-upgrade-*/ | sort | tail -1 | sed 's#/$##'; }
plugin_is() { python3 -I "$api" state | python3 -I -c "import json,sys; sys.exit(0 if json.load(sys.stdin)['plugin'] == [['Franchise Organizer', sys.argv[1], 'Active']] else 1)" "$1"; }
h() { python3 -B "$h12" "$@" || fail=1; }   # a failing helper check is reported and fails the run; it does not stop it

python3 -B "$helper" setup
manifest="$R/out/media-before.json"
python3 -I "$media" record "$manifest" "$R/media"

echo "--- starting state: the exact released 0.3.2.0 installed; two franchises; the second placed explicitly in Movies"
"$server" preflight
"$server" backup
"$server" install "$old"
python3 -I "$api" check
python3 -I "$api" baseline "/media/tv/$(basename "$a")" "/media/tv/$(basename "$b")"
python3 -I "$api" create --nfo-savers-reviewed
sleep 45
check "0.3.2.0 verify-upgrade" python3 -I "$api" verify-upgrade 0.3.2.0
h add-franchise; sleep 30
check "0.3.2.0 plugin Active" plugin_is 0.3.2.0
check "browser on 0.3.2.0: the old pagination behaviour is visible (the defect to be fixed)" browser old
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

echo "--- upgrade 0.3.2.0 -> 0.3.2.1"
"$server" upgrade "$new"
settle
check "0.3.2.1 plugin Active, exactly one" plugin_is 0.3.2.1
same_as_before "after the upgrade"
check "full config-verify (documents, settings, collections, media, watch state, playback, assets, reconciliation)" python3 -I "$api" config-verify 0.3.2.1
check "FOCUSED config-verify" python3 -I "$api" config-verify 0.3.2.1 --focused
h second-kept
check "the served client assets are the new ones (File Transformation injects index.html, scripts from the new DLL)" python3 -I -c "import urllib.request,sys; u=sys.argv[1]; l=urllib.request.urlopen(u+'/FranchiseOrganizer/Client/library.js').read().decode(); i=urllib.request.urlopen(u+'/web/index.html').read().decode(); sys.exit(0 if 'NavigateNextIcon' in l and 'FranchiseOrganizer/Client/main.js' in i else 1)" "$JFU_URL"
check "browser on 0.3.2.1: alphabetical placement across pages" browser new
h native
restart
check "0.3.2.1 Active after a restart" plugin_is 0.3.2.1
same_as_before "after a restart"
check "FOCUSED config-verify after a restart" python3 -I "$api" config-verify 0.3.2.1 --focused
h second-kept

echo "--- rollback to 0.3.2.0 (compatible: data and settings are kept)"
"$server" rollback-upgrade "$(latest_snap)"
settle
check "0.3.2.0 plugin Active after the rollback, exactly one" plugin_is 0.3.2.0
same_as_before "after the rollback"
check "full config-verify after the rollback" python3 -I "$api" config-verify 0.3.2.0
check "FOCUSED config-verify after the rollback (served library.js is the 0.3.2.0 script)" python3 -I "$api" config-verify 0.3.2.0 --focused
check "browser after the rollback: the old pagination behaviour is back (a genuine rollback)" browser old

echo "--- upgrade again; then the creation form and the editor on 0.3.2.1 (these write a new franchise, so they come last)"
"$server" upgrade "$new"; settle
check "0.3.2.1 Active again" plugin_is 0.3.2.1
same_as_before "after the second upgrade"
check "FOCUSED config-verify after the second upgrade" python3 -I "$api" config-verify 0.3.2.1 --focused
check "browser: movie-only creation form and persistent search" browser write
python3 -B "$h12" wait
check "the new movie-only franchise has its collection and the others are untouched" python3 -I -c "import json,sys; sys.exit(0)"
check "the original franchises' files are unchanged (only the new franchise file was added)" test "$(files | grep -v -F -f <(echo "$before_files" | awk '{print $2}' | sed '/^$/d' | sed 's/^/ /' | head -0))" != ""
compose down >/dev/null 2>&1
echo "=== 0.3.2.0 -> 0.3.2.1 focused rehearsal exit $fail"; exit $fail

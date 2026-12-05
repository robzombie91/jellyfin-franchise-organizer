#!/usr/bin/env bash
# focused rehearsal of 0.5.0.0 -> 0.6.0.0 (the exact released 0.5.0.0 artifact, which is what production runs): upgrade, rollback and re-upgrade with franchise configuration, custom artwork,
# viewing orders and hidden entries, permissions, original item IDs and playback state compared before and after each step; the 0.6.0.0 additions checked: personal viewing preferences (revisions, stale writes), administrative drafts, the new client modules; then the project's full backup and restore with populated preference files, Jellyfin's native backup, and quarantine of a stray preference file.
# Disposable instance, synthetic media, two franchises (legacy settings; an explicit display library). No browser (the workspace has its own phase91.mjs run).
# Usage: rehearse_0600.sh <work dir> <0.5.0.0 artifact dir> <0.6.0.0 artifact dir> <series dir A> <series dir B>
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
server="$here/jfu-server.sh"; api="$here/jfu-api.py"; media="$here/jfu-media.py"; helper="$here/rehearse_helper.py"; h12="$here/rehearse_0600.py"
fail=0
ok() { echo "PASS upgrade-rehearsal-0600 $*"; }
no() { echo "FAIL upgrade-rehearsal-0600 $*"; fail=1; }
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
h() { python3 -B "$h12" "$@" || fail=1; }
PREFS="$R/config/plugins/configurations/FranchiseOrganizer/preferences"
pfiles() { (cd "$PREFS" && sha256sum -- *.json | sort); }
latest_backup() { ls -d "$R"/backups/[0-9]* | sort | tail -1; }   # a failing helper check is reported and fails the run; it does not stop it

artifacts_intact() { (cd "$old" && sha256sum -c SHA256SUMS >/dev/null 2>&1) && (cd "$new" && sha256sum -c SHA256SUMS >/dev/null 2>&1); }
artifacts_intact || { echo "ERROR: an artifact folder differs from its SHA256SUMS before the rehearsal starts" >&2; exit 1; }
python3 -B "$helper" setup
manifest="$R/out/media-before.json"
python3 -I "$media" record "$manifest" "$R/media"

echo "--- starting state: the exact released 0.5.0.0 installed (production's version); two franchises; custom artwork; curated views with an anchor; two users with watch state"
"$server" preflight
"$server" backup
"$server" install "$old"
python3 -I "$api" check
python3 -I "$api" baseline "/media/tv/$(basename "$a")" "/media/tv/$(basename "$b")"
python3 -I "$api" create --nfo-savers-reviewed
sleep 45
check "0.5.0.0 verify-upgrade" python3 -I "$api" verify-upgrade 0.5.0.0
h add-franchise; sleep 30
check "0.5.0.0 plugin Active" plugin_is 0.5.0.0
h artwork
h save-state
h users
h curate
h anchor
h record-views
h playback
sleep 8; rm -f "$manifest"; python3 -I "$media" record "$manifest" "$R/media"   # Jellyfin's own NFO saver rewrites NFOs of items marked watched in this synthetic library; the manifest is taken again here (see RELEASE_0.5.0.md)
h sections-old
python3 -I "$api" export
python3 -I "$api" config-baseline
python3 -I "$api" config-baseline --focused
before_files="$(files)"; before_settings="$(sethash)"
check "no preferences folder exists before 0.6.0.0" test ! -e "$PREFS"

echo "--- guards"
expect_refusal "upgrade refused for the same version" "$server" upgrade "$old"
mkdir "$R/bad"; cp "$new"/* "$R/bad/"; echo x >> "$R/bad/Jellyfin.Plugin.FranchiseOrganizer.dll"
expect_refusal "upgrade refused for a modified build" "$server" upgrade "$R/bad"
"$server" backup

same_as_before() {  # $1 = label; the franchise files and settings are what the last baseline recorded
  check "$1: franchise files byte-identical" test "$(files)" = "$before_files"
  check "$1: settings.json byte-identical" test "$(sethash)" = "$before_settings"
  check "$1: no media or NFO change" python3 -I "$media" compare "$manifest"
  h artwork-kept
}

echo "--- upgrade 0.5.0.0 -> 0.6.0.0"
"$server" upgrade "$new"
settle
check "0.6.0.0 plugin Active, exactly one" plugin_is 0.6.0.0
same_as_before "after the upgrade"
check "full config-verify (all 0.6.0.0 client modules served, markers)" python3 -I "$api" config-verify 0.6.0.0
check "FOCUSED config-verify" python3 -I "$api" config-verify 0.6.0.0 --focused
h second-kept
h native
h compare-up
h sections-new
restart
check "0.6.0.0 Active after a restart" plugin_is 0.6.0.0
same_as_before "after a restart"
h compare-up
h export

echo "--- administrative edit under 0.6.0.0 (draft endpoint), then personal preferences"
h admin-edit
before_files="$(files)"; before_settings="$(sethash)"
python3 -I "$api" config-baseline --focused
h prefs-write
check "the preference writes created preference files" test -n "$(pfiles)"
check "the preference writes did not change a franchise file or settings.json" test "$(files)" = "$before_files" -a "$(sethash)" = "$before_settings"
prefs_before="$(pfiles)"
restart
check "0.6.0.0 Active after a restart with preferences" plugin_is 0.6.0.0
h prefs-check "after a restart"
check "preference files byte-identical after the restart" test "$(pfiles)" = "$prefs_before"
same_as_before "with preferences present"

echo "--- rollback to 0.5.0.0 (compatible: nothing in the data changes)"
"$server" rollback-upgrade "$(latest_snap)"
settle
check "0.5.0.0 plugin Active after the rollback, exactly one" plugin_is 0.5.0.0
same_as_before "after the rollback"
check "preference files untouched while 0.5.0.0 runs (byte-identical)" test "$(pfiles)" = "$prefs_before"
h compare-rb
h old-scripts
h prefs-absent
h edit-kept
h sections-old
check "FOCUSED config-verify on the rolled-back 0.5.0.0 (documents incl. the 0.6.0.0 edit, settings, collections, listings, playback, reconciliation)" python3 -I "$api" config-verify 0.5.0.0 --focused
h edit-old
before_files="$(files)"
python3 -I "$api" config-baseline --focused
check "preference files still untouched after an edit under 0.5.0.0" test "$(pfiles)" = "$prefs_before"

echo "--- upgrade again"
"$server" upgrade "$new"; settle
check "0.6.0.0 Active again" plugin_is 0.6.0.0
check "franchise files identical to the state at the end of the 0.5.0.0 run" test "$(files)" = "$before_files"
check "preference files byte-identical after the second upgrade" test "$(pfiles)" = "$prefs_before"
h prefs-check "after the second upgrade"
h views-kept
h compare-up2
h sections-new
check "FOCUSED config-verify (reconciliation InSync for every franchise)" python3 -I "$api" config-verify 0.6.0.0 --focused
check "no media or NFO change" python3 -I "$media" compare "$manifest"

echo "--- Jellyfin's own backup does not hold the plugin data"
h native-backup
h native-listing

echo "--- quarantine: a preference file of a user that does not exist is moved aside, never deleted"
stray="ffffffffffff4fff8fffffffffffffff.json"
first="$(ls "$PREFS"/*.json | head -1)"
cp -p "$first" "$PREFS/$stray"; strayhash="$(sha256sum "$PREFS/$stray" | cut -d' ' -f1)"
restart
check "the stray file left the preferences folder" test ! -e "$PREFS/$stray"
check "and is in quarantine, byte-identical" bash -c 'for f in "$0"/quarantine/ffffffffffff4fff8fffffffffffffff.*.json; do [ "$(sha256sum "$f" | cut -d" " -f1)" = "$1" ] && exit 0; done; exit 1' "$PREFS" "$strayhash"
check "the real users' preference files are byte-identical" test "$(pfiles)" = "$prefs_before"
h prefs-check "after quarantine"

echo "--- the project's full backup and restore with populated preference files"
"$server" backup
bk="$(latest_backup)"
check "the backup archive lists the preference files" bash -c 'tar -tzf "$0/data.tar.gz" | grep -c "FranchiseOrganizer/preferences/.*\.json" | grep -qv "^0$"' "$bk"
mkdir "$R/bk-extract"; tar -xzf "$bk/data.tar.gz" -C "$R/bk-extract" ./plugins/configurations/FranchiseOrganizer/preferences
check "the preference files inside the backup are byte-identical to the live ones" test "$(cd "$R/bk-extract/plugins/configurations/FranchiseOrganizer/preferences" && sha256sum -- *.json | sort)" = "$prefs_before"
backup_files="$(files)"
h prefs-changed
check "after the backup the preference files and a franchise file differ" test "$(pfiles)" != "$prefs_before" -a "$(files)" != "$backup_files"
"$server" restore "$bk"
settle
check "0.6.0.0 Active after the restore" plugin_is 0.6.0.0
check "restored preference files are byte-identical to the backup" test "$(pfiles)" = "$prefs_before"
check "restored franchise files are byte-identical to the backup" test "$(files)" = "$backup_files"
h after-restore
h compare-up2
check "FOCUSED config-verify after the restore" python3 -I "$api" config-verify 0.6.0.0 --focused
compose down >/dev/null 2>&1
check "both artifact folders are byte-identical to their SHA256SUMS after the rehearsal (nothing wrote into them)" artifacts_intact
echo "=== 0.5.0.0 -> 0.6.0.0 rehearsal exit $fail"; exit $fail

#!/usr/bin/env bash
# Rehearses installation, verification and both rollbacks on a disposable instance.
# Usage: rehearse.sh <work dir> <artifact dir> <series dir A> <series dir B>
# The series folders are read only: their NFO text is copied beside synthetic video.
set -euo pipefail
[ $# -eq 4 ] || { sed -n '2,4p' "$0" >&2; exit 2; }
here="$(dirname "$(realpath "$0")")"
R="$(realpath -m "$1")"; artifact="$(realpath -e "$2")"; a="$3"; b="$4"
case "$R/" in /mnt/*|/var/lib/*|/etc/*) echo "refusing work dir $R" >&2; exit 1 ;; esac
export JFU_R="$R" JF_UID="$(id -u)" JF_GID="$(id -g)"
compose() { docker compose -f "$here/docker-compose.rehearsal.yml" "$@"; }
compose down >/dev/null 2>&1 || true
rm -rf "$R"; mkdir -p "$R/config" "$R/cache" "$R/out"; chmod 700 "$R/out"
"$here/../../research/phase0/gen_media.sh" "$R/media" --no-wwe --mirror "$a" --mirror "$b" >/dev/null
compose up -d >/dev/null 2>&1

export JFU_REHEARSAL=1 JFU_DATA="$R/config" JFU_CONFIG="$R/config/config" JFU_BACKUPS="$R/backups" \
  JFU_OWNER="$(id -un):$(id -gn)" JFU_URL=http://172.31.250.10:8096 JFU_OUT="$R/out" JFU_KEY_FILE="$R/out/api-key" \
  JFU_STOP="docker stop jfu-rehearsal >/dev/null" JFU_START="docker start jfu-rehearsal >/dev/null" \
  JFU_RUNNING="docker ps -q --filter name=^jfu-rehearsal\$ | grep -q ."
server="$here/jfu-server.sh"; api="$here/jfu-api.py"; media="$here/jfu-media.py"; helper="$here/rehearse_helper.py"
fail=0
ok() { echo "PASS rehearsal $*"; }
no() { echo "FAIL rehearsal $*"; fail=1; }
expect_refusal() { local what="$1"; shift; if "$@" >/dev/null 2>&1; then no "$what"; else ok "$what"; fi; }

python3 -B "$helper" setup
manifest="$R/out/media-before.json"
python3 -I "$media" record "$manifest" "$R/media"

echo "--- preflight and backup"
"$server" preflight
expect_refusal "install refused without a backup" "$server" install "$artifact"
"$server" backup
mkdir "$R/bad"; cp "$artifact"/* "$R/bad/"; echo x >> "$R/bad/Jellyfin.Plugin.FranchiseOrganizer.dll"
expect_refusal "install refused for an untested build" "$server" install "$R/bad"
python3 -I "$api" check
python3 -I "$api" baseline "/media/tv/$(basename "$a")" "/media/tv/$(basename "$b")"
cp "$R/out/baseline.json" "$R/out/baseline-preinstall.json"

echo "--- install"
"$server" install "$artifact"
python3 -I "$api" check
python3 -I "$api" baseline "/media/tv/$(basename "$a")" "/media/tv/$(basename "$b")"
expect_refusal "create stops when metadata savers are active" python3 -I "$api" create
python3 -I "$api" create --nfo-savers-reviewed
sleep 45   # delayed verification
python3 -I "$api" verify && ok "verify after creation" || no "verify after creation"
[ "${JFU_HOLD:-0}" = 1 ] && { echo "holding the instance after creation"; exit 0; }
docker restart jfu-rehearsal >/dev/null; python3 -B "$helper" wait
python3 -I "$api" verify && ok "verify after restart" || no "verify after restart"
python3 -I "$media" compare "$manifest" && ok "no media or NFO change with NFO saver on" || no "media changed after creation"
python3 -I "$api" export

echo "--- rollback 1: cleanup and uninstall"
expect_refusal "uninstall refused while the collection exists" "$server" uninstall
python3 -I "$api" cleanup
sleep 5
"$server" uninstall
python3 -B "$helper" same-as-baseline plugin-absent && ok "state after uninstall matches the baseline" || no "state after uninstall"
python3 -I "$media" compare "$manifest" && ok "no media change after uninstall" || no "media changed by uninstall"

echo "--- rollback 2: reinstall, then restore the backup"
"$server" install "$artifact"
python3 -I "$api" create --nfo-savers-reviewed
latest="$(ls -d "$R"/backups/2*/ | sort | tail -1)"
"$server" restore "${latest%/}"
python3 -B "$helper" same-as-baseline plugin-absent && ok "state after restore matches the baseline" || no "state after restore"
python3 -I "$media" compare "$manifest" && ok "no media change after restore" || no "media changed by restore"

compose down >/dev/null 2>&1
echo "=== rehearsal exit $fail"; exit $fail

#!/usr/bin/env bash
# Every runtime suite against freshly reset test instances.
# Usage: run_all.sh <DBZ Kai dir> <DBZ Super dir> <screenshot dir>
set -uo pipefail
cd "$(dirname "$(realpath "$0")")"
[ $# -eq 3 ] || { sed -n 3p "$0" >&2; exit 2; }
shots="$(realpath -m "$3")"; mkdir -p "$shots" .data; rc=0
step() { echo "=== $1"; shift; "$@" || { rc=1; echo "=== step failed"; }; }
url() { echo "http://$(./harness.sh ip):8096"; }
wait_up() { python -B -c 'import jf; jf.wait_up()'; }

step phase3 ./run_phase3.sh
step "admin page" env JF="$(url)" bash -c "timeout 200 node admin_page.mjs \$JF '$shots'"
step phase2 ./run_phase2.sh "$1" "$2"
# Skeleton and File Transformation checks (Phase 1) on the Phase 2 instance.
step "ft absent" env JF="$(url)" python -B smoke.py web stock
./harness.sh ft >/dev/null && ./harness.sh restart >/dev/null 2>&1
export JF="$(url)"; wait_up
step "ft injected" python -B smoke.py web injected
step "api" python -B smoke.py api
box=$(python -B - <<'PY'
import time, urllib.parse, jf
def items(q): return jf.call("GET", "/Items?Recursive=true&" + q)[0]["Items"]
ids = [i["Id"] for i in items("IncludeItemTypes=Series&Limit=2") + items("IncludeItemTypes=Movie&Limit=1") + items("IncludeItemTypes=Episode&Limit=1")]
cid = jf.call("POST", "/Collections?" + urllib.parse.urlencode({"name": "C7 Mixed"}))[0]["Id"]
time.sleep(5)
jf.call("POST", f"/Collections/{cid}/Items?ids=" + ",".join(ids)); time.sleep(5)
print(cid)
PY
)
step "browser" timeout 150 node browser.mjs "$JF" "$box" "$shots"
./harness.sh down >/dev/null 2>&1; ./harness.sh noft
step "first collection" ./run_first_collection.sh
echo "=== overall exit $rc"; exit $rc

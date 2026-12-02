#!/usr/bin/env bash
# 61-12 and 61-11: stop the instance while the startup reconciliation runs (as production's upgrade did, 4 s after start), and
# cold-start with File Transformation + Home Screen Sections. Test instance only.
set -uo pipefail
cd "$(dirname "$(realpath "$0")")"
fail=0
for i in 1 2 3 4 5 6; do
  ./harness.sh restart >/dev/null
  sleep $((i % 4 + 1))           # 1-4 s after start: during startup tasks
  docker stop jf-test >/dev/null
  log="$(docker logs jf-test 2>&1)"
  if grep -qE "ObjectDisposedException|Error executing Scheduled Task" <<<"$log"; then echo "FAIL 61-12 run $i: shutdown error"; grep -E "ObjectDisposed|Error executing" <<<"$log" | head -3; fail=1; else echo "PASS 61-12 run $i: stopped $((i % 4 + 1)) s after start, no ObjectDisposedException or scheduled-task error"; fi
done
for i in 1 2 3; do
  ./harness.sh restart >/dev/null
  for _ in $(seq 40); do curl -s "http://$(./harness.sh ip):8096/health" | grep -q Healthy && break; sleep 3; done
  sleep 6
  log="$(docker logs jf-test 2>&1)"
  grep -q "Franchise browser registered with File Transformation" <<<"$log" && echo "PASS 61-11 cold start $i: registered with File Transformation" || { echo "FAIL 61-11 cold start $i: no registration"; fail=1; }
  grep -qE "ERR\].*(FranchiseOrganizer|Franchise Organizer)" <<<"$log" && { echo "FAIL 61-11 cold start $i: plugin error"; fail=1; }
  idx="$(curl -s "http://$(./harness.sh ip):8096/web/index.html")"
  grep -q "FranchiseOrganizer/Client/main.js" <<<"$idx" && grep -qi "HomeScreenSections" <<<"$idx" && echo "PASS 61-11 cold start $i: index.html carries both plugins' scripts" || { echo "FAIL 61-11 cold start $i: index.html"; fail=1; }
done
echo "=== shutdown/compat exit $fail"; exit $fail

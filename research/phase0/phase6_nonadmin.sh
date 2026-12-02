#!/usr/bin/env bash
# Non-admin users must not reach management operations. Run after run_phase6.sh; users from phase6_setup.py (password = name).
set -u
cd "$(dirname "$(realpath "$0")")"; export JF="http://$(./harness.sh ip):8096"; F=${1:?franchise id}
tok=$(curl -s -X POST "$JF/Users/AuthenticateByName" -H 'Content-Type: application/json' -H 'Authorization: MediaBrowser Client="t", Device="t", DeviceId="t", Version="1"' -d '{"Username":"viewer","Pw":"viewer"}' | python3 -c 'import sys,json;print(json.load(sys.stdin)["AccessToken"])')
H="Authorization: MediaBrowser Client=\"t\", Device=\"t\", DeviceId=\"t\", Version=\"1\", Token=\"$tok\""
bad=0
for call in "GET /FranchiseOrganizer/Admin/Franchises" "GET /FranchiseOrganizer/Admin/Franchises/$F" "PUT /FranchiseOrganizer/Admin/Franchises/$F/Hiding" "DELETE /FranchiseOrganizer/Admin/Franchises/$F" "POST /FranchiseOrganizer/Admin/Franchises/$F/Views"; do
  set -- $call; code=$(curl -s -o /dev/null -w '%{http_code}' -X "$1" "$JF$2" -H "$H" -H 'Content-Type: application/json' -H 'If-Match: x' -d '{}')
  if [ "$code" = 401 ] || [ "$code" = 403 ]; then echo "PASS $call -> $code"; else echo "FAIL $call -> $code"; bad=1; fi
done
exit $bad

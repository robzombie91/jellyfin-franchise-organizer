#!/usr/bin/env bash
# Runs one step of the community template workflow against the catalog (a checkout of the templates branch), pushes the
# result, and only then announces it on the issue. Usage: update-catalog.sh <publish|unpublish|index>
# Environment: as workflow.mjs (GITHUB_TOKEN, GITHUB_REPOSITORY, GITHUB_EVENT_PATH, CATALOG). Exits non-zero if the
# catalog could not be pushed; a publish or removal is then reported as not done, and its label removed for a retry.
set -euo pipefail
step="$1"
here="$(cd "$(dirname "$0")" && pwd)"
catalog="${CATALOG:-catalog}"
export ANNOUNCE_FILE="${ANNOUNCE_FILE:-$(mktemp -u "${RUNNER_TEMP:-/tmp}/announce.XXXXXX")}"
rm -f "$ANNOUNCE_FILE"
workflow() { node "$here/workflow.mjs" "$@"; }

workflow "$step"
for attempt in 1 2 3 4 5; do
  git -C "$catalog" add -A
  if ! git -C "$catalog" diff --cached --quiet; then
    git -C "$catalog" commit -q -m "Update the community template collection ($step)"
  fi
  # In effect only when the templates branch itself holds this result, not just the local checkout.
  if [ "$(git -C "$catalog" rev-parse HEAD)" = "$(git -C "$catalog" ls-remote origin refs/heads/templates | cut -f1)" ]; then
    echo "Nothing changed."
    workflow announce
    exit 0
  fi
  if git -C "$catalog" push -q origin HEAD:templates; then
    workflow announce
    exit 0
  fi
  # Another run pushed first: start again from its result. Redoing the step is safe: it only rewrites files, and
  # RETRY=1 keeps it from writing to GitHub. The announcement waits for a push that succeeds.
  [ "$attempt" -lt 5 ] || break
  sleep $(( attempt * ${RETRY_DELAY:-3} + RANDOM % ${RETRY_JITTER:-5} ))
  git -C "$catalog" fetch -q origin templates
  git -C "$catalog" reset -q --hard FETCH_HEAD
  RETRY=1 workflow "$step"
done
echo "::error::Could not update the templates branch after 5 attempts."
workflow announce-failed
exit 1

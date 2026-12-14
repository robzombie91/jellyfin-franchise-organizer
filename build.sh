#!/usr/bin/env bash
# Reproducible build in the pinned .NET 10 SDK image (D-018).
# Usage: ./build.sh          restore, build, test, package into dist/   (NO_TESTS=1 ./build.sh: the same without running the tests; maintenance patches only)
#        ./build.sh <cmd...> run any command in the build container
set -euo pipefail
cd "$(dirname "$(realpath "$0")")"
IMAGE="mcr.microsoft.com/dotnet/sdk@sha256:8c6edfb26c85153f236d26efebd9ad349aec403583f343f201ee67838b23658d"
mkdir -p .cache/home
docker_cmd=(docker)
if [[ "${JF_DOCKER_SUDO:-0}" == 1 ]]; then docker_cmd=(sudo docker); fi

# Pull separately so a dropped connection never retries a build or test.
if ! "${docker_cmd[@]}" image inspect "$IMAGE" >/dev/null 2>&1; then
  "${docker_cmd[@]}" info >/dev/null
  for attempt in 1 2 3 4; do
    if "${docker_cmd[@]}" pull "$IMAGE"; then break; fi
    if [ "$attempt" -eq 4 ]; then
      echo "SDK download failed after four attempts. Build did not start." >&2
      exit 1
    fi
    delay=$((5 * attempt))
    echo "SDK pull failed. Retrying in ${delay}s..." >&2
    sleep "$delay"
  done
fi

run() {
  "${docker_cmd[@]}" run --pull=never --rm --user "$(id -u):$(id -g)" -v "$PWD:/src" -w /src \
    -e HOME=/src/.cache/home -e NUGET_PACKAGES=/src/.cache/nuget \
    -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 \
    "$IMAGE" "$@"
}

if [ $# -gt 0 ]; then run "$@"; exit; fi

P=src/Jellyfin.Plugin.FranchiseOrganizer
OUT=dist/FranchiseOrganizer
# LOCKED=0 lets restore update packages.lock.json after an intentional dependency change.
LOCK=$([ "${LOCKED:-1}" = 1 ] && echo --locked-mode || echo --force-evaluate)
run sh -euc "
  dotnet restore Jellyfin.Plugin.FranchiseOrganizer.sln $LOCK
  dotnet build Jellyfin.Plugin.FranchiseOrganizer.sln -c Release --no-restore
  [ "${NO_TESTS:-0}" = 1 ] || dotnet test Jellyfin.Plugin.FranchiseOrganizer.sln -c Release --no-build
  rm -rf $OUT && mkdir -p $OUT
  cp $P/bin/Release/net10.0/Jellyfin.Plugin.FranchiseOrganizer.dll $P/meta.json $OUT/
"
ls -l "$OUT"

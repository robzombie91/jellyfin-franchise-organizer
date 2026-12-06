#!/usr/bin/env bash
# Reproducible build in the pinned .NET 10 SDK image (D-018).
# Usage: ./build.sh          restore, build, test, package into dist/   (NO_TESTS=1 ./build.sh: the same without running the tests; maintenance patches only)
#        ./build.sh <cmd...> run any command in the build container
set -euo pipefail
cd "$(dirname "$(realpath "$0")")"
IMAGE="mcr.microsoft.com/dotnet/sdk@sha256:8c6edfb26c85153f236d26efebd9ad349aec403583f343f201ee67838b23658d"
mkdir -p .cache/home

run() {
  docker run --rm --user "$(id -u):$(id -g)" -v "$PWD:/src" -w /src \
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

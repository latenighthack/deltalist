#!/usr/bin/env bash
# Runs a Kotlin/Native mingwX64 test executable (test.exe) under Wine, in Docker (linux/amd64).
#
# Usage: scripts/wine-test.sh <path/to/test.exe> [more exe...]
#   e.g. ./gradlew :deltalist-native:linkDebugTestMingwX64 :deltalist-core:linkDebugTestMingwX64
#        scripts/wine-test.sh deltalist-native/build/bin/mingwX64/debugTest/test.exe \
#                             deltalist-core/build/bin/mingwX64/debugTest/test.exe
#
# The image (deltalist-wine-test, debian:stable-slim + wine64) is built on first use from the Dockerfile embedded
# below, so the script is the only file needed. On a Linux host with wine installed and no Docker, set
# WINE_TEST_NATIVE=1 to run `wine` directly. The Wine prefix is created in a throwaway container per run
# (WINEDEBUG=-all hides Wine's own noise; test output and the exit code are the executable's).
set -euo pipefail
image="${WINE_TEST_IMAGE:-deltalist-wine-test}"
[ $# -ge 1 ] || { sed -n '2,12p' "$0"; exit 2; }
status=0
if [ -z "${WINE_TEST_NATIVE:-}" ] && ! docker image inspect "$image" >/dev/null 2>&1; then
  docker build --platform linux/amd64 -t "$image" - <<'DOCKERFILE'
FROM debian:stable-slim
ENV DEBIAN_FRONTEND=noninteractive WINEDEBUG=-all WINEPREFIX=/wine
RUN dpkg --add-architecture i386 \
 && apt-get update \
 && apt-get install -y --no-install-recommends wine wine64 ca-certificates \
 && rm -rf /var/lib/apt/lists/*
DOCKERFILE
fi
for exe in "$@"; do
  exe="$(cd "$(dirname "$exe")" && pwd)/$(basename "$exe")"
  echo "== $exe"
  if [ -n "${WINE_TEST_NATIVE:-}" ]; then
    WINEDEBUG=-all wine "$exe" || status=$?
  else
    docker run --rm --platform linux/amd64 -e WINEDEBUG=-all -v "$(dirname "$exe"):/t:ro" "$image" \
      sh -c "wine64 /t/$(basename "$exe") 2>&1 || wine /t/$(basename "$exe") 2>&1" || status=$?
  fi
done
exit $status

#!/usr/bin/env bash
# Runs a Kotlin/Native linuxX64 test executable (test.kexe) in a Linux container.
#
# Usage: scripts/linux-test.sh <path/to/test.kexe> [more kexe...]
#   e.g. ./gradlew :deltalist-native:linkDebugTestLinuxX64 :deltalist-core:linkDebugTestLinuxX64
#        scripts/linux-test.sh deltalist-native/build/bin/linuxX64/debugTest/test.kexe
#
# Needs Docker. The container is linux/amd64 (the kexe is x86-64) and mounts the executable's directory read-only.
# On a Linux x64 host with no Docker, just run the kexe directly. Image: override with LINUX_TEST_IMAGE.
set -euo pipefail
image="${LINUX_TEST_IMAGE:-debian:stable-slim}"
[ $# -ge 1 ] || { sed -n '2,9p' "$0"; exit 2; }
status=0
for exe in "$@"; do
  exe="$(cd "$(dirname "$exe")" && pwd)/$(basename "$exe")"
  echo "== $exe"
  docker run --rm --platform linux/amd64 -v "$(dirname "$exe"):/t:ro" "$image" "/t/$(basename "$exe")" || status=$?
done
exit $status

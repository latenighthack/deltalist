#!/usr/bin/env bash
# Builds demo-qt on Linux (Qt 6.8 from Debian trixie) in a Docker container and runs its offscreen self-test.
#
# Usage: demo-qt/ci/linux-build.sh [linux/arm64|linux/amd64] [screenshot-dir]
# Build the library first, for the same architecture:
#   ./gradlew :demo-native:linkDeltalist_demoDebugSharedLinuxArm64     (linux/arm64, the default)
#   ./gradlew :demo-native:linkDeltalist_demoDebugSharedLinuxX64       (linux/amd64)
#
# Needs Docker. The repo is mounted read-only; the build happens inside the container.
set -euo pipefail
platform="${1:-linux/arm64}"
case "$platform" in
  linux/arm64) target=linuxArm64 ;;
  linux/amd64) target=linuxX64 ;;
  *) sed -n '2,9p' "$0"; exit 2 ;;
esac
repo="$(cd "$(dirname "$0")/../.." && pwd)"
lib="demo-native/build/bin/$target/deltalist_demoDebugShared/libdeltalist_demo.so"
[ -f "$repo/$lib" ] || { echo "missing $lib; build it first"; exit 1; }
shots="${2:-}"
[ -z "$shots" ] || { mkdir -p "$shots"; shots="$(cd "$shots" && pwd)"; }
docker run --rm --platform "$platform" -v "$repo:/repo:ro" ${shots:+-v "$shots:/shots"} \
  -e LIB="/repo/$lib" "${DELTALIST_QT_IMAGE:-debian:trixie}" bash -euo pipefail -c '
    export DEBIAN_FRONTEND=noninteractive
    apt-get update -qq
    apt-get install -y -qq --no-install-recommends cmake g++ ninja-build fonts-dejavu-core \
      qt6-base-dev qt6-declarative-dev qt6-declarative-dev-tools \
      qml6-module-qtquick qml6-module-qtquick-window qml6-module-qtquick-controls qml6-module-qtquick-layouts \
      qml6-module-qtquick-templates qml6-module-qtqml-models qml6-module-qtqml-workerscript \
      qml6-module-qt-labs-qmlmodels >/dev/null
    echo "== $(uname -m), $(g++ --version | head -1), Qt $(dpkg-query -W -f="\${Version}" qt6-base-dev)"
    cmake -S /repo/demo-qt -B /tmp/build -G Ninja -DCMAKE_BUILD_TYPE=Release -DDELTALIST_DEMO_LIBRARY="$LIB" \
      -DCMAKE_CXX_FLAGS="-Wall -Wextra"
    cmake --build /tmp/build
    mkdir -p /shots
    QT_QPA_PLATFORM=offscreen /tmp/build/demo-qt --self-test /shots
    echo "== OK"'

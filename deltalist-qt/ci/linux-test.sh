#!/usr/bin/env bash
# Runs the deltalist-qt unit tests (fake ABI) and then the Qt Test and Qt Quick Test suites against libdeltalist_demo,
# on Linux (Qt 6.8 from Debian trixie) in a Docker container.
#
# Usage: deltalist-qt/ci/linux-test.sh [linux/amd64]
#   Build the Linux x64 test library first:  ./gradlew :demo-native:linkDeltalist_demoDebugSharedLinuxX64
#   (on an Apple silicon Mac the container is linux/amd64 under emulation: slow, but it is the library's only Linux target here.)
#
# The repository is mounted read-only; the build happens inside the container. Needs Docker.
# Environment: DELTALIST_QT_IMAGE (default debian:trixie), DELTALIST_DEMO_LIBRARY (default: the linuxX64 debug .so).
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
platform="${1:-linux/amd64}"
image="${DELTALIST_QT_IMAGE:-debian:trixie}"
lib="${DELTALIST_DEMO_LIBRARY:-$repo/demo-native/build/bin/linuxX64/deltalist_demoDebugShared/libdeltalist_demo.so}"
[ -f "$lib" ] || { echo "missing $lib: run ./gradlew :demo-native:linkDeltalist_demoDebugSharedLinuxX64" >&2; exit 1; }
libdir="$(cd "$(dirname "$lib")" && pwd)"
docker run --rm --platform "$platform" \
  -v "$repo:/repo:ro" -v "$libdir:/demolib:ro" "$image" bash -euxo pipefail -c '
    export DEBIAN_FRONTEND=noninteractive
    apt-get update -qq
    apt-get install -y -qq --no-install-recommends cmake g++ make \
      qt6-base-dev qt6-declarative-dev qt6-declarative-dev-tools \
      qml6-module-qtquick qml6-module-qtqml qml6-module-qtqml-workerscript qml6-module-qttest \
      qml6-module-qtquick-window qml6-module-qtqml-models qml6-module-qt-labs-qmlmodels \
      qml6-module-qtquick-templates qml6-module-qtquick-controls >/dev/null
    set +x
    echo "== uname: $(uname -m)"; g++ --version | head -1; cmake --version | head -1
    echo "== Qt: $(dpkg-query -W -f="\${Version}" qt6-base-dev)"
    set -x
    cmake -S /repo/deltalist-qt -B /tmp/build -DCMAKE_BUILD_TYPE=Debug -DDELTALIST_QT_BUILD_TESTS=ON \
      -DDELTALIST_DEMO_LIBRARY=/demolib/libdeltalist_demo.so
    cmake --build /tmp/build --parallel
    export QT_QPA_PLATFORM=offscreen QT_QUICK_BACKEND=software
    ctest --test-dir /tmp/build -L unit --no-tests=error --output-on-failure
    ctest --test-dir /tmp/build -L native --no-tests=error --output-on-failure
    echo "== OK"'

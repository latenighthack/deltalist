#!/usr/bin/env bash
# Builds the deltalist-qt sources zip on Linux (Qt 6.8 from Debian trixie) in a Docker container.
#
# Usage: deltalist-qt/ci/linux-build.sh <deltalist-qt-<version>-sources.zip> [linux/amd64|linux/arm64]
#   e.g. ./gradlew :deltalist-qt:deltalistQtSourcesZip
#        deltalist-qt/ci/linux-build.sh deltalist-qt/build/distributions/deltalist-qt-*-sources.zip linux/arm64
#
# Needs Docker. Platform defaults to the host's. The zip is unpacked inside the container (nothing is written to the
# repo) and the deltalist_qt library and deltalist_qtplugin targets are built with -Wall -Wextra -Werror; the dl_
# symbols stay unresolved, so no executable is linked. deltalist.h is mounted from deltalist-native's cinterop dir.
# Image: override with DELTALIST_QT_IMAGE (default debian:trixie). Extra compiler flags: DELTALIST_QT_CXX_FLAGS.
set -euo pipefail
[ $# -ge 1 ] || { sed -n '2,10p' "$0"; exit 2; }
zip="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
platform="${2:-}"
image="${DELTALIST_QT_IMAGE:-debian:trixie}"
here="$(cd "$(dirname "$0")" && pwd)"
headers="$(cd "$here/../../deltalist-native/src/nativeInterop/cinterop" && pwd)"
docker run --rm ${platform:+--platform "$platform"} \
  -v "$zip:/in/sources.zip:ro" -v "$headers:/in/headers:ro" \
  -e CXXFLAGS_EXTRA="${DELTALIST_QT_CXX_FLAGS:--Wall -Wextra -Werror}" "$image" bash -euxo pipefail -c '
    export DEBIAN_FRONTEND=noninteractive
    apt-get update -qq
    apt-get install -y -qq --no-install-recommends cmake g++ ninja-build unzip \
      qt6-base-dev qt6-declarative-dev qt6-declarative-dev-tools >/dev/null
    set +x
    echo "== uname: $(uname -m)"; g++ --version | head -1; cmake --version | head -1
    echo "== Qt: $(dpkg-query -W -f="\${Version}" qt6-base-dev)"
    set -x
    mkdir /w && cd /w && unzip -q /in/sources.zip
    cmake -S deltalist-qt -B build -G Ninja -DCMAKE_BUILD_TYPE=Release -DDELTALIST_INCLUDE_DIR=/in/headers \
      -DCMAKE_CXX_FLAGS="$CXXFLAGS_EXTRA"
    cmake --build build --target deltalist_qt deltalist_qtplugin
    echo "== OK"'

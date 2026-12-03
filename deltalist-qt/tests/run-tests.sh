#!/usr/bin/env bash
# Builds libdeltalist_demo with Gradle, configures and builds the deltalist-qt tests with CMake, and runs them with CTest:
# first the unit tests (fake ABI, label `unit`), then the suites against the library (label `native`).
#
# Usage: deltalist-qt/tests/run-tests.sh [extra ctest args]
#   macOS arm64 and Linux x64 hosts. Needs Qt 6.8+ (Core, Gui, Qml, Quick, Test, QuickTest) and its QML modules
#   (QtQuick, QtTest, Qt.labs.qmlmodels) at runtime, CMake 3.21+, a C++20 compiler, a JDK for Gradle.
# Environment:
#   DELTALIST_QT_PREFIX     CMAKE_PREFIX_PATH for Qt (default: /opt/homebrew on macOS when it exists)
#   DELTALIST_QT_TEST_BUILD build directory (default: <repo>/build/deltalist-qt-tests)
#   DELTALIST_DEMO_LIBRARY  use this prebuilt libdeltalist_demo instead of running Gradle
#   DELTALIST_QT_BUILD_TYPE CMake build type (default Debug)
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
build="${DELTALIST_QT_TEST_BUILD:-$repo/build/deltalist-qt-tests}"

case "$(uname -s)-$(uname -m)" in
  Darwin-arm64)  task=linkDeltalist_demoDebugSharedMacosArm64; dir=macosArm64; lib=libdeltalist_demo.dylib ;;
  Linux-x86_64)  task=linkDeltalist_demoDebugSharedLinuxX64;   dir=linuxX64;   lib=libdeltalist_demo.so ;;
  *) echo "unsupported host $(uname -s)-$(uname -m): the demo library is built for macOS arm64 and Linux x64 here" >&2; exit 2 ;;
esac

if [ -z "${DELTALIST_DEMO_LIBRARY:-}" ]; then
  (cd "$repo" && ./gradlew ":demo-native:$task" --stacktrace)
  DELTALIST_DEMO_LIBRARY="$repo/demo-native/build/bin/$dir/deltalist_demoDebugShared/$lib"
fi
[ -f "$DELTALIST_DEMO_LIBRARY" ] || { echo "missing $DELTALIST_DEMO_LIBRARY" >&2; exit 1; }

prefix="${DELTALIST_QT_PREFIX:-}"
if [ -z "$prefix" ] && [ "$(uname -s)" = Darwin ] && [ -d /opt/homebrew ]; then prefix=/opt/homebrew; fi

cmake -S "$repo/deltalist-qt" -B "$build" \
  -DCMAKE_BUILD_TYPE="${DELTALIST_QT_BUILD_TYPE:-Debug}" \
  -DDELTALIST_QT_BUILD_TESTS=ON \
  -DDELTALIST_DEMO_LIBRARY="$DELTALIST_DEMO_LIBRARY" \
  ${prefix:+-DCMAKE_PREFIX_PATH="$prefix"}
cmake --build "$build" --parallel
export QT_QPA_PLATFORM=offscreen QT_QUICK_BACKEND=software
echo "== unit tests (fake ABI)"
ctest --test-dir "$build" -L unit --no-tests=error --output-on-failure "$@"
echo "== native tests (libdeltalist_demo)"
ctest --test-dir "$build" -L native --output-on-failure "$@"

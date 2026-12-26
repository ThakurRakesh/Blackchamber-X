#!/usr/bin/env bash
# Builds the in-house C++ engine (bcxcore) and runs its self-test. Needs cmake and a C++17 compiler.
set -euo pipefail
here="$(cd "$(dirname "$0")/.." && pwd)"
cmake -S "$here/native/bcx_core" -B "$here/native/bcx_core/build" -DCMAKE_BUILD_TYPE=Release "$@"
cmake --build "$here/native/bcx_core/build" --config Release -j
(cd "$here/native/bcx_core/build" && ./bcxcore_selftest)
echo "bcxcore ready in native/bcx_core/build"

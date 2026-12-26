# Builds the in-house C++ engine (bcxcore.dll) with CMake + MSVC and runs its self-test.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $root "native/bcx_core"
$build = Join-Path $src "build"
cmake -S $src -B $build
cmake --build $build --config Release
& (Join-Path $build "Release/bcxcore_selftest.exe")
Write-Host "bcxcore.dll ready in $build\Release"

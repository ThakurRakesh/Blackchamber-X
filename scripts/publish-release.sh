#!/usr/bin/env bash
# Release publish with DLL locks: Release build without symbols, optional Obfuscar obfuscation,
# then an ECDSA P-384 signed integrity manifest. At startup the Studio refuses to run (and exits
# cleanly) if any signed binary changed. It never deletes or corrupts files.
#
#   scripts/publish-release.sh <private-key.pem> [output-dir]
#   CLMS_INTEGRITY_PUBLIC_KEY must hold the matching public key on the machine that runs the Studio.
set -euo pipefail
KEY="${1:?usage: publish-release.sh <private-key.pem> [output-dir]}"
OUT="${2:-publish/api}"
dotnet publish src/CustomLLMStudio.Api -c Release -o "$OUT" -p:DebugType=none -p:DebugSymbols=false
if command -v obfuscar.console >/dev/null 2>&1 && [ -f scripts/obfuscar.xml ]; then
  echo "obfuscating CustomLLMStudio.* assemblies"
  (cd "$OUT" && obfuscar.console ../../scripts/obfuscar.xml && cp -f Obfuscated/*.dll . && rm -rf Obfuscated)
else
  echo "Obfuscar not installed (dotnet tool install -g Obfuscar.GlobalTool); skipping obfuscation"
fi
dotnet run --project src/CustomLLMStudio.Cli -c Release -- integrity sign "$OUT" "$KEY"
echo "signed release in $OUT"

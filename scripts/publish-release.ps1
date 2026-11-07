# Windows release publish with DLL locks: Release build, optional Obfuscar, optional Authenticode
# signing (signtool + your code-signing certificate), then the ECDSA P-384 integrity manifest.
#   .\scripts\publish-release.ps1 -PrivateKey keys\private.pem [-Out publish\api] [-CertThumbprint ABC123...]
param([Parameter(Mandatory)] [string]$PrivateKey, [string]$Out = "publish\api", [string]$CertThumbprint)
$ErrorActionPreference = "Stop"
dotnet publish src/CustomLLMStudio.Api -c Release -o $Out -p:DebugType=none -p:DebugSymbols=false
if ((Get-Command obfuscar.console -ErrorAction SilentlyContinue) -and (Test-Path scripts\obfuscar.xml)) {
  Push-Location $Out; obfuscar.console ..\..\scripts\obfuscar.xml; Copy-Item Obfuscated\*.dll . -Force; Remove-Item Obfuscated -Recurse; Pop-Location
} else { Write-Host "Obfuscar not installed; skipping obfuscation" }
if ($CertThumbprint) {
  Get-ChildItem $Out -Filter "CustomLLMStudio*.dll" | ForEach-Object { signtool sign /sha1 $CertThumbprint /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 $_.FullName }
}
dotnet run --project src/CustomLLMStudio.Cli -c Release -- integrity sign $Out $PrivateKey
Write-Host "signed release in $Out"

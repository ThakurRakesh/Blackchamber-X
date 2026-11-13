# Windows release publish with DLL locks, using only free, in-house tooling: Release build, Obfuscar,
# an optional self-signed Authenticode signature (no paid certificate), then the in-house ECDSA P-384
# integrity manifest that the Studio checks at every start.
#   .\scripts\publish-release.ps1 -PrivateKey keys\private.pem [-Out publish\api] [-SelfSign]
param([Parameter(Mandatory)] [string]$PrivateKey, [string]$Out = "publish\api", [switch]$SelfSign)
$ErrorActionPreference = "Stop"
dotnet publish src/CustomLLMStudio.Api -c Release -o $Out -p:DebugType=none -p:DebugSymbols=false
if ((Get-Command obfuscar.console -ErrorAction SilentlyContinue) -and (Test-Path scripts\obfuscar.xml)) {
  Push-Location $Out; obfuscar.console ..\..\scripts\obfuscar.xml; Copy-Item Obfuscated\*.dll . -Force; Remove-Item Obfuscated -Recurse; Pop-Location
} else { Write-Host "Obfuscar not installed; skipping obfuscation" }
if ($SelfSign) {
  # Free self-signed code-signing certificate kept in the current user's store (created once, reused).
  $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object Subject -eq "CN=Custom LLM Studio Release" | Select-Object -First 1
  if (-not $cert) { $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject "CN=Custom LLM Studio Release" -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(5) }
  Get-ChildItem $Out -Filter "CustomLLMStudio*.dll" | ForEach-Object { Set-AuthenticodeSignature -FilePath $_.FullName -Certificate $cert -HashAlgorithm SHA256 | Out-Null }
  Write-Host "self-signed with $($cert.Thumbprint). Machines that should trust it: import the certificate into Trusted Publishers."
}
dotnet run --project src/CustomLLMStudio.Cli -c Release -- integrity sign $Out $PrivateKey
Write-Host "signed release in $Out"

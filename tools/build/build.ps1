<#
  Reproducible release build for PandaPad.

    powershell -ExecutionPolicy Bypass -File tools/build/build.ps1            # test + build
    powershell -ExecutionPolicy Bypass -File tools/build/build.ps1 -SkipTests

  Output: dist/PandaPad.exe (single file, ~1 MB) and dist/PandaPad.exe.sha256
  Requirements (build machine only): .NET SDK 7+ and the .NET Framework 4.8
  targeting pack (included with Visual Studio / "Developer Pack").
#>
param([switch]$SkipTests)
$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..\..")
Set-Location $root

if (-not $SkipTests) {
    dotnet test tests/PandaPad.Core.Tests -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
}

Remove-Item -Recurse -Force src/PandaPad/bin/Release, src/PandaPad/obj/Release -ErrorAction SilentlyContinue
dotnet build src/PandaPad -c Release --nologo -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

New-Item -ItemType Directory -Force dist | Out-Null
Copy-Item src/PandaPad/bin/Release/net48/PandaPad.exe dist/PandaPad.exe -Force
$hash = (Get-FileHash dist/PandaPad.exe -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  PandaPad.exe" | Out-File -Encoding ascii dist/PandaPad.exe.sha256
$info = (Get-Item dist/PandaPad.exe).VersionInfo
"PandaPad $($info.ProductVersion)  ->  dist/PandaPad.exe  ($([math]::Round((Get-Item dist/PandaPad.exe).Length / 1KB)) KB)"
"SHA-256 $hash"

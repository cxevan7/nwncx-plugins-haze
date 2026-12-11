# Builds every plugin under plugins\ natively on Windows and stages each as <Out>\<id>\: plugin.json and its NativeAOT
# library. Needs the .NET SDK global.json names and the MSVC build tools (run it from a Developer PowerShell). A plugin
# whose plugin.json lists helpers (aitex, dlss) needs vendor SDKs this script does not fetch, so it is left out and
# says so: a manifest naming a missing helper would only be refused at load.
#
# Usage (PowerShell):  .\tools\build.ps1 -Out dist
param([string]$Out = 'dist')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
New-Item -ItemType Directory -Force -Path $Out | Out-Null
foreach ($dir in Get-ChildItem -Directory plugins) {
    $id = $dir.Name
    if (-not (Get-ChildItem -Path $dir.FullName -Filter *.csproj)) { continue }
    $manifest = Get-Content -Raw (Join-Path $dir.FullName 'plugin.json') | ConvertFrom-Json
    if ($manifest.helpers) { Write-Host "   $id left out: it needs helpers ($($manifest.helpers -join ', '))"; continue }
    $pub = Join-Path 'build\pub' $id
    Write-Host ">> plugin $id ($($manifest.library))"
    dotnet publish $dir.FullName -c Release -r win-x64 -o $pub
    if ($LASTEXITCODE -ne 0) { throw "$id did not build" }
    $stage = Join-Path $Out $id
    if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    Copy-Item (Join-Path $pub $manifest.library) $stage
    Copy-Item (Join-Path $dir.FullName 'plugin.json') $stage
}
Write-Host ">> plugins staged in $Out"
Get-ChildItem $Out | ForEach-Object { Write-Host "   $($_.Name)" }

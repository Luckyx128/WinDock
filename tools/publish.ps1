<#
.SYNOPSIS
  Publishes WinDock for distribution: dist\WinDock-<version>-win-x64.zip (+ .sha256).
.DESCRIPTION
  Framework-dependent single folder (needs the .NET 10 Desktop Runtime), so the zip stays small.
  The zip name is what the in-app updater looks for in a GitHub release: attach it to a release tagged v<version>.
  Run from any folder:  powershell -ExecutionPolicy Bypass -File tools\publish.ps1
#>
param([string]$Runtime = "win-x64")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$proj = Join-Path $root "src\WinDock\WinDock.csproj"
$version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> in $proj" }

$dist = Join-Path $root "dist"
$out = Join-Path $dist "WinDock-$version"
$zip = Join-Path $dist "WinDock-$version-$Runtime.zip"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }

dotnet publish $proj -c Release -r $Runtime --self-contained false -p:DebugType=none -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path "$zip.sha256" -Value "$hash  $(Split-Path $zip -Leaf)" -Encoding ascii
Write-Host "Version $version"
Write-Host "Zip     $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
Write-Host "SHA256  $hash"

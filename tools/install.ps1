<#
.SYNOPSIS
  Installs (or reinstalls) WinDock from a published zip into %LOCALAPPDATA%\Programs\WinDock, with a Start menu
  shortcut. No administrator needed. The in-app updater replaces the files of this folder.
  powershell -ExecutionPolicy Bypass -File tools\install.ps1 -Zip dist\WinDock-6.0.0-win-x64.zip
#>
param([Parameter(Mandatory = $true)][string]$Zip)
$ErrorActionPreference = "Stop"
$target = Join-Path $env:LOCALAPPDATA "Programs\WinDock"
Get-Process WinDock -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$target*" } | ForEach-Object {
    throw "Close WinDock (running from $target) before installing."
}
New-Item -ItemType Directory -Force $target | Out-Null
Expand-Archive -Path $Zip -DestinationPath $target -Force

$lnk = Join-Path ([Environment]::GetFolderPath("Programs")) "WinDock.lnk"
$shell = New-Object -ComObject WScript.Shell
$s = $shell.CreateShortcut($lnk)
$s.TargetPath = Join-Path $target "WinDock.exe"
$s.WorkingDirectory = $target
$s.Save()
Write-Host "Installed to $target"
Write-Host "Shortcut   $lnk"

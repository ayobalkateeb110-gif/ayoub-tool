<#
.SYNOPSIS
    Downloads official open-source Android Platform-Tools into dist\tools for bundling into the Ayoub Tool Windows Installer.
#>
$ErrorActionPreference = "Stop"
$RootDir = Split-Path -Parent $PSScriptRoot
$ToolsDir = Join-Path $RootDir "dist\tools"
New-Item -ItemType Directory -Force -Path $ToolsDir | Out-Null

$PtUrl = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip"
$PtZip = Join-Path $ToolsDir "platform-tools.zip"

Write-Host "[Ayoub Tool] Downloading official Google Android SDK Platform-Tools..." -ForegroundColor Cyan
Invoke-WebRequest -Uri $PtUrl -OutFile $PtZip -UseBasicParsing

Write-Host "[Ayoub Tool] Extracting platform-tools..." -ForegroundColor Cyan
Expand-Archive -Path $PtZip -DestinationPath $ToolsDir -Force
Remove-Item -Path $PtZip -Force

Write-Host "[Ayoub Tool] Platform-Tools ready at: $ToolsDir\platform-tools" -ForegroundColor Green
Write-Host "[Ayoub Tool] Additional open-source engines (Heimdall/Thor, MTKClient, EDL-NG, spd_dump, PotatoNV) can be placed in $ToolsDir or downloaded from inside Ayoub Tool -> Tools Manager." -ForegroundColor Yellow

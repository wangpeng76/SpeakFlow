#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$InstallDir
)

$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $PSCommandPath
if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    $scriptParent = Split-Path -Parent $scriptDir
    $workspaceRoot = Split-Path -Parent $scriptParent
    $InstallDir = Join-Path $workspaceRoot 'SpeakFlow-App'
}

$installFullPath = [System.IO.Path]::GetFullPath($InstallDir)
$normalizedInstall = $installFullPath.TrimEnd('\')
$driveRoot = ([System.IO.Path]::GetPathRoot($installFullPath)).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($normalizedInstall) -or $normalizedInstall.Length -lt 10 -or $normalizedInstall -eq $driveRoot) {
    throw "卸载目录不安全：$installFullPath"
}

$startupShortcut = Join-Path ([Environment]::GetFolderPath('Startup')) 'SpeakFlow.lnk'
if (Test-Path -LiteralPath $startupShortcut) {
    Remove-Item -LiteralPath $startupShortcut -Force
}

$startMenuDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'SpeakFlow'
if (Test-Path -LiteralPath $startMenuDir) {
    Remove-Item -LiteralPath $startMenuDir -Recurse -Force
}

$desktopShortcut = Join-Path ([Environment]::GetFolderPath('Desktop')) 'SpeakFlow.lnk'
if (Test-Path -LiteralPath $desktopShortcut) {
    Remove-Item -LiteralPath $desktopShortcut -Force
}

if (Test-Path -LiteralPath $installFullPath) {
    Remove-Item -LiteralPath $installFullPath -Recurse -Force
}

Write-Host "已卸载 SpeakFlow。"

#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$InstallDir,
    [switch]$DesktopShortcut
)

$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $PSCommandPath
$scriptParent = Split-Path -Parent $scriptDir
$workspaceRoot = Split-Path -Parent $scriptParent
$siblingAppRoot = Join-Path $workspaceRoot 'app'
$buildAppRoot = Join-Path $scriptParent 'build\app'
$portableAppRoot = Join-Path $scriptParent 'build\portable'

$sourceRoot = if (Test-Path -LiteralPath (Join-Path $scriptDir 'SpeakFlow.exe')) {
    $scriptDir
}
elseif (Test-Path -LiteralPath (Join-Path $scriptParent 'SpeakFlow.exe')) {
    $scriptParent
}
elseif (Test-Path -LiteralPath (Join-Path $portableAppRoot 'SpeakFlow.exe')) {
    $portableAppRoot
}
elseif (Test-Path -LiteralPath (Join-Path $buildAppRoot 'SpeakFlow.exe')) {
    $buildAppRoot
}
else {
    $scriptParent
}
$projectFilesRoot = if (Test-Path -LiteralPath (Join-Path $scriptParent 'README.md')) {
    $scriptParent
}
elseif (Test-Path -LiteralPath (Join-Path $sourceRoot 'README.md')) {
    $sourceRoot
}
else {
    $null
}

$resolvedSourceRoot = (Resolve-Path -LiteralPath $sourceRoot).Path
if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    $InstallDir = Join-Path (Split-Path -Parent $resolvedSourceRoot) 'SpeakFlow-App'
}
$installFullPath = [System.IO.Path]::GetFullPath($InstallDir)

if ([string]::IsNullOrWhiteSpace($installFullPath) -or $installFullPath.Length -lt 10) {
    throw "安装目录不安全：$installFullPath"
}

$launcher = Join-Path $resolvedSourceRoot 'SpeakFlow.exe'
if (-not (Test-Path -LiteralPath $launcher)) {
    throw "Cannot find SpeakFlow.exe. Run scripts\Build-Launcher.ps1 first."
}

New-Item -ItemType Directory -Path $installFullPath -Force | Out-Null

$copyMap = @(
    @{ From = $launcher; To = (Join-Path $installFullPath 'SpeakFlow.exe') }
)

# Framework-dependent development builds need their assemblies and runtime descriptors.
# Self-contained single-file builds need only the EXE; never copy private config/cache/audio.
foreach ($dependency in Get-ChildItem -LiteralPath $resolvedSourceRoot -File) {
    if ($dependency.Extension -eq '.dll' -or $dependency.Name -like '*.deps.json' -or $dependency.Name -like '*.runtimeconfig.json') {
        $copyMap += @{ From = $dependency.FullName; To = (Join-Path $installFullPath $dependency.Name) }
    }
}

foreach ($name in @('README.md', 'LICENSE', 'CHANGELOG.md', 'SECURITY.md', 'config.example.json')) {
    $source = if ($projectFilesRoot) { Join-Path $projectFilesRoot $name } else { Join-Path $resolvedSourceRoot $name }
    if (Test-Path -LiteralPath $source) {
        $copyMap += @{ From = $source; To = (Join-Path $installFullPath $name) }
    }
}

foreach ($item in $copyMap) {
    Copy-Item -LiteralPath $item.From -Destination $item.To -Force
}

$assetSource = if ($projectFilesRoot) { Join-Path $projectFilesRoot 'assets' } else { Join-Path $resolvedSourceRoot 'assets' }
if (Test-Path -LiteralPath $assetSource) {
    $assetTarget = Join-Path $installFullPath 'assets'
    New-Item -ItemType Directory -Path $assetTarget -Force | Out-Null
    Copy-Item -Path (Join-Path $assetSource '*') -Destination $assetTarget -Recurse -Force
}

$startMenuDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'SpeakFlow'
New-Item -ItemType Directory -Path $startMenuDir -Force | Out-Null

$wscriptShell = New-Object -ComObject WScript.Shell
$shortcut = $wscriptShell.CreateShortcut((Join-Path $startMenuDir 'SpeakFlow.lnk'))
$shortcut.TargetPath = Join-Path $installFullPath 'SpeakFlow.exe'
$shortcut.WorkingDirectory = $installFullPath
$shortcut.IconLocation = "$(Join-Path $installFullPath 'SpeakFlow.exe'),0"
$shortcut.Description = 'SpeakFlow text-to-speech tray tool'
$shortcut.Save()

if ($DesktopShortcut) {
    $desktopShortcut = $wscriptShell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'SpeakFlow.lnk'))
    $desktopShortcut.TargetPath = Join-Path $installFullPath 'SpeakFlow.exe'
    $desktopShortcut.WorkingDirectory = $installFullPath
    $desktopShortcut.IconLocation = "$(Join-Path $installFullPath 'SpeakFlow.exe'),0"
    $desktopShortcut.Description = 'SpeakFlow text-to-speech tray tool'
    $desktopShortcut.Save()
}

Write-Host "已安装到：$installFullPath"
Write-Host "已创建开始菜单快捷方式：$startMenuDir"

#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')]
    [string]$Version = '3.1.1',

    [string]$OutputRoot,

    [switch]$SkipBuild,

    [switch]$SkipInstaller,

    [string]$IsccPath
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $PSCommandPath
$repoRoot = Split-Path -Parent $scriptDir
$distRoot = if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    Join-Path $repoRoot 'dist'
}
else {
    [System.IO.Path]::GetFullPath($OutputRoot)
}
$baseName = "SpeakFlow-$Version-win-x64"
$packageDir = Join-Path $distRoot $baseName
$zipPath = Join-Path $distRoot "$baseName-portable.zip"
$checksumsPath = Join-Path $distRoot 'SHA256SUMS.txt'
$allowedPrefix = [System.IO.Path]::GetFullPath($distRoot).TrimEnd('\') + '\'
$packageFullPath = [System.IO.Path]::GetFullPath($packageDir)
if (-not $packageFullPath.StartsWith($allowedPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Package path is outside dist: $packageFullPath"
}
foreach ($target in @($packageFullPath, $zipPath, $checksumsPath)) {
    if (Test-Path -LiteralPath $target) {
        throw "Release output already exists; choose a different version or output directory. Existing files were preserved: $target"
    }
}
if (-not $SkipBuild) {
    & (Join-Path $scriptDir 'Build-Launcher.ps1') -SelfContained
}

$portableExe = Join-Path $repoRoot 'build\portable\SpeakFlow.exe'
if (-not (Test-Path -LiteralPath $portableExe -PathType Leaf)) {
    throw "Portable executable is missing: $portableExe"
}

New-Item -ItemType Directory -Path $distRoot -Force | Out-Null
New-Item -ItemType Directory -Path $packageFullPath | Out-Null
Copy-Item -LiteralPath $portableExe -Destination $packageFullPath
foreach ($name in @('README.md', 'README.zh-CN.md', 'LICENSE', 'CHANGELOG.md', 'SECURITY.md', 'config.example.json')) {
    Copy-Item -LiteralPath (Join-Path $repoRoot $name) -Destination $packageFullPath
}

Compress-Archive -LiteralPath $packageFullPath -DestinationPath $zipPath -CompressionLevel Optimal
$artifacts = @($zipPath)

if (-not $SkipInstaller) {
    $compiler = $null
    if (-not [string]::IsNullOrWhiteSpace($IsccPath)) {
        $compiler = [System.IO.Path]::GetFullPath($IsccPath)
    }
    else {
        $command = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
        if ($command) {
            $compiler = $command.Source
        }
        else {
            $candidates = @(
                (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
                (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe'),
                'C:\Program Files\Inno Setup 7\ISCC.exe',
                'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
            )
            $compiler = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
        }
    }
    if ([string]::IsNullOrWhiteSpace($compiler) -or -not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
        throw 'Inno Setup compiler was not found. Install Inno Setup or pass -IsccPath.'
    }

    $installerScript = Join-Path $repoRoot 'installer\SpeakFlow.iss'
    if (-not (Test-Path -LiteralPath $installerScript -PathType Leaf)) {
        throw "Installer definition is missing: $installerScript"
    }
    $installerName = "$baseName-setup"
    $installerPath = Join-Path $distRoot "$installerName.exe"
    if (Test-Path -LiteralPath $installerPath) {
        throw "Installer already exists; existing file was preserved: $installerPath"
    }

    & $compiler `
        "/DAppVersion=$Version" `
        "/DRepoRoot=$repoRoot" `
        "/DReleaseOutputDir=$distRoot" `
        "/DInstallerBaseName=$installerName" `
        $installerScript
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup compilation failed (exit $LASTEXITCODE)."
    }
    if (-not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
        throw "Inno Setup did not create the expected installer: $installerPath"
    }
    $artifacts += $installerPath
}

$checksumLines = foreach ($artifact in $artifacts) {
    $hash = (Get-FileHash -LiteralPath $artifact -Algorithm SHA256).Hash
    "$hash  $([System.IO.Path]::GetFileName($artifact))"
}
[System.IO.File]::WriteAllLines($checksumsPath, $checksumLines, [System.Text.UTF8Encoding]::new($false))

Write-Host "Portable folder: $packageFullPath"
Write-Host "Portable ZIP: $zipPath"
if (-not $SkipInstaller) { Write-Host "Installer: $installerPath" }
Write-Host "Checksums: $checksumsPath"
Write-Host 'Only the EXE is needed to run. No user settings, caches or speech files were packaged.'

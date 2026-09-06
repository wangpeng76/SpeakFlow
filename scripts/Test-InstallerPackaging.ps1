#requires -Version 5.1
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSCommandPath)
$version = '3.0.0-test-' + [DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff')
$outputRoot = Join-Path $repoRoot (Join-Path 'build\installer-tests' $version)
$packageScript = Join-Path $repoRoot 'scripts\Package-Release.ps1'

& $packageScript -Version $version -OutputRoot $outputRoot -SkipBuild

$baseName = "SpeakFlow-$version-win-x64"
$zipPath = Join-Path $outputRoot "$baseName-portable.zip"
$installerPath = Join-Path $outputRoot "$baseName-setup.exe"
$checksumsPath = Join-Path $outputRoot 'SHA256SUMS.txt'

foreach ($artifact in @($zipPath, $installerPath, $checksumsPath)) {
    if (-not (Test-Path -LiteralPath $artifact -PathType Leaf)) {
        throw "Release artifact was not created: $artifact"
    }
}
if ((Get-Item -LiteralPath $installerPath).Length -lt 1MB) {
    throw 'Installer is unexpectedly small.'
}

$manifest = @(Get-Content -LiteralPath $checksumsPath)
foreach ($artifact in @($zipPath, $installerPath)) {
    $hash = (Get-FileHash -LiteralPath $artifact -Algorithm SHA256).Hash
    $expectedLine = "$hash  $([System.IO.Path]::GetFileName($artifact))"
    if ($manifest -notcontains $expectedLine) {
        throw "Checksum manifest does not match release artifact: $expectedLine"
    }
}

Write-Output 'INSTALLER_PACKAGING_TEST=PASS'
Write-Output "INSTALLER=$installerPath"
Write-Output "CHECKSUMS=$checksumsPath"

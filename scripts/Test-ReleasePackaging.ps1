#requires -Version 5.1
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSCommandPath)
$version = '3.0.0-test'
$outputRoot = Join-Path $repoRoot 'build\verification\packaging\portable'
if ((Test-Path -LiteralPath $outputRoot) -and
    (-not (Test-Path -LiteralPath $outputRoot -PathType Container) -or
     @(Get-ChildItem -LiteralPath $outputRoot -Force).Count -gt 0)) {
    throw "Test output is not empty; existing files were preserved. Confirm cleanup of this exact path before retrying: $outputRoot"
}
$packageScript = Join-Path $repoRoot 'scripts\Package-Release.ps1'

& $packageScript -Version $version -OutputRoot $outputRoot -SkipBuild -SkipInstaller

$baseName = "SpeakFlow-$version-win-x64"
$zipPath = Join-Path $outputRoot "$baseName-portable.zip"
$checksumsPath = Join-Path $outputRoot 'SHA256SUMS.txt'

if (-not (Test-Path -LiteralPath $zipPath -PathType Leaf)) {
    throw "Portable ZIP was not created: $zipPath"
}
if (-not (Test-Path -LiteralPath $checksumsPath -PathType Leaf)) {
    throw "Checksum manifest was not created: $checksumsPath"
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $entryNames = @($archive.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
}
finally {
    $archive.Dispose()
}

$requiredEntries = @(
    "$baseName/SpeakFlow.exe",
    "$baseName/README.md",
    "$baseName/README.zh-CN.md",
    "$baseName/LICENSE",
    "$baseName/CHANGELOG.md",
    "$baseName/SECURITY.md",
    "$baseName/config.example.json"
)
foreach ($entry in $requiredEntries) {
    if ($entryNames -notcontains $entry) {
        throw "Portable ZIP is missing: $entry"
    }
}
if ($entryNames | Where-Object { $_ -match '(^|/)(config\.json|cache|audio)(/|$)' }) {
    throw 'Portable ZIP contains private configuration, cache, or audio files.'
}

$expectedHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
$manifest = @(Get-Content -LiteralPath $checksumsPath)
$expectedLine = "$expectedHash  $([System.IO.Path]::GetFileName($zipPath))"
if ($manifest -notcontains $expectedLine) {
    throw "Checksum manifest does not match the portable ZIP: $expectedLine"
}

Write-Output 'RELEASE_PACKAGING_TEST=PASS'
Write-Output "ZIP=$zipPath"
Write-Output "CHECKSUMS=$checksumsPath"

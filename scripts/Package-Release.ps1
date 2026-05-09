#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$Version = 'dev'
)

$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $PSCommandPath
$repoRoot = Split-Path -Parent $scriptDir
$workspaceRoot = Split-Path -Parent $repoRoot
$siblingAppRoot = Join-Path $workspaceRoot 'app'
$appRoot = if (Test-Path -LiteralPath $siblingAppRoot) {
    $siblingAppRoot
}
else {
    Join-Path $repoRoot 'build\app'
}
$distRoot = Join-Path $repoRoot 'dist'
$packageName = if ([string]::IsNullOrWhiteSpace($Version) -or $Version -eq 'dev') {
    'SpeakFlow'
}
else {
    "SpeakFlow-$Version"
}
$packageDir = Join-Path $distRoot $packageName

$resolvedRepoRoot = (Resolve-Path -LiteralPath $repoRoot).Path
$packageFullPath = [System.IO.Path]::GetFullPath($packageDir)
if (-not $packageFullPath.StartsWith($resolvedRepoRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "打包目录不在项目目录内：$packageFullPath"
}

& (Join-Path $scriptDir 'Build-Launcher.ps1')

if (Test-Path -LiteralPath $packageDir) {
    Remove-Item -LiteralPath $packageDir -Recurse -Force
}
New-Item -ItemType Directory -Path $packageDir -Force | Out-Null

$copyMap = @(
    @{ From = (Join-Path $appRoot 'SpeakFlow.exe'); To = 'SpeakFlow.exe' },
    @{ From = (Join-Path $appRoot 'Start-SpeakFlow.ps1'); To = 'Start-SpeakFlow.ps1' },
    @{ From = (Join-Path $scriptDir 'Install-Startup.ps1'); To = 'Install-Startup.ps1' },
    @{ From = (Join-Path $scriptDir 'Uninstall-Startup.ps1'); To = 'Uninstall-Startup.ps1' },
    @{ From = (Join-Path $scriptDir 'Install-App.ps1'); To = 'Install-App.ps1' },
    @{ From = (Join-Path $scriptDir 'Uninstall-App.ps1'); To = 'Uninstall-App.ps1' },
    @{ From = (Join-Path $repoRoot 'README.md'); To = 'README.md' },
    @{ From = (Join-Path $repoRoot 'README.zh-CN.md'); To = 'README.zh-CN.md' },
    @{ From = (Join-Path $repoRoot 'LICENSE'); To = 'LICENSE' },
    @{ From = (Join-Path $repoRoot 'CHANGELOG.md'); To = 'CHANGELOG.md' },
    @{ From = (Join-Path $repoRoot 'SECURITY.md'); To = 'SECURITY.md' },
    @{ From = (Join-Path $repoRoot 'config.example.json'); To = 'config.example.json' }
)

foreach ($item in $copyMap) {
    $from = $item.From
    $to = Join-Path $packageDir $item.To
    if (-not (Test-Path -LiteralPath $from)) {
        throw "缺少打包文件：$from"
    }

    Copy-Item -LiteralPath $from -Destination $to -Force
}

$assetSource = Join-Path $repoRoot 'assets'
if (Test-Path -LiteralPath $assetSource) {
    $assetTarget = Join-Path $packageDir 'assets'
    New-Item -ItemType Directory -Path $assetTarget -Force | Out-Null
    Copy-Item -Path (Join-Path $assetSource '*') -Destination $assetTarget -Recurse -Force
}

Write-Host "已生成绿色包目录：$packageDir"

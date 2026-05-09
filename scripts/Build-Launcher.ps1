#requires -Version 5.1
[CmdletBinding()]
param()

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
$sourcePath = Join-Path $repoRoot 'src\SpeakFlowLauncher.cs'
$mainScriptSource = Join-Path $repoRoot 'src\Start-SpeakFlow.ps1'
$outputPath = Join-Path $appRoot 'SpeakFlow.exe'

if (-not (Test-Path -LiteralPath $sourcePath)) {
    throw "找不到启动器源码：$sourcePath"
}
if (-not (Test-Path -LiteralPath $mainScriptSource)) {
    throw "找不到主脚本源码：$mainScriptSource"
}

New-Item -ItemType Directory -Path $appRoot -Force | Out-Null

if (Test-Path -LiteralPath $outputPath) {
    Remove-Item -LiteralPath $outputPath -Force
}

$legacyOutputPaths = @(
    (Join-Path $workspaceRoot 'CodexReadAloud.exe'),
    (Join-Path $repoRoot 'CodexReadAloud.exe'),
    (Join-Path $appRoot 'CodexReadAloud.exe'),
    (Join-Path $repoRoot 'SpeakFlow.exe')
)
foreach ($legacyOutputPath in $legacyOutputPaths) {
    if (Test-Path -LiteralPath $legacyOutputPath) {
        Remove-Item -LiteralPath $legacyOutputPath -Force
    }
}

Add-Type `
    -Path $sourcePath `
    -OutputAssembly $outputPath `
    -OutputType WindowsApplication `
    -ReferencedAssemblies System.Windows.Forms,System.Drawing

Copy-Item -LiteralPath $mainScriptSource -Destination (Join-Path $appRoot 'Start-SpeakFlow.ps1') -Force

$assetSource = Join-Path $repoRoot 'assets'
if (Test-Path -LiteralPath $assetSource) {
    $assetTarget = Join-Path $appRoot 'assets'
    New-Item -ItemType Directory -Path $assetTarget -Force | Out-Null
    Copy-Item -Path (Join-Path $assetSource '*') -Destination $assetTarget -Recurse -Force
}

$runtimeScriptTarget = Join-Path $appRoot 'scripts'
New-Item -ItemType Directory -Path $runtimeScriptTarget -Force | Out-Null
foreach ($scriptName in @('Install-Startup.ps1', 'Uninstall-Startup.ps1')) {
    Copy-Item -LiteralPath (Join-Path $scriptDir $scriptName) -Destination (Join-Path $runtimeScriptTarget $scriptName) -Force
}

$item = Get-Item -LiteralPath $outputPath
Write-Host "已生成：$($item.FullName)"
Write-Host "大小：$($item.Length) bytes"
Write-Host "软件本体目录：$appRoot"

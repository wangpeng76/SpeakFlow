#requires -Version 5.1
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$appName = 'SpeakFlow'
$scriptDir = Split-Path -Parent $PSCommandPath
$scriptParent = Split-Path -Parent $scriptDir
$workspaceRoot = Split-Path -Parent $scriptParent
$siblingAppRoot = Join-Path $workspaceRoot 'app'
$buildAppRoot = Join-Path $scriptParent 'build\app'

$candidateRoots = @(
    $scriptDir,
    $scriptParent,
    $siblingAppRoot,
    $buildAppRoot
)
$projectRoot = $null
foreach ($candidateRoot in $candidateRoots) {
    if ([string]::IsNullOrWhiteSpace($candidateRoot)) {
        continue
    }
    if ((Test-Path -LiteralPath (Join-Path $candidateRoot 'SpeakFlow.exe')) -or
        (Test-Path -LiteralPath (Join-Path $candidateRoot 'Start-SpeakFlow.ps1')) -or
        (Test-Path -LiteralPath (Join-Path $candidateRoot 'src\Start-SpeakFlow.ps1'))) {
        $projectRoot = $candidateRoot
        break
    }
}
if (-not $projectRoot) {
    $projectRoot = $scriptParent
}

$sourceMainScript = Join-Path $projectRoot 'src\Start-SpeakFlow.ps1'
$releaseMainScript = Join-Path $projectRoot 'Start-SpeakFlow.ps1'
$mainScript = if (Test-Path -LiteralPath $releaseMainScript) {
    $releaseMainScript
}
else {
    $sourceMainScript
}

if (-not (Test-Path -LiteralPath $mainScript)) {
    throw "找不到主脚本：$mainScript"
}

function ConvertTo-SingleQuotedPowerShellLiteral {
    param([Parameter(Mandatory)][string]$Value)
    return "'" + ($Value -replace "'", "''") + "'"
}

$startupDir = [Environment]::GetFolderPath('Startup')
$shortcutPath = Join-Path $startupDir "$appName.lnk"
$launcherExe = Join-Path $projectRoot 'SpeakFlow.exe'
$powershell = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'

$wscriptShell = New-Object -ComObject WScript.Shell
$shortcut = $wscriptShell.CreateShortcut($shortcutPath)
$shortcut.WorkingDirectory = $projectRoot
$shortcut.Description = 'SpeakFlow text-to-speech tray tool'

if (Test-Path -LiteralPath $launcherExe) {
    $shortcut.TargetPath = $launcherExe
    $shortcut.Arguments = '--minimized'
    $shortcut.IconLocation = "$launcherExe,0"
}
else {
    $mainLiteral = ConvertTo-SingleQuotedPowerShellLiteral -Value $mainScript
    $titleLiteral = ConvertTo-SingleQuotedPowerShellLiteral -Value $appName
    $messageLiteral = ConvertTo-SingleQuotedPowerShellLiteral -Value 'SpeakFlow 启动失败：程序路径暂不可用，请确认同步目录已经挂载。'
    $startupCommand = "if (Test-Path -LiteralPath $mainLiteral) { & $mainLiteral -StartMinimized } else { Add-Type -AssemblyName System.Windows.Forms; [System.Windows.Forms.MessageBox]::Show($messageLiteral, $titleLiteral) | Out-Null }"
    $shortcut.TargetPath = $powershell
    $shortcut.Arguments = "-NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -Command `"$startupCommand`""
    $shortcut.IconLocation = "$powershell,0"
}

$shortcut.Save()

Write-Host "已创建开机启动项：$shortcutPath"

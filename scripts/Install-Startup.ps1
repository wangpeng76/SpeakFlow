#requires -Version 5.1
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $PSCommandPath
$repoRoot = Split-Path -Parent $scriptDir
$candidates = @($scriptDir, $repoRoot, (Join-Path $repoRoot 'build\portable'), (Join-Path $repoRoot 'build\app'))
$launcherExe = $null
foreach ($candidate in $candidates) {
    $path = Join-Path $candidate 'SpeakFlow.exe'
    if (Test-Path -LiteralPath $path -PathType Leaf) { $launcherExe = (Resolve-Path -LiteralPath $path).Path; break }
}
if (-not $launcherExe) { throw 'Build SpeakFlow.exe first. Script-hosted startup is no longer used.' }
$shortcutPath = Join-Path ([Environment]::GetFolderPath('Startup')) 'SpeakFlow.lnk'
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $launcherExe
$shortcut.Arguments = '--minimized'
$shortcut.WorkingDirectory = Split-Path -Parent $launcherExe
$shortcut.IconLocation = "$launcherExe,0"
$shortcut.Description = 'SpeakFlow native desktop app'
$shortcut.Save()
Write-Host "Startup shortcut: $shortcutPath"

#requires -Version 5.1
[CmdletBinding()]
param()

# Read-only inventory. There is deliberately no delete/move/force mode.
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path -LiteralPath (Split-Path -Parent (Split-Path -Parent $PSCommandPath))).Path
$repoPrefix = $repoRoot.TrimEnd('\') + '\'

function Test-InDirectory([string]$Path, [string]$Directory) {
    return $Path.Equals($Directory, [StringComparison]::OrdinalIgnoreCase) -or
        $Path.StartsWith($Directory.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)
}

function Get-InventoryTree([string]$Path) {
    $pending = New-Object 'System.Collections.Generic.Stack[string]'
    $pending.Push($Path)
    while ($pending.Count -gt 0) {
        $item = Get-Item -LiteralPath $pending.Pop() -Force
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Linked paths require manual inspection; inventory stopped without changing anything: $($item.FullName)"
        }
        $item
        if ($item.PSIsContainer) {
            foreach ($child in Get-ChildItem -LiteralPath $item.FullName -Force) {
                $pending.Push($child.FullName)
            }
        }
    }
}

function New-InventoryRow([string]$Kind, [string]$Path, [string]$Purpose, [object[]]$Files) {
    $bytes = ($Files | Measure-Object -Property Length -Sum).Sum
    if ($null -eq $bytes) { $bytes = 0 }
    [pscustomobject]@{
        Kind = $Kind
        Path = $Path
        Bytes = [long]$bytes
        MiB = [math]::Round($bytes / 1MB, 2)
        Purpose = $Purpose
    }
}

$legacyRoots = @(
    'src\SpeakFlow.App\bin', 'src\SpeakFlow.App\obj',
    'build\app\verification', 'build\portable\verification',
    'build\release-tests', 'build\installer-tests',
    'build\release-staging-20260916-3.0.0',
    'build\release-staging-20260916-3.0.0-r2',
    'build\release-staging-20260916-3.0.0-r3',
    'build\speed-compact-20260915', 'build\speed-debug-20260915',
    'build\speed-inline-20260915', 'build\speed-preview-20260915',
    'build\speed-preview-20260915-draft', 'build\speed-ready-20260915',
    'build\speed-tray-20260916', 'build\speed-winrt-check',
    'build\speed-probe\bin', 'build\speed-probe\obj',
    'build\winrt-speed-probe\bin', 'build\winrt-speed-probe\obj',
    'build\speech-validation'
)

foreach ($relative in $legacyRoots) {
    $root = [IO.Path]::GetFullPath((Join-Path $repoRoot $relative))
    if (-not $root.StartsWith($repoPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Inventory path is outside the project: $root"
    }
    if (-not (Test-Path -LiteralPath $root)) { continue }
    $ancestor = $root
    while (Test-InDirectory $ancestor $repoRoot) {
        if (((Get-Item -LiteralPath $ancestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Linked ancestor requires manual inspection; inventory stopped: $ancestor"
        }
        if ($ancestor -eq $repoRoot) { break }
        $ancestor = Split-Path -Parent $ancestor
    }
    $entries = @(Get-InventoryTree $root)
    $files = @($entries | Where-Object { -not $_.PSIsContainer })
    $evidenceDirs = @($entries | Where-Object { $_.PSIsContainer -and $_.Name -eq 'verification' })
    $evidenceFiles = @($files | Where-Object {
        $_.Name -match '^(probe-.*\.json|.*test\.json|results\.json|SHA256SUMS\.txt)$'
    })
    $evidencePaths = @($evidenceDirs | ForEach-Object FullName) + @($evidenceFiles | ForEach-Object FullName)
    foreach ($evidence in $evidenceDirs) {
        New-InventoryRow 'Evidence' $evidence.FullName 'Preserve synthetic fixtures, reports and rendered layouts before recycling the parent.' @($files | Where-Object { Test-InDirectory $_.FullName $evidence.FullName })
    }
    foreach ($evidence in $evidenceFiles) {
        if (@($evidenceDirs | Where-Object { Test-InDirectory $evidence.FullName $_.FullName }).Count -eq 0) {
            New-InventoryRow 'Evidence' $evidence.FullName 'Preserve historical test/probe/checksum evidence before recycling the parent.' @($evidence)
        }
    }
    $outsideEvidence = @($entries | Where-Object {
        $entryPath = $_.FullName
        @($evidencePaths | Where-Object { Test-InDirectory $entryPath $_ }).Count -eq 0
    })
    $protectedDirs = @($outsideEvidence | Where-Object {
        $_.PSIsContainer -and $_.Name -in @('audio', 'cache', 'models', 'resources', 'engines')
    })
    $protectedFiles = @($outsideEvidence | Where-Object {
        -not $_.PSIsContainer -and
        ($_.Name -match '^config(-location)?\.json($|\.)' -or $_.Extension -in @('.wav', '.mp3', '.onnx', '.bin'))
    })
    $protectedPaths = @($protectedDirs | ForEach-Object FullName) + @($protectedFiles | ForEach-Object FullName)
    foreach ($item in $protectedDirs) {
        New-InventoryRow 'Protected' $item.FullName 'Runtime data/resources: keep in place, not build-cleanup targets.' @($files | Where-Object { Test-InDirectory $_.FullName $item.FullName })
    }
    foreach ($item in $protectedFiles) {
        if (@($protectedDirs | Where-Object { Test-InDirectory $item.FullName $_.FullName }).Count -eq 0) {
            New-InventoryRow 'Protected' $item.FullName 'User configuration, backups or audio/resources: keep in place.' @($item)
        }
    }
    $disposable = @($outsideEvidence | Where-Object {
        $filePath = $_.FullName
        -not $_.PSIsContainer -and
        ($_.Extension -in @('.exe', '.dll', '.pdb', '.zip') -or $_.Name -match '\.(deps|runtimeconfig)\.json$') -and
        @($protectedPaths | Where-Object { Test-InDirectory $filePath $_ }).Count -eq 0
    })
    $unknownFiles = @($outsideEvidence | Where-Object {
        -not $_.PSIsContainer -and $_.FullName -notin @($disposable.FullName) -and
        $_.Name -notin @('README.md', 'README.zh-CN.md', 'LICENSE', 'CHANGELOG.md', 'SECURITY.md', 'config.example.json')
    })
    # bin/obj are rebuildable; arbitrary old preview directories are not assumed disposable.
    $isBuildDirectory = (Split-Path -Leaf $root) -in @('bin', 'obj')
    if ($protectedPaths.Count -eq 0 -and ($isBuildDirectory -or $unknownFiles.Count -eq 0)) {
        New-InventoryRow 'Candidate' $root 'Obsolete generated directory; archive Evidence rows first, then obtain exact-path confirmation.' $files
    }
    else {
        foreach ($item in $disposable) {
            New-InventoryRow 'Candidate' $item.FullName 'Obsolete binary/package only; leave configuration, resources and evidence in place.' @($item)
        }
        foreach ($item in $unknownFiles) {
            if (@($protectedPaths | Where-Object { Test-InDirectory $item.FullName $_ }).Count -eq 0) {
                New-InventoryRow 'Protected' $item.FullName 'Unclassified file: retain; do not infer deletion authority.' @($item)
            }
        }
    }
}

foreach ($relative in @('build\app', 'build\portable', 'build\cache', 'build\branding', 'build\verification', 'build\edge-diagnostics', 'dist')) {
    $path = Join-Path $repoRoot $relative
    if (Test-Path -LiteralPath $path) {
        [pscustomobject]@{ Kind = 'Retained'; Path = $path; Bytes = $null; MiB = $null; Purpose = 'Active output/cache, retained evidence, diagnostics or release area; not scanned for bulk cleanup.' }
    }
}
foreach ($relative in @('build\speed-probe\Program.cs', 'build\speed-probe\SpeedProbe.csproj', 'build\winrt-speed-probe\Program.cs', 'build\winrt-speed-probe\WinRtSpeedProbe.csproj')) {
    $path = Join-Path $repoRoot $relative
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        New-InventoryRow 'Diagnostic' $path 'Keep diagnostic source; only its bin/obj output is eligible for cleanup.' @((Get-Item -LiteralPath $path))
    }
}

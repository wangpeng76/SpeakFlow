#requires -Version 5.1
[CmdletBinding()]
param(
    [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSCommandPath)
$projectPath = Join-Path $repoRoot 'src\SpeakFlow.App\SpeakFlow.App.csproj'
$appRoot = Join-Path $repoRoot $(if ($SelfContained) { 'build\portable' } else { 'build\app' })
$iconRoot = Join-Path $repoRoot 'build\branding'
New-Item -ItemType Directory -Path $iconRoot -Force | Out-Null

# Reuse the existing brand asset as the EXE icon. Generated artifacts stay in build/.
Add-Type -AssemblyName System.Drawing
$logoPath = Join-Path $repoRoot 'assets\speakflow-logo.png'
$iconPath = Join-Path $iconRoot 'SpeakFlow.ico'
if (-not (Test-Path -LiteralPath $iconPath -PathType Leaf) -or
    (Get-Item -LiteralPath $logoPath).LastWriteTimeUtc -gt (Get-Item -LiteralPath $iconPath).LastWriteTimeUtc) {
    $source = [System.Drawing.Image]::FromFile($logoPath)
    $bitmap = [System.Drawing.Bitmap]::new($source, [System.Drawing.Size]::new(256, 256))
    $png = [System.IO.MemoryStream]::new()
    try {
        $bitmap.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
        $payload = $png.ToArray()
        $stream = [System.IO.File]::Create($iconPath)
        $writer = [System.IO.BinaryWriter]::new($stream)
        try {
            $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]1)
            $writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([byte]0)
            $writer.Write([uint16]1); $writer.Write([uint16]32)
            $writer.Write([uint32]$payload.Length); $writer.Write([uint32]22)
            $writer.Write($payload)
        }
        finally { $writer.Dispose(); $stream.Dispose() }
    }
    finally { $png.Dispose(); $bitmap.Dispose(); $source.Dispose() }
}

$dotnetExe = (Get-Command 'dotnet.exe' -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$buildArgs = @('build', $projectPath, '-c', 'Release', "-p:ApplicationIcon=$iconPath")
if ($SelfContained) {
    $buildArgs = @('publish', $projectPath, '-c', 'Release', '-o', $appRoot,
        "-p:ApplicationIcon=$iconPath", '-p:DebugType=None', '-p:DebugSymbols=false')
    $buildArgs += @('-r', 'win-x64', '--self-contained', 'true',
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true')
}
& $dotnetExe @buildArgs
if ($LASTEXITCODE -ne 0) { throw "Native build failed (exit $LASTEXITCODE)." }
Write-Host "Built: $(Join-Path $appRoot 'SpeakFlow.exe')"
Write-Host 'Run the EXE directly. No PowerShell script is required at runtime.'

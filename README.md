# SpeakFlow 3.0

Playback speed is available in the bottom bar and the system tray's right-click menu: 0.75×, 1.0×, 1.25×, 1.5×, 1.75× and 2.0×. Both controls stay synchronized. Change it while listening; your choice is remembered across launches and shared by all reading modes and voice previews. Exported audio retains its original speed.

SpeakFlow is a native C# / WPF text-to-speech app for Windows. It reads selected text, clipboard text or content entered in the reading studio. The desktop application runs as a normal Windows executable—no PowerShell process, script host or browser is used at runtime.

[简体中文说明](README.zh-CN.md)

## Download

Download release files from [GitHub Releases](https://github.com/wangpeng76/SpeakFlow/releases):

- `SpeakFlow-3.1.0-win-x64-setup.exe` — recommended installer.
- `SpeakFlow-3.1.0-win-x64-portable.zip` — portable edition.
- `SHA256SUMS.txt` — integrity hashes for both downloads.

Release binaries are currently unsigned. Windows SmartScreen may show an unknown-publisher warning; verify the SHA-256 hash before running a downloaded file.

## Features

- Read selected text, the clipboard or the built-in editor (up to 2,000 characters).
- SAPI and OneCore offline voices; 23 Edge online voices.
- Export WAV with local voices or MP3 with Edge voices.
- Resize/maximize the graphite-and-amber interface; keyboard focus and high-DPI layout.
- Minimize or close to tray. Double-click the tray icon to restore; exit from its menu.
- Quiet bottom-screen progress feedback when reading is started while the window is hidden.
- A second launch restores the existing instance.
- Custom global hotkeys, optional startup, and English / Simplified Chinese / Traditional Chinese / Japanese UI.
- Portable settings and audio folders, compatible with the previous JSON fields.

## Install or run portable

Use Windows 10 version 2004 or later, or Windows 11. The self-contained Windows x64 build needs no separate .NET installation:

```text
SpeakFlow-3.1.0-win-x64-setup.exe
SpeakFlow-3.1.0-win-x64-portable.zip
```

The per-user installer uses `%LocalAppData%\Programs\SpeakFlow`, needs no administrator permission, creates a Start menu shortcut and offers an optional desktop shortcut. The portable ZIP can be extracted anywhere writable. In both editions, config/cache/audio are created beside the app as needed. Single-file runtime components may extract to the system temporary directory.

The smaller development output at `build/app` requires the .NET 8 Desktop Runtime. Copy the whole development folder, not just its EXE.

## Build

Install the .NET 8 SDK for development. Windows PowerShell is used only for build scripts, never for running the app.

```powershell
# Incremental development build (no publishing)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Launcher.ps1

# Self-contained single EXE for Windows x64
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Launcher.ps1 -SelfContained

# Installer, portable ZIP and SHA-256 manifest (requires Inno Setup)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Package-Release.ps1 -Version 3.1.0
```

Development output stays at `build/app`; fixed SDK caches stay in `build/cache`, outside `src`. Only explicit self-contained or release commands publish full packages to `build/portable` or the ignored `dist/` directory. The first restore needs NuGet access for Windows SDK reference packages. Do not run `clean` or create timestamped full builds for ordinary edits.

Run offline development checks without making a portable package:

```powershell
$artifacts = Join-Path $PWD 'build\verification\current'
$test = Start-Process .\build\app\SpeakFlow.exe -ArgumentList "--self-test --artifacts-dir `"$artifacts`"" -WindowStyle Hidden -PassThru -Wait
$test.ExitCode
```

Test directories must be empty; existing evidence is preserved. Inspect cleanup candidates with `scripts/Get-BuildArtifactInventory.ps1`; see [build artifact governance](docs/build-artifacts.md). No script automatically deletes old outputs.

Run the automated checks before publishing:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-ReleasePackaging.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-InstallerPackaging.ps1
$artifacts = Join-Path $PWD 'build\verification\current'
$test = Start-Process .\build\portable\SpeakFlow.exe -ArgumentList "--self-test --artifacts-dir `"$artifacts`"" -WindowStyle Hidden -PassThru -Wait
$test.ExitCode
```

## Default shortcuts

| Action | Shortcut |
| --- | --- |
| Read selection | Ctrl+Alt+R |
| Read clipboard | Ctrl+Alt+C |
| Stop | Ctrl+Alt+S |
| Exit | Ctrl+Alt+Q |

Occupied shortcuts use the visible alternative shown on the Shortcuts page.

## Privacy

Local speech runs offline. Edge speech sends the current text to Microsoft and requires internet access, but does not require Edge to be installed. Ordinary playback uses a temporary local cache file and removes it after playback or application exit; only an explicit export keeps an audio file. SpeakFlow does not log spoken text or clipboard history. Selection reading temporarily copies text and conditionally restores the clipboard; unsupported clipboard formats cause a visible error before copying.

## Source layout

```text
src/SpeakFlow.App/            Native WPF app
src/SpeakFlow.App/Services/   Speech, configuration and Windows integration
src/Start-SpeakFlow.ps1       Legacy v2 reference, excluded from native builds
src/SpeakFlowLauncher.cs      Legacy launcher reference, excluded from native builds
scripts/                     Build and packaging tools
installer/                   Inno Setup definition and setup translations
assets/                      Brand asset embedded in the EXE
docs/                        Usage, development and implementation notes
```

See [usage](docs/usage.md), [development](docs/development.md), [release](docs/release.md) and [privacy](docs/privacy.md). MIT License; see [LICENSE](LICENSE).

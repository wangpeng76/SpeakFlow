# Development

## Requirements

Windows 10 2004+ / Windows 11, .NET 8 SDK. Target: net8.0-windows10.0.19041.0. Windows SDK reference assemblies restore from NuGet. Inno Setup 6 or 7 is required only for installer builds. No Node, Python, runtime PowerShell host or API key is required by the application.

## Native build

```powershell
dotnet build .\src\SpeakFlow.App\SpeakFlow.App.csproj -c Release
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Launcher.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Launcher.ps1 -SelfContained
```

build/app is a framework-dependent development output. build/portable is a Windows x64 self-contained single EXE. Scripts no longer select sibling app directories or delete old outputs.

## Automated checks

Run the executable with --self-test. It exits with code 0 on success and 1 on failure, writing results.json and synthetic fixtures beneath verification/<timestamp> beside the executable. --report <absolute-path> selects a report file. --online-test adds a fixed synthetic Edge request; ordinary self-tests are offline.

```powershell
$test = Start-Process .\build\portable\SpeakFlow.exe -ArgumentList '--self-test' -WindowStyle Hidden -PassThru -Wait
$test.ExitCode
```

Checks cover legacy JSON/defaults, malformed-file preservation, relative path moves and pointer precedence, hotkey validation/fallbacks, Edge frame parsing, SSML escaping and timestamp hashing, WPF theme/localization/minimum layout, local audio headers and cancellation. Local native speech tests need a normal interactive Windows user context; restricted sandboxes may deny SAPI or hide OneCore voices. Missing local engines are explicitly skipped.

Release packaging checks exercise real archive and installer generation:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-ReleasePackaging.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-InstallerPackaging.ps1
```

These tests use unique directories under `build/` and never overwrite an existing release.

## Desktop smoke checks

Launch EXE, read the synthetic introduction, export WAV/MP3, stop generation/playback, use voice filter/search and all pages. Check minimize/close-to-tray, tray restore, second-launch activation and explicit exit. Inspect process tree: SpeakFlow must not spawn powershell.exe. Check startup toggle only when authorized because it modifies the user startup shortcut.

## Architecture

App owns single-instance activation and application shutdown. MainWindow coordinates UI operations, quiet background progress and playback. SpeechService returns audio bytes and supports cancellation; EdgeSpeechClient implements the online protocol. SettingsStore preserves v2 fields and portable paths. WindowsIntegration owns hotkeys, foreground selection and startup shortcut behavior.

Legacy src/Start-SpeakFlow.ps1 and src/SpeakFlowLauncher.cs are reference only; the native csproj does not compile or package them.

## Runtime data

Do not commit configuration, audio, cache, build/bin/obj outputs, verification fixtures or generated binaries. Do not log selected text, clipboard text or speech requests. Tests use synthetic content.

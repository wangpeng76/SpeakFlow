# Development

## Requirements

Windows 10 2004+ / Windows 11, .NET 8 SDK. Target: net8.0-windows10.0.19041.0. Windows SDK reference assemblies restore from NuGet. Inno Setup 6 or 7 is required only for installer builds. No Node, Python, runtime PowerShell host or API key is required by the application.

## Native build

```powershell
# Daily incremental build
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Launcher.ps1
# Optional direct SDK build, using the same Release output
dotnet.exe build .\src\SpeakFlow.App\SpeakFlow.App.csproj -c Release
# Only when a complete portable deliverable is requested
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Launcher.ps1 -SelfContained
```

`build/app` is the fixed framework-dependent Release development output. SDK build/restore caches use `build/cache`, with separate Debug and RID pivots. `src` contains no new build output. The default script uses `build`, not `publish`, and reuses the generated icon until its source changes. `build/portable` is a Windows x64 self-contained single EXE, generated only on explicit request. Do not clean caches or produce new full packages for ordinary edits.

## Automated checks

Run the development executable with `--self-test --artifacts-dir <path>`. It exits with code 0 on success and 1 on failure, writing `results.json` and all synthetic fixtures into that directory. An explicit directory must be empty; non-empty directories and existing explicit reports are preserved and cause exit 1. `--report <path>` still selects the report file without changing the fixture directory. Without `--artifacts-dir`, the original `verification/<timestamp>` behavior beside the executable remains supported. `--online-test` adds fixed synthetic Edge requests; ordinary self-tests are offline.

```powershell
$artifacts = Join-Path $PWD 'build\verification\current'
$test = Start-Process .\build\app\SpeakFlow.exe -ArgumentList "--self-test --artifacts-dir `"$artifacts`"" -WindowStyle Hidden -PassThru -Wait
$test.ExitCode
```

Checks cover legacy JSON/defaults, malformed-file preservation, relative path moves and pointer precedence, hotkey validation/fallbacks, Edge frame parsing, SSML escaping and timestamp hashing, WPF theme/localization/minimum layout, local audio headers and cancellation. Local native speech tests need a normal interactive Windows user context; restricted sandboxes may deny SAPI or hide OneCore voices. Missing local engines are explicitly skipped.

Release packaging checks exercise real archive and installer generation:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-ReleasePackaging.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-InstallerPackaging.ps1
```

These manual release-only checks use fixed `build/verification/packaging/portable` and `installer` directories, and refuse non-empty outputs before invoking packaging. They do not rebuild the portable EXE, overwrite a release, or belong in the daily incremental loop.

See [build artifact governance](build-artifacts.md) for read-only inventory, evidence retention and exact-path cleanup confirmation. Runtime configuration, exported audio and runtime caches are not disposable build caches.

## Desktop smoke checks

Launch EXE, read the synthetic introduction, export WAV/MP3, stop generation/playback, use voice filter/search and all pages. Check minimize/close-to-tray, tray restore, second-launch activation and explicit exit. Inspect process tree: SpeakFlow must not spawn powershell.exe. Check startup toggle only when authorized because it modifies the user startup shortcut.

## Architecture

App owns single-instance activation and application shutdown. MainWindow coordinates UI operations, quiet background progress and playback. SpeechService returns audio bytes and supports cancellation; EdgeSpeechClient implements the online protocol. SettingsStore preserves v2 fields and portable paths. WindowsIntegration owns hotkeys, foreground selection and startup shortcut behavior.

Legacy src/Start-SpeakFlow.ps1 and src/SpeakFlowLauncher.cs are reference only; the native csproj does not compile or package them.

## Runtime data

Do not commit configuration, audio, cache, build/bin/obj outputs, verification fixtures or generated binaries. Do not log selected text, clipboard text or speech requests. Tests use synthetic content.

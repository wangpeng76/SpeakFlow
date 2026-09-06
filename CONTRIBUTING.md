# Contributing

## Development Environment

- Windows 10 2004+ / Windows 11
- .NET 8 SDK for the native WPF application
- Windows PowerShell 5.1 for build/packaging scripts only
- Inno Setup 6 or 7 when building the Windows installer

This project intentionally avoids Node.js, Python, AutoHotkey, and paid TTS SDK dependencies.

## Local Checks

Run commands from the repository root.

Run these before submitting changes:

```powershell
$files = @(
  ".\src\Start-SpeakFlow.ps1",
  ".\scripts\Install-Startup.ps1",
  ".\scripts\Uninstall-Startup.ps1",
  ".\scripts\Build-Launcher.ps1",
  ".\scripts\Package-Release.ps1",
  ".\scripts\Test-ReleasePackaging.ps1",
  ".\scripts\Test-InstallerPackaging.ps1"
)

foreach ($file in $files) {
  $tokens = $null
  $errors = $null
  [System.Management.Automation.Language.Parser]::ParseFile((Resolve-Path $file), [ref]$tokens, [ref]$errors) | Out-Null
  if ($errors.Count) {
    throw "$file parse failed: $($errors[0].Message)"
  }
}
```

Build the native app (legacy PowerShell app files are reference only):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Launcher.ps1
```

Smoke test startup:

```powershell
.\build\app\SpeakFlow.exe --minimized
```

Then exit the tray tool from the tray menu.

Run the native app's `--self-test` checks before submitting code changes; see
[development.md](docs/development.md) for reports, local speech permissions and optional online testing.

Build and test the local release artifacts:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-ReleasePackaging.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-InstallerPackaging.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Package-Release.ps1 -Version 3.0.0
```

Generated `build/` and `dist/` content must not be committed. Attach the installer, portable ZIP and `SHA256SUMS.txt` to a GitHub Release instead.

## Contribution Scope

Good changes include:

- fixing hotkey registration or selected-text copying behavior;
- improving Windows voice enumeration;
- improving UI stability;
- improving documentation and release packaging.

Avoid changes that:

- require users to provide API keys by default;
- store sensitive text, tokens, or clipboard history;
- modify target application internals;
- add large model files or generated binaries to the source repository.

## Privacy Rule

Do not log selected text, clipboard text, generated speech content, API tokens, cookies, or private user configuration.

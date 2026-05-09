# Contributing

## Development Environment

- Windows 10/11
- Windows PowerShell 5.1
- .NET Framework available through Windows PowerShell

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
  ".\scripts\Package-Release.ps1"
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

Build the launcher:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Launcher.ps1
```

Smoke test startup:

```powershell
.\build\app\SpeakFlow.exe --minimized
```

Then exit the tray tool from the tray menu.

Build the green release package:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Package-Release.ps1
```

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

# Development

## Requirements

- Windows 10/11
- Windows PowerShell 5.1
- .NET Framework available through Windows PowerShell

No Node.js, Python, AutoHotkey, paid TTS SDK, or OpenAI API key is required.

## Parse Check

Run from the repository root:

```powershell
$failed = @()
Get-ChildItem -Recurse -Filter *.ps1 | ForEach-Object {
  $tokens = $null
  $errors = $null
  [System.Management.Automation.Language.Parser]::ParseFile($_.FullName, [ref]$tokens, [ref]$errors) | Out-Null
  if ($errors.Count) {
    $failed += [pscustomobject]@{ File = $_.FullName; Error = $errors[0].Message }
  }
}
if ($failed.Count) {
  $failed | Format-List
  exit 1
}
"All PowerShell scripts parsed successfully."
```

## Build

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Launcher.ps1
```

The script compiles `src\SpeakFlowLauncher.cs`, copies `src\Start-SpeakFlow.ps1`, and copies runtime assets.

## Runtime State

Do not commit runtime state:

- `config.json`
- `config-location.json`
- `audio`
- `cache`
- generated `*.mp3` or `*.wav`
- generated `*.exe`

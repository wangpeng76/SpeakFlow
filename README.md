# SpeakFlow

SpeakFlow is a Windows tray text-to-speech utility for reading selected text, clipboard text, and typed text. It can also export typed text to an audio file, which makes it useful for daily reading and lightweight narration workflows.

[简体中文说明](README.zh-CN.md)

## Features

- Read selected text from any Windows application.
- Read the current clipboard text.
- Read text typed in the built-in text box, up to 2000 characters.
- Start with a short default intro text so new users can test reading immediately.
- Export typed text to audio.
- Switch between local Windows voices and Edge online neural voices.
- Customize global hotkeys.
- Choose the UI language: English, Simplified Chinese, or Traditional Chinese.
- Keep settings, cache, and exported audio in a portable app folder by default.

## Default Hotkeys

```text
Ctrl+Alt+R  Read selected text
Ctrl+Alt+C  Read clipboard
Ctrl+Alt+S  Stop reading
Ctrl+Alt+Q  Quit
```

## Voice Engines

- Windows SAPI Desktop voices, such as `Microsoft Huihui Desktop`.
- Windows OneCore voices, such as `Microsoft Yaoyao` or `Microsoft Kangkang`.
- Edge online neural voices, such as `Microsoft Xiaoxiao Neural` and `Microsoft Yunxi Neural`.

Edge online TTS does not require Microsoft Edge to be installed. It does require network access to Microsoft online speech services, and availability may depend on the user's region, firewall, proxy, or organization network policy. If Edge online TTS is unavailable, local Windows voices can still be used offline.

Export format:

- Edge online TTS voices export MP3.
- Windows local voices export WAV.

## Repository Layout

```text
src/                 PowerShell WinForms app and C# launcher source
scripts/             Build, package, startup, and optional install scripts
assets/              Runtime assets such as the app logo
docs/                Public project documentation
config.example.json  Safe sample configuration
```

The HTML GUI prototype and internal planning notes are intentionally excluded from this public repository because they are not implemented product documentation.

## Build

Requirements:

- Windows 10/11
- Windows PowerShell 5.1
- .NET Framework available through Windows PowerShell

Build the launcher:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Launcher.ps1
```

Build output:

- In this local workspace: `..\app\SpeakFlow.exe`
- In a standalone clone: `.\build\app\SpeakFlow.exe`

Run from source:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File .\src\Start-SpeakFlow.ps1
```

## Package

Generate a portable release folder:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Package-Release.ps1 -Version 2.0
```

Release output:

```text
dist\SpeakFlow-2.0\
```

## Privacy

- Local Windows voices process text on the local machine.
- Edge online TTS requires internet access and sends the text being read or exported to Microsoft online speech services. It does not require Microsoft Edge to be installed.
- Edge online TTS may be unavailable on networks that block Microsoft speech services; use local Windows voices as the offline fallback.
- SpeakFlow does not modify target applications, inject pages, read chat history, or store clipboard history.
- Exported audio is saved only to the path selected by the user.

See [docs/privacy.md](docs/privacy.md) and [SECURITY.md](SECURITY.md) for more detail.

## Documentation

- [Usage](docs/usage.md)
- [Development](docs/development.md)
- [Release](docs/release.md)
- [Privacy](docs/privacy.md)

## License

MIT License. See [LICENSE](LICENSE).

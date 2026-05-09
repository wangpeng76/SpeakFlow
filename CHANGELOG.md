# Changelog

## 2.0.0 - 2026-05-08

- Renamed the product to SpeakFlow for general read-aloud, clipboard reading, textbox reading, and creator-oriented text-to-audio workflows.
- Added a modern dark WinForms control panel with left-side icon navigation.
- Organized the local workspace into `app`, `github-repo`, and `private-docs`.
- Excluded the unfinished HTML GUI prototype from the public repository.
- Added textbox read-aloud with a 2000-character limit.
- Added a default intro text for the read-aloud text box and a compact clear button.
- Added text-to-audio export from the textbox.
- Added UI language switching with English, Simplified Chinese, and Traditional Chinese.
- Fixed the language selector so changes are saved and the control panel refreshes after switching languages.
- Added MP3 export for Edge online TTS voices and WAV export for Windows local voices.
- Changed v2.0 back to portable-first paths: runtime configuration defaults to the program directory `config.json`.
- Changed speech cache to the program directory `cache`.
- Changed default audio export directory to the program directory `audio`.
- Added GUI path settings for custom configuration file path and audio export directory.
- Kept `dist` as a release-only generated folder; development builds output to a local app folder.
- Added lightweight per-user install and uninstall scripts.
- Updated release packaging to include install scripts and GUI logo assets.
- Split the project into `v1.0` and `v2.0` directories; v1.0 is preserved as the initial version archive.

## 0.1.0 - 2026-05-07

- Added a Windows tray read-aloud tool for selected text and clipboard text.
- Added customizable global hotkeys for read selected text, read clipboard, stop, and quit.
- Added a WinForms control panel and tray menu.
- Added SAPI and Windows OneCore local voice support.
- Added optional Microsoft Edge online neural voices.
- Added stop, quit, startup install, and startup uninstall commands.
- Added a small green launcher, now built as `SpeakFlow.exe`.
- Added GUI size and position repair for high-DPI / mixed playback edge cases.
- Added privacy notes for local Windows voices and Edge online voices.
- Organized the source tree into `src/`, `scripts/`, and `docs/`, while keeping release packages flat for end users.
- Added `Package-Release.ps1` for generating a green release folder.

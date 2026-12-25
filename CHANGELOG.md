# Changelog

## 3.1.2 - 2026-12-25 (preview)

- Voice library: independent category filtering next to search.
- Consistent compact form controls, simplified third-party connection heading and refreshed graphite/amber icon.
- Existing online, system and private-network third-party model workflows remain available.

## 3.1.1 - 2026-12-25 (preview)

- Fixed authenticated private LAN and Tailscale connections for HelloModel TTS; no changes to HelloModel access settings.
- Unified model voices under Third-party models; connection details stay in Settings.
- Refreshed the SpeakFlow app and tray logo.
- Verified the actual Tailscale hostname, tailnet IPv4 and loopback endpoint on the serving PC, using a temporary inference key. Cross-PC office playback awaits user trial.

## 3.1.0 - 2026-12-25 (preview)

- Added HelloModel loopback-only local TTS, dynamic model and voice discovery, and session-only API authentication.
- Preserved Edge, SAPI, OneCore, clipboard/selection reading, playback speed and WAV export.
- Verified Qwen3-TTS-12Hz-1.7B-Base Q8_0 with its audio projection: five voices, Chinese/English generation and desktop export. 18 checks passed; subjective listening and clean-profile installation still pending.
- Standalone SpeakFlow preview; no changes to the HelloModel application center.

## 3.0.0 - 2026-09-06

- Separated fixed incremental SDK caches from source, made development builds non-publishing, and added protected fixed test directories and a read-only legacy-artifact inventory (2026-10-13).
- Fixed Edge online speech HTTP 403 failures by using the current synthesis endpoint and its client-key parameter; added bounded, cancellable retries for HTTP 429 rate limiting (2026-10-13).
- Replaced the PowerShell launcher runtime with a C# / WPF Windows app.
- Added a resizable graphite/amber studio, voice search, four-language UI and persistent playback controls.
- Added persistent 0.75×–2.0× playback speed controls shared by textbox, selected-text, clipboard and voice-preview playback; exported audio remains at its original speed.
- Added synchronized playback-speed choices to the tray menu and a compact single-row status, progress and command bar.
- Minimize and close to tray; second launch restores the existing instance; explicit exit releases native resources.
- Added quiet, non-activating bottom-screen progress feedback for hidden-window reading.
- Ported SAPI, OneCore and all 23 Edge voices with asynchronous synthesis and cancellation.
- Kept legacy configuration fields, portable paths, global hotkeys and WAV/MP3 export.
- Added deterministic configuration/protocol tests, local audio and cancellation checks, and WPF theme/render checks.
- Added a self-contained Windows x64 single-EXE build; build/package scripts preserve existing outputs and keep generated artifacts under ignored build directories.
- Added a non-admin per-user installer, portable ZIP release, bilingual setup UI and SHA-256 manifest.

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

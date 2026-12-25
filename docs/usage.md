# Usage

## Start SpeakFlow

For a normal installation, run `SpeakFlow-3.0.0-win-x64-setup.exe`. It installs for the current user without administrator permission and creates a Start menu shortcut. Alternatively, extract the portable ZIP and run:

```text
SpeakFlow.exe
```

The native app stays in the Windows system tray. Closing or minimizing the window hides it but does not quit. Double-click the tray icon or launch the EXE again to restore the existing instance. Use Exit in the tray menu or Ctrl+Alt+Q to quit. No PowerShell process is needed.

When reading is started by a hotkey or tray action while the window is hidden, SpeakFlow displays a quiet progress panel near the bottom of the current screen. It does not take keyboard focus or appear in the taskbar, and disappears when playback begins, is stopped or finishes.

## Read Text

- Select text in another app and press `Ctrl+Alt+R`.
- Press `Ctrl+Alt+C` to read the current clipboard text.
- Type text in the SpeakFlow text box and use the text-box read button.
- Press `Ctrl+Alt+S` to stop reading.

Hotkeys can be changed in the control panel.

### Playback speed

Use **Playback speed** in the bottom bar on any page: 0.75×, 1.0× (default), 1.25×, 1.5×, 1.75× or 2.0×. Changes take effect during playback without restarting the text. Changes made while speech is being prepared apply when playback begins.

The same six choices are available under **Playback speed** in the system tray's right-click menu. The current speed is checked, and changing it from either the window or tray immediately updates the other control.

The choice is saved for the next launch and applies to typed text, selections, clipboard reading and voice previews, including reading from the tray or shortcuts. If saving fails, the speed still applies for this session and a message explains the failure. Exported WAV/MP3 files retain their original speed. Playback speed does not guarantee unchanged pitch.

The text box starts with a short default intro text on each app launch so new users can test reading immediately. The clear button only clears the text for the current running session; restarting SpeakFlow restores the default intro.

## Export Audio

Use the text box to enter content, select a voice, then export audio.

- Edge online TTS exports MP3.
- Windows local voices export WAV.

Edge online TTS does not require Microsoft Edge to be installed, but it does require access to Microsoft online speech services. If the user's network blocks those services, switch to a local Windows voice for offline reading and WAV export.

The default export folder is `audio` under the app folder. You can change it in settings.

Normal playback is not an export operation. SpeakFlow briefly caches the returned audio so the Windows media player can play it, then removes that cache after playback or application exit.

## Language

The UI currently supports:

- English
- Simplified Chinese
- Traditional Chinese
- Japanese

The selected language is saved in `config.json`.

## Playback verification (development)

Run the development executable at `build/app/SpeakFlow.exe` with `--self-test --playback-test --artifacts-dir <empty-directory>` to add audible playback checks using fixed synthetic local speech. Adding `--online-test` also generates and checks fixed Edge MP3 samples. These switches test live speed changes with actual audio-session output, retained position, reopening, errors, stopping, shutdown and original-speed export; normal `--self-test` does not play audio. Use `build/verification/current` for development results, rendered layouts and audio fixtures. A non-empty explicit directory is never overwritten. Without `--artifacts-dir`, the original timestamped `verification/` directory beside the executable remains supported.

## HelloModel local AI voices

1. Load a supported TTS model in HelloModel (for example Qwen3-TTS-12Hz-1.7B-Base with both GGUF files).
2. In SpeakFlow Settings, open the HelloModel local-model section. The default endpoint is http://127.0.0.1:8080/v1; use the actual loopback port displayed by HelloModel if different. Leave Model ID blank to discover loaded TTS models.
3. If the local API requires a key, enter an inference key from HelloModel. SpeakFlow keeps this key only for the current process; it is not saved in configuration. Do not disable authentication just to connect.
4. Save and refresh voices, then select the HelloModel filter in the reading studio. Local voice choices include the model name. Preview, read selection, read clipboard, playback speed and WAV export use the existing workflow. Reload the model and refresh after a model change.

Loopback, private LAN IPs and Tailscale .ts.net addresses are supported; non-loopback connections require an inference key. Public destinations and redirects are blocked. Text goes only to the selected HelloModel endpoint, not to an automatic online fallback. Prefer HTTPS when available; plain HTTP on LAN should only be used within a trusted network. Select Third-party models in the reading studio. Model loading and voice-reference assets remain managed by HelloModel.
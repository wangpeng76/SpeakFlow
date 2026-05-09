# Usage

## Start SpeakFlow

After building or downloading a release package, run:

```text
SpeakFlow.exe
```

The app stays in the Windows system tray. Closing the control panel hides the window but does not quit the tray app.

## Read Text

- Select text in another app and press `Ctrl+Alt+R`.
- Press `Ctrl+Alt+C` to read the current clipboard text.
- Type text in the SpeakFlow text box and use the text-box read button.
- Press `Ctrl+Alt+S` to stop reading.

Hotkeys can be changed in the control panel.

The text box starts with a short default intro text on each app launch so new users can test reading immediately. The clear button only clears the text for the current running session; restarting SpeakFlow restores the default intro.

## Export Audio

Use the text box to enter content, select a voice, then export audio.

- Edge online TTS exports MP3.
- Windows local voices export WAV.

Edge online TTS does not require Microsoft Edge to be installed, but it does require access to Microsoft online speech services. If the user's network blocks those services, switch to a local Windows voice for offline reading and WAV export.

The default export folder is `audio` under the app folder. You can change it in settings.

## Language

The UI currently supports:

- English
- Simplified Chinese
- Traditional Chinese

The selected language is saved in `config.json`.

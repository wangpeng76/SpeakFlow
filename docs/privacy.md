# Privacy

SpeakFlow reads only the text the user explicitly asks it to read or export.

## Local Windows Voices

When using local Windows voices, text is processed on the local machine by Windows speech components.

## Edge Online TTS

When using an Edge online TTS voice, the selected text, clipboard text, or text-box content is sent to Microsoft online speech services to generate speech audio.

This mode is optional. It does not require Microsoft Edge to be installed and does not require an OpenAI API key.

Edge online TTS requires network access to Microsoft online speech services. It may be unavailable if the user's region, firewall, proxy, school network, or organization network policy blocks those services. Local Windows voices remain available as the offline fallback.

## Local Files

Normal playback uses a temporary file under the app's `cache` directory because the Windows media player opens audio by file URI. Edge voices return MP3 data and local voices return WAV data. SpeakFlow removes the active cache file after playback, cancellation or application exit. These temporary files are not exports.

Audio is kept permanently only when the user chooses Export Audio and confirms a save location. Configuration is stored in `config.json` by default; `config-location.json` may be created when a custom configuration path is selected.

## What SpeakFlow Does Not Do

SpeakFlow does not:

- modify target applications
- inject code into pages
- read chat history
- store clipboard history
- log selected text
- upload exported audio by itself

Exported audio is saved only to the local path selected by the user.

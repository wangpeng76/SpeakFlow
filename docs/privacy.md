# Privacy

SpeakFlow reads only the text the user explicitly asks it to read or export.

## Local Windows Voices

When using local Windows voices, text is processed on the local machine by Windows speech components.

## Edge Online TTS

When using an Edge online TTS voice, the selected text, clipboard text, or text-box content is sent to Microsoft online speech services to generate speech audio.

This mode is optional. It does not require Microsoft Edge to be installed and does not require an OpenAI API key.

Edge online TTS requires network access to Microsoft online speech services. It may be unavailable if the user's region, firewall, proxy, school network, or organization network policy blocks those services. Local Windows voices remain available as the offline fallback.

## What SpeakFlow Does Not Do

SpeakFlow does not:

- modify target applications
- inject code into pages
- read chat history
- store clipboard history
- log selected text
- upload exported audio by itself

Exported audio is saved only to the local path selected by the user.

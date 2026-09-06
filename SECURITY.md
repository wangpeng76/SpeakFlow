# Security Policy

## Supported Version

Only the latest source version is maintained.

## Reporting a Vulnerability

Please use GitHub Security Advisories when available, or open an issue with a minimal reproduction.

Do not include private clipboard text, selected text from other applications, API keys, cookies, access tokens, or other secrets in public issues.

## Privacy Boundary

By default, local Windows voices do not send text to external services.

When an Edge online TTS voice is selected, the text to be read is sent to Microsoft online speech services to generate audio. This mode is optional and does not require an OpenAI API key.

Text-to-audio export writes only to the file path selected by the user. By default, exported audio is stored under the program directory `audio`.

Temporary speech cache files are stored under the program directory `cache` and can be deleted safely when the tool is closed.

Normal playback removes its active temporary cache after playback, cancellation or application exit. A crash or forced process termination may leave a stale cache file; SpeakFlow never treats cache files as exported audio.

Private user configuration is stored under the program directory `config.json` by default. If the user customizes the configuration path, the program directory may also contain `config-location.json`, which stores only the selected configuration file path.

The source repository should not store clipboard history, exported user audio, temporary Edge response audio, or private user configuration.

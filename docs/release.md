# Release

## Portable Package

Generate a portable release folder:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Package-Release.ps1 -Version 2.0
```

The generated package is placed under:

```text
dist\
```

Attach the generated package to GitHub Releases instead of committing binaries to the source branch.

## Source Branch

The source branch should include:

- source files under `src`
- scripts under `scripts`
- public documentation
- `assets`
- `config.example.json`
- license, changelog, security policy, and contribution guide

The source branch should not include:

- `SpeakFlow.exe`
- `config.json`
- `config-location.json`
- `audio`
- `cache`
- generated speech files
- private prototypes or planning notes

## Prototype Policy

The HTML GUI prototype is not included in the public repository because it describes a visual direction that is not fully implemented. Keep prototype files in private planning storage until they match shipped behavior.

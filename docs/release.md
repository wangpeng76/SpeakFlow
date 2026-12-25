# Release

## Local release package

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Package-Release.ps1 -Version 3.1.2
```

Requires the .NET 8 SDK and Inno Setup 6 or 7. The script builds the self-contained Windows x64 executable and creates:

- `dist/SpeakFlow-3.1.2-win-x64-setup.exe`: per-user installer with English and Simplified Chinese UI.
- `dist/SpeakFlow-3.1.2-win-x64-portable.zip`: portable app and public documentation.
- `dist/SHA256SUMS.txt`: SHA-256 hashes for both distributable files.

The installer uses `%LocalAppData%\Programs\SpeakFlow`, requests no elevation, creates a Start menu shortcut and leaves the desktop shortcut optional. The uninstaller removes installed program files and shortcuts; settings, cache or audio created later are not deliberately deleted. Existing release outputs are preserved instead of overwritten. No private config.json, cache, exported speech or legacy PowerShell runtime is packaged.

The executable can run alone on Windows 10 2004+ or Windows 11 without a separately installed .NET runtime. Runtime native libraries may extract to the system temporary directory. App configuration and audio remain beside the EXE by default.

Before sharing, run `scripts/Test-ReleasePackaging.ps1`, `scripts/Test-InstallerPackaging.ps1` and `--self-test` on the portable EXE. Verify desktop/tray operations on a clean Windows user profile. Online smoke testing is opt-in with `--online-test`. Check code signing/SmartScreen behavior on the receiving machine; a local build is not signed.

Packaging is an explicit delivery step, not a daily development build. Packaging tests use fixed `build/verification/packaging/portable` and `installer` directories and refuse non-empty outputs; preserve evidence and obtain exact-path cleanup confirmation before reusing them. Both tests use the already-built `build/portable/SpeakFlow.exe`, so first ensure it is the intended release build. No cleanup occurs automatically.

Generating a local package does not upload or publish it. GitHub release publication requires separate authorization. Generated files remain excluded from the source branch.

## GitHub release checklist

1. Confirm the version in `src/SpeakFlow.App/SpeakFlow.App.csproj`, `CHANGELOG.md` and the packaging command matches.
2. Run both packaging tests and the final executable self-test.
3. Build a fresh release with `Package-Release.ps1`.
4. Compare both generated files against `dist/SHA256SUMS.txt`.
5. Test install, launch, tray behavior, update and uninstall on a clean Windows 10/11 user profile.
6. Create the Git tag and GitHub Release only after the source changes are reviewed and committed.
7. Upload the installer, portable ZIP and `SHA256SUMS.txt` as release assets; do not commit `build/` or `dist/`.

The current local installer is unsigned. For broad public distribution, sign the application and installer with an appropriate Windows code-signing certificate before creating the checksums. Rebuild or signing changes the file hashes, so `SHA256SUMS.txt` must always be generated last.

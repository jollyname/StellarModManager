# Changelog

## 2.6.2

### MelonLoader detection (the "MelonLoader is not installed" bug)

- **MelonLoader 0.7.4 is detected again.** MelonLoader 0.7.4 (released 2026-12-19) changed its loader DLL from
  `version.dll` to `winhttp.dll`. StellarModManager 2.6.0 only looked for `version.dll`, so it reported every 0.7.4
  install as missing, including the one its own automatic installer had just made. 2.6.1 added `winhttp.dll` to the
  check; 2.6.2 replaces the fixed file name with a check that accepts every loader name MelonLoader supports.
- **Existing MelonLoader installs are recognized as they are.** Detection reads the installed version from
  `MelonLoader/net35/MelonLoader.dll` (or the other locations MelonLoader's own installer uses) and accepts any
  supported loader DLL, so installs made by MelonLoader's installer or by hand work without reinstalling.
- **Detection says what is wrong instead of only "not installed".** The setup page now tells apart: installed (with
  version and loader DLL), not installed, incomplete or damaged (listing the missing files), game folder missing,
  game not found in the folder, access denied, and detection errors.
- **Antivirus removals are explained.** Windows Security currently flags MelonLoader 0.7.4's `winhttp.dll`
  (`Trojan:Win32/Posilod.CA!cl`) and quarantines it, which leaves the MelonLoader folder without its loader DLL. The
  manager now reports this case and points to the antivirus protection history.
- **Status is checked again when it can change**: a new *Check again* button, when the window regains focus, before
  launching the game (instead of starting it unmodded without saying so), and after installing.
- The loader DLL is never opened during detection, because opening it can make antivirus software scan and
  quarantine it.
- A newer MelonLoader release is mentioned on the setup page, but never installed without the user asking.

### Automatic MelonLoader installation

- The download is checked against the size and SHA-256 digest GitHub publishes for the release asset.
- The archive is extracted to a staging folder and checked before the game folder is touched.
- Like MelonLoader's own installer, the previous loader files (the `MelonLoader` folder, an older `version.dll`,
  `winmm.dll` or `winhttp.dll` proxy and `dobby.dll`) are removed first, so an upgrade from 0.7.3 does not leave two
  loader DLLs behind. A Microsoft-signed system DLL with one of those names is left alone. `Mods`, `Plugins`,
  `UserData` and `UserLibs` are never touched.
- If anything fails, the previous files are put back.
- Success is reported only after the game folder itself passes detection with the expected version.
- Clear messages for GitHub rate limits, missing assets, incomplete or altered downloads, and files blocked by
  antivirus software.
- The setup button reads *Repair* when an install is incomplete.
- Arm64 games get MelonLoader's Arm64 build.

### Other fixes

- **The game's own MelonLoader console setting is kept.** On first start the manager used to overwrite
  `UserData/Loader.cfg` with its default `hide_console = true`. It now adopts the value already in `Loader.cfg` and
  only writes the file when it has no such setting or when you change the option in Settings.
- **Damaged settings files no longer stop the app from starting.** A corrupt `settings.json` or `appsettings.json`
  is kept as `.corrupt` and defaults are used. Settings are written atomically.
- **Picking a folder inside or above the game folder works**: choosing `Mods`, `StellarDrive_Data` or the
  `steamapps\common` folder that holds the game finds the game folder.
- **macOS: the Steam launch option names the installed loader DLL** (`winhttp=n,b` for MelonLoader 0.7.4) instead of
  always `version=n,b`, which no longer loads MelonLoader 0.7.4 under Wine.
- **App updates:** a failed update download no longer leaves the update panel stuck in its downloading state, and a
  release without a Setup.exe gives an error instead of a crash. Failed update checks are logged instead of being
  silently dropped.
- The language switch now also updates the MelonLoader status text.
- Release builds no longer include about 110 MB of SkiaSharp/HarfBuzzSharp debug symbols (`.pdb`).
- A diagnostic log is written to `%LOCALAPPDATA%\StellarModManager\manager.log`.

### Development

- Added an automated test project (`StellarModManager.Tests`) and a CI workflow that builds and runs the tests.
- The release workflow runs the tests before packaging and publishes `SHA256SUMS.txt` with the release.

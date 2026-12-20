# Stellar Mod Manager

[![Website](https://img.shields.io/badge/Website-jollyname.dev-blueviolet)](https://jollyname.dev/)
[![Steam](https://img.shields.io/badge/Steam-StellarDrive-1b2838?logo=steam&logoColor=white)](https://store.steampowered.com/app/4183270/StellarDrive/)

A mod manager for the game **[StellarDrive](https://store.steampowered.com/app/4183270/StellarDrive/)**.

Stellar Mod Manager makes it easier to install, update, and manage mods for StellarDrive. It can automatically install MelonLoader if needed and provides a simple interface for managing your mods.

## Features

- Automatic MelonLoader installation
- Browse available mods
- Install and manage installed mods
- Simple setup process
- Built for StellarDrive

## Getting Started

1. Download the latest release.
2. Launch Stellar Mod Manager.
3. Select your StellarDrive installation folder when prompted.
4. If MelonLoader is not installed, the manager can install it automatically.
5. Use Browse, Library and Updates in the sidebar to manage your mods.

**Already have MelonLoader and mods?** Select your game folder and the manager uses your install as it is: it reads
your MelonLoader version, lists the mods already in `Mods` and `Plugins` as *External*, and keeps your
`UserData\Loader.cfg` settings. Nothing is reinstalled.

If the setup page says MelonLoader is incomplete or a file is missing, see
[MelonLoader detection and troubleshooting](docs/MELONLOADER.md). In particular, Windows Security currently
quarantines MelonLoader 0.7.4's `winhttp.dll`.

### Requirements

- Windows 10 or 11 (x64), or macOS on Apple Silicon. The installer and the portable build include the .NET runtime.
- StellarDrive or StellarDrive Demo. The installer installs per user by default and does not need administrator rights.

## Submitting Your Mods

Want to make your mod available to other StellarDrive players? Your mod has to be **open source** and hosted in a public GitHub repository, with an open source license file (for example MIT) in the root.

1. Publish a GitHub release tagged v plus your version (for version 1.0.0, the tag is v1.0.0). Attach your mod .dll.
2. Visit the [Mod Submission page](https://jollyname.dev/submissions), log into your Github and Steam accounts and create a new submission. Submissions are manually checked and reviewed before they appear in the manager.

## Download

You can find releases in the GitHub Releases section. Each release has a Windows installer (`_Setup.exe`), a portable
Windows build (`_Portable.zip`), an Apple Silicon build (`_osx-arm64.zip`) and `SHA256SUMS.txt` with their checksums.
Uninstalling removes only the manager; your game, MelonLoader and mods are not touched.

## Building

You need the .NET SDK named in `global.json` (11.0.100 or a newer 11.0 feature band) and the .NET 10 runtime.

```
dotnet build StellarModManager.csproj
dotnet test StellarModManager.Tests/StellarModManager.Tests.csproj
dotnet publish StellarModManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o App
```

The Windows installer is built from `App` with [Inno Setup 6](https://jrsoftware.org/isinfo.php):
`ISCC.exe /DMyAppVersion=2.6.2 StellarModManager.iss`. Releases are built by the *Release* workflow in GitHub
Actions; see [CHANGELOG.md](CHANGELOG.md) for what changed.

## Windows SmartScreen Warning

Windows may display a warning because the application is not code-signed.

This project is open source, and the complete source code is available in this repository. You can inspect the code or build the application yourself if you prefer.

## Reporting Issues

If you find a bug or have a suggestion, open an issue on GitHub. For MelonLoader problems, attach
`%LOCALAPPDATA%\StellarModManager\manager.log`.

## License

This project is licensed under the MIT License.

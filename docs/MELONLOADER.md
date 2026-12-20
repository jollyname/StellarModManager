# MelonLoader detection and troubleshooting

StellarModManager needs [MelonLoader](https://github.com/LavaGang/MelonLoader) in your StellarDrive folder. If you
already have a working MelonLoader install, the manager uses it as it is. You do not need to reinstall anything.

## Finding the game

On the setup page the manager lists StellarDrive installs it finds through Steam: the Steam folder from the
registry, every library in `steamapps\libraryfolders.vdf`, and the `appmanifest` of StellarDrive (app 4183270) or
StellarDrive Demo (app 4689730). You can also choose a folder yourself. Choosing a folder inside the game folder
(such as `Mods`) or the `steamapps\common` folder that holds it also works.

The game folder is the one that contains `StellarDrive.exe`.

## What counts as "MelonLoader installed"

A MelonLoader install is a `MelonLoader` folder plus a small loader DLL beside `StellarDrive.exe`. The manager checks:

| What | Where |
|---|---|
| MelonLoader's core, and its version | `MelonLoader\net35\MelonLoader.dll` (older layouts: `net6\`, `MelonLoader.dll`, `MelonLoader.ModHandler.dll`) |
| The Mono support module (Mono games such as StellarDrive) | `MelonLoader\Dependencies\SupportModules\Mono.dll` |
| A loader DLL | `winhttp.dll` (MelonLoader 0.7.4 and newer), `version.dll` (older versions), or any other name MelonLoader supports: `winmm`, `d3d8`, `d3d9`, `d3d10`, `d3d11`, `d3d12`, `ddraw`, `dinput`, `dinput8`, `dsound`, `msacm32` |

The setup page shows one of these:

| Status | Meaning |
|---|---|
| MelonLoader *x.y.z* is installed (loader: *file*) | Everything is in place. |
| MelonLoader is not installed | There is no `MelonLoader` folder. |
| MelonLoader is incomplete or damaged | Some files are missing; the page lists them. |
| The selected game folder does not exist | The saved folder was moved or deleted. |
| Game executable not found | The folder has no `StellarDrive.exe`. |
| The game folder cannot be read | Windows denied access to the folder. |

The status is checked when you select a folder, when you press **Check again**, when the manager window regains
focus, after installing, and before launching the game.

## "Missing: winhttp.dll" — antivirus removed MelonLoader's loader

If the `MelonLoader` folder is there but the loader DLL is not, antivirus software has most likely removed it. In
December 2026 Windows Security reports MelonLoader 0.7.4's `winhttp.dll` as `Trojan:Win32/Posilod.CA!cl` (a
cloud-based detection) and quarantines it, often the first time the game loads it.

1. Open **Windows Security → Virus & threat protection → Protection history**.
2. Find the entry for `winhttp.dll` in your StellarDrive folder.
3. If you trust the file (MelonLoader's official release from
   [github.com/LavaGang/MelonLoader](https://github.com/LavaGang/MelonLoader/releases)), choose **Actions → Restore**
   (and **Allow on device** if offered). This needs administrator rights.
4. Press **Check again** in the manager.

Whether to allow the file is your decision. The manager cannot install MelonLoader while the file is blocked; it
reports that the antivirus blocked it and leaves your game folder as it was.

## Automatic installation

**Install MelonLoader Automatically** (or **Repair** for an incomplete install):

1. Reads `StellarDrive.exe` to pick the x64, x86 or Arm64 build.
2. Downloads the latest release from MelonLoader's GitHub releases and checks its size and SHA-256 digest.
3. Extracts it to a temporary folder and checks it there.
4. Removes the previous loader files the same way MelonLoader's own installer does: the `MelonLoader` folder and old
   `version.dll`/`winmm.dll`/`winhttp.dll` loaders. `Mods`, `Plugins`, `UserData` (your settings) and `UserLibs` are
   kept.
5. Copies the new files and checks the game folder again. If anything fails, the previous files are put back.

The manager never installs or updates MelonLoader by itself. Close the game before installing.

## Diagnostic log

`%LOCALAPPDATA%\StellarModManager\manager.log` records each detection result and every install attempt with its error.
Attach it when you report a problem.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/Superboy234/PatchFontBridge/main/docs/media/hero-dark.webp">
  <img src="https://raw.githubusercontent.com/Superboy234/PatchFontBridge/main/docs/media/hero-light.webp" width="100%" alt="Two pieces of printing type, 漢 and 字, stand side by side and read 漢字, Chinese characters. A golden bridge that bears the name PatchFontBridge carries 漢, the localization patch; the foot of the bridge fits the version.dll slot. 字, SimpleFontHook, passes through the bridge into the winmm.dll slot. The tagline reads 漢化與字型共存, patch and font working together.">
</picture>

[繁體中文](README.md) | **English**

# PatchFontBridge

[![GitHub Release](https://img.shields.io/github/v/release/Superboy234/PatchFontBridge?include_prereleases)](https://github.com/Superboy234/PatchFontBridge/releases)
[![CI](https://github.com/Superboy234/PatchFontBridge/actions/workflows/ci.yml/badge.svg)](https://github.com/Superboy234/PatchFontBridge/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
![Platform Windows](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x86%2Fx64-0078D6)
![.NET Framework 4.8](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)

**Lets game localization patches that use `winmm.dll` work together with SimpleFontHook.**

Many localization patches enter a game through a file called `winmm.dll`. [SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook), which replaces a game's font, uses the same name, so only one of them can be installed. PatchFontBridge (formerly `WinmmProxyMaker`) finds another system DLL that the game loads anyway, such as `version.dll`, and generates a forwarding proxy for it. The proxy loads the patch, and `winmm.dll` is free for SimpleFontHook.

There is a graphical interface and a command line, both in English and Traditional Chinese. The tool analyzes the game, looks for the patch, lists every file it will change before writing anything, and can restore the game completely.

This project is independent and not an official SimpleFontHook product. SimpleFontHook replaces the fonts; PatchFontBridge provides the proxy and the installation.

<a href="https://github.com/Superboy234/PatchFontBridge/blob/main/docs/media/promo.mp4"><img src="https://raw.githubusercontent.com/Superboy234/PatchFontBridge/main/docs/media/promo-preview.webp" width="100%" alt="Animation: 漢 and 字 stand side by side on the PatchFontBridge bridge, and a Chinese sentence is printed above them in a new font. That sentence is then compared with one that is only translated and one that only has the new font. At the end the two pieces drop into place again."></a>

<sub><a href="https://github.com/Superboy234/PatchFontBridge/blob/main/docs/media/promo.mp4">Watch the full film with sound (30 seconds)</a></sub><br>
<sub>On-screen text is in Traditional Chinese. The metal type is a metaphor; the sentences and the window contents are sample data. SimpleFontHook replaces the font; by default the patch keeps its own, and the film shows the result after another font was chosen. Whether the setup works depends on which DLLs the game loads.</sub>

## Contents

- [Download and quick start](#download-and-quick-start)
- [Features](#features)
- [How it works](#how-it-works)
- [Requirements](#requirements)
- [Usage](#usage)
- [Command line](#command-line)
- [SimpleFontHook integration](#simplefonthook-integration)
- [Compatibility and limits](#compatibility-and-limits)
- [FAQ](#faq)
- [Building from source](#building-from-source)
- [Reporting problems](#reporting-problems)
- [License and credits](#license-and-credits)

## Download and quick start

Download `PatchFontBridge-<version>-win.zip` from [GitHub Releases](https://github.com/Superboy234/PatchFontBridge/releases), not the source code archive.

1. Extract it and open `PatchFontBridge.exe`.
2. Choose the game EXE or drop it onto the window. The patch is usually found automatically; check that it is the right file.
3. Choose **Review and install…**, read the list of changes and confirm.
4. Start the game once. The tool then shows whether the patch and SimpleFontHook both loaded.

You need no other DLLs and no Visual Studio. To undo everything, close the game and choose **Restore…**.

## Features

- **Automatic analysis**: reads the static and delay-loaded imports of the game EXE and the DLLs next to it, lists the usable entry DLLs and explains why others cannot be used.
- **Finds the patch**: searches the game folder and recognizes files by content, so SimpleFontHook is not mistaken for the patch.
- **42 system DLLs**: each proxy is generated from the system DLL on your computer, so its export names and ordinals always match, whatever the Windows version.
- **Loads before the entry point**: by default the patch is in place before any game code runs. Two other load times are available.
- **Review first**: installing, updating and restoring list every file they will change.
- **Dependable restore**: every file is backed up with its SHA-256. An interrupted operation can still be restored. If another tool changed a file, the restore stops and continues only after you agree and the file is backed up.
- **Font settings**: font, height, width, spacing, bold, character set and menu hotkey, with a live preview; they can be applied to several games at once. The patch keeps its own font by default.
- **Load check**: reads the proxy's log and explains likely causes of a failure, such as a missing dependency or a quarantined file.

## How it works

A folder cannot hold two files called `winmm.dll`, and the game will not load one that was renamed. The tool therefore enters through another system DLL that the game loads. With `version.dll`:

```text
Game EXE
├─ version.dll → forwarding proxy ─┬─ other calls go to the system version.dll
│                                  └─ copy of the patch, translation_patch_<number>.dll
└─ winmm.dll   → SimpleFontHook → system winmm.dll
```

The patch itself is not modified. Whether this works depends on which DLLs the game really loads.

### Supported entry DLLs

- General: `version`, `msacm32`, `msimg32`, `avrt`, `wsock32`, `hid`, `userenv`, `powrprof`, `wtsapi32`, `mpr`, `secur32`, `dwmapi`, `uxtheme`, `iphlpapi`, `winspool.drv`, `dbghelp`, `msvfw32`, `oledlg`, `usp10`
- Input and sound: `xinput9_1_0`, `xinput1_3`, `xinput1_4`, `dinput8`, `dinput`, `dsound`
- Network and media: `winhttp`, `wininet`, `mfreadwrite`, `mfplat`
- Graphics: `dwrite`, `dxva2`, `ddraw`, `d3d8` (32-bit only), `d3d9`, `d3d10`, `d3d10_1`, `d3d11`, `dxgi`, `glu32`, `opengl32`
- Cryptography: `bcrypt`, `crypt32`

The list is filtered for the game and for your Windows. DLLs that Windows always loads from the system (KnownDLLs) are not offered.

## Requirements

- Windows 10 or 11 with .NET Framework 4.8.
- A 32-bit or 64-bit Windows game and a patch of the same architecture.

## Usage

| Choose the game | Review the changes |
| --- | --- |
| ![Install page](assets/screenshots/install-dark-en.png) | ![Review dialog](assets/screenshots/review-dark-en.png) |

1. Close the game and its launcher.
2. Choose the game EXE. If you chose a launcher, choose the game itself instead.
3. Check the patch. It must be the DLL that came with the patch, not SimpleFontHook's `winmm.dll`.
4. Change the location or the font if you need to. **Advanced options** has the entry DLL, what happens to the original patch and the load time; keep the recommended values if unsure.
5. Choose **Review and install…**. For a game that is already installed this is **Update…**.
6. Start the game and look at the result in the tool.

The menu hotkey is `Ctrl+Alt+F10`. If another program uses it, `Insert`, `Pause` and `Scroll Lock` are tried in turn. The menu does not open by itself when the game starts.

### Load time

| Option | Meaning |
| --- | --- |
| Before the entry point (recommended) | On the main thread, before any game code runs |
| Background thread | While the game starts, so the patch may take effect a little late; the default in 1.4 |
| Inside DllMain | The earliest moment, but the game may hang while starting; only for patches that need it |

### Installed files

| Name | Purpose |
| --- | --- |
| `winmm.dll` | SimpleFontHook |
| `version.dll` or another entry DLL | The forwarding proxy, always in the game folder |
| `translation_patch_<number>.dll` | Exact copy of the patch; the number is the start of its SHA-256 |
| `FontHook.ini` | Font and hotkey settings |
| `<entry>.proxy.log`, `FontHook.trace.log` | Logs |
| `.WinmmProxyMaker/` | Installation record and backups. Restoring needs them; do not delete this folder |

`.WinmmProxyMaker` keeps its old name for compatibility. Games installed with 1.1 to 1.4 can be updated or restored directly.

## Command line

`PatchFontBridge.Cli.exe` does the same work:

```powershell
.\PatchFontBridge.Cli.exe analyze "D:\Game\game.exe"
.\PatchFontBridge.Cli.exe install "D:\Game\game.exe" --dry-run
.\PatchFontBridge.Cli.exe install "D:\Game\game.exe"
.\PatchFontBridge.Cli.exe status "D:\Game\game.exe"
.\PatchFontBridge.Cli.exe restore "D:\Game\game.exe"
```

`install` picks the entry DLL and the patch; `--host`, `--placement`, `--original`, `--startup` and `--preset` override its choices. `analyze`, `status` and `list` print JSON with `--json`. Run `PatchFontBridge.Cli.exe help --lang en` for everything else. Exit codes: 0 success, 1 failure, 2 wrong usage.

The two-step form from 1.4, `build` followed by `install <package-folder>`, still works.

## SimpleFontHook integration

The bundled SimpleFontHook is based on upstream 2.9 with these changes:

- The menu hotkey is configurable, and the menu is created only once the game has a window.
- Replacement fonts are created through the original `CreateFontIndirectExW`, so patches that hook font functions do not interfere.
- `FontHook.ini` can be UTF-8, UTF-16 or in the system code page.
- The log has a size limit, and very long messages no longer end the game.
- The DLLs are not packed, carry version information and the same compiler version rebuilds identical files from source.

Each change is a separate patch file. [UPSTREAM.md](vendor/SimpleFontHook/UPSTREAM.md) lists them and explains how to rebuild. If your game has no `winmm.dll` conflict, use [upstream SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook#readme) directly.

## Compatibility and limits

- The automated tests run on Windows Server 2022 and 2025, and development happens on Windows 11. Windows 10 and a wide range of real games have not been verified.
- "Loaded" means that the DLLs were loaded. It does not guarantee correct fonts or text encoding.
- Packed games, and games that load their DLLs only at run time, may have no usable entry DLL.
- Some patches use special fonts to map characters. Another font then shows wrong or missing characters; keep the patch's font for those.
- The preview uses Windows text rendering and differs from what a game draws.
- The tool copies `.ttf`, `.otf` and `.ttc` files it recognizes in the patch. Other scripts and data files must stay where the patch expects them.

## FAQ

<details>
<summary>What if antivirus software warns about it?</summary>

A proxy DLL steps into the loading process, which some malware also does, so false alarms are possible. Since 1.5 none of the bundled DLLs are packed, and releases come with hashes and a build provenance attestation you can check. Verify your download before deciding to trust it, and do not turn your antivirus software off for this.
</details>

<details>
<summary>The game does not start, or is not translated</summary>

Read the reason in the tool first. Try another entry DLL or load time under **Advanced options** and choose **Update…**. If that does not help, **Restore…** returns the game to its previous state.
</details>

<details>
<summary>Can I delete or rename <code>translation_patch_&lt;number&gt;.dll</code>?</summary>

No, the proxy loads it. Older versions called it `wpm_payload_<number>.dll`.
</details>

<details>
<summary>Why is there still a DLL in the game folder when I chose a subfolder?</summary>

The game only looks for DLLs in its own folder, so the proxy and SimpleFontHook always stay there. The subfolder holds the copy of the patch and its fonts.
</details>

<details>
<summary>Why can I not apply font settings?</summary>

They can only be applied to games whose patch is confirmed to load. Start the game once and return to the tool. New settings take effect the next time the game starts.
</details>

<details>
<summary>Does restoring overwrite settings I edited?</summary>

An edited `FontHook.ini` is saved to `.WinmmProxyMaker/backups/` first. If any other file was changed, the tool asks you and backs it up before restoring.
</details>

<details>
<summary>Do I have to install again after a Windows update?</summary>

Usually not, because the proxy looks functions up in the system DLL at run time. If the system DLL changed, the tool suggests an update; choose **Update…** once.
</details>

## Building from source

```powershell
.\build.ps1
```

This needs only the .NET Framework compiler that comes with Windows. Rebuilding the native DLLs needs the C++ Build Tools of Visual Studio:

```powershell
.\tools\build-templates.ps1
.\build-font-hooks.ps1
.\build.ps1
.\tests\run-all.ps1
```

[BUILD_INPUTS.json](BUILD_INPUTS.json) records the origin and SHA-256 of the embedded DLLs. See [CONTENTS.md](CONTENTS.md) for a map of the repository, [docs/DESIGN-1.5.md](docs/DESIGN-1.5.md) for the architecture (in Chinese) and [CHANGELOG.md](CHANGELOG.md) for the changes in each version.

## Reporting problems

Please include the tool version, the game and patch versions, the entry DLL and location you used, the steps to reproduce the problem, and `*.proxy.log` and `FontHook.trace.log` with personal paths removed. Do not upload game files or patches you may not distribute.

## License and credits

- PatchFontBridge is available under the [MIT License](LICENSE).
- Thanks to SuQiandYing for [SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook) (MIT, [license copy](licenses/SimpleFontHook-LICENSE.txt)).
- SimpleFontHook uses Microsoft Detours 4.0.1 ([license](licenses/Detours-LICENSE.txt)). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for the full notices.

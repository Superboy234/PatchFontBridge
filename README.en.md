[繁體中文](README.md) | **English**

# PatchFontBridge

[![GitHub Release](https://img.shields.io/github/v/release/Superboy234/PatchFontBridge?include_prereleases)](https://github.com/Superboy234/PatchFontBridge/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
![Platform Windows](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x86%2Fx64-0078D6)
![.NET Framework 4.8](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)

**A Windows x86/x64 proxy DLL integration tool that lets `winmm.dll`-based game localization patches coexist with SimpleFontHook.**

PatchFontBridge (formerly `WinmmProxyMaker`) inspects a game executable's PE static import table, selects another imported system DLL (such as `version.dll`) as an alternate entry point, deploys a verified forwarding proxy to load the original localization patch DLL, and leaves `winmm.dll` free for [SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook). It ships with both a Windows GUI (`PatchFontBridge.exe`, currently in Traditional Chinese) and a CLI (`PatchFontBridge.Cli.exe`), featuring SHA-256 verification, atomic backup and restore, font previews, and hotkey presets.

This project is maintained independently and is not an official SimpleFontHook release. Runtime font replacement is provided by SimpleFontHook; PatchFontBridge focuses on proxy generation and safe installation.

## Table of Contents

- [Download & Quick Start](#download--quick-start)
- [Features](#features)
- [How It Works](#how-it-works)
- [Requirements](#requirements)
- [Usage](#usage)
- [SimpleFontHook Integration](#simplefonthook-integration)
- [Building from Source & CLI](#building-from-source--cli)
- [Compatibility & Limitations](#compatibility--limitations)
- [FAQ](#faq)
- [Reporting Issues](#reporting-issues)
- [License & Acknowledgements](#license--acknowledgements)

## Download & Quick Start

End users should download the **`PatchFontBridge-1.4-win.zip` release package** (with `SHA256SUMS.txt`) from [GitHub Releases](https://github.com/Superboy234/PatchFontBridge/releases)—not GitHub's auto-generated Source code ZIP.

1. Extract the archive and launch `PatchFontBridge.exe`.
2. Select (or drag-and-drop) the game `.exe` and the original localization patch DLL.
3. Confirm the proxy placement and click **Install** (`安裝到遊戲目錄`), then launch the game.

**32-bit and 64-bit SimpleFontHook binaries and prebuilt native proxy DLLs are already bundled—no extra DLLs, Visual Studio, or C++ Build Tools are needed.** End users only need Windows 10/11 and .NET Framework 4.8.

The current release is **1.4 Preview**. The prebuilt proxy pipeline compiles and passes isolated fixture tests, but has not yet been broadly validated across live games and every Windows build.

To revert changes, close the game first, reopen the tool, and click **Restore Original DLL** (`還原原 DLL`).

## Features

- **Automatic PE Static Import Analysis**: Recursively scans the game `.exe` and local companion DLLs (up to depth 8), filters out Windows `KnownDLLs` and API sets, verifies exports against the local system DLL, and ranks available alternate entry points (preferring `version.dll`).
- **Prebuilt x86/x64 Forwarding Proxies**: Covers 13 common system DLL entry points and verifies every export name and ordinal against the host Windows system DLL before installation.
- **Flexible Proxy Placement with Root Bridge**: Place the primary localization proxy in the game root directory, in the original patch DLL's subfolder (inside the game directory), or grouped inside a `漢化補丁` folder. Subfolder modes automatically place a root-level entry bridge DLL so Windows loads the proxy seamlessly.
- **Safe Original DLL Handling & Atomic Restore**: Rename the original patch DLL to `.bak`, or remove it while keeping a complete restore snapshot under `.WinmmProxyMaker/backups/`. Every installed file is tracked by SHA-256 hash with rollback protection on failed installs or upgrades.
- **Automatic Patch Font Deployment**: Scans the original patch DLL for static `.ttf`/`.otf`/`.ttc` font references and deploys discovered font files alongside the patch copy.
- **Font Preview, Charset & Hotkey Presets**: Configure font face, height/width scale (50–200%), character spacing (-10 to 30), bold weight, charset override (Keep Original / Traditional Chinese Big5 / Simplified Chinese GB2312 / Japanese Shift-JIS), and custom SFH menu hotkeys. Preserves the patch's original font by default unless explicit font override is checked.
- **Load Verification & Multi-Game Preset Distribution**: Checks `<proxy>.proxy.log` to confirm both the localization DLL and SimpleFontHook loaded cleanly before allowing font preset updates or batch distribution across verified games, plus in-place upgrade support.
- **Polished Windows GUI & CLI**: Dark/light themes, Mini mode, per-monitor high-DPI scaling, drag-and-drop file inputs, and a full CLI (`PatchFontBridge.Cli.exe`).

## How It Works

Two different `winmm.dll` files cannot share the same directory under the same filename, and merely renaming one prevents the game from loading it automatically.

PatchFontBridge inspects other system DLLs statically imported by the game, creates a matching forwarding proxy that forwards all system API calls to the real Windows system DLL, and loads both an isolated copy of the original localization patch and SimpleFontHook on `winmm.dll`.

Example using `version.dll`:

```text
Game EXE
├─ version.dll → PatchFontBridge proxy → System version.dll
│                                      └─ Original patch copy (translation_patch_<hash>.dll)
└─ winmm.dll   → SimpleFontHook        → System winmm.dll
```

This bridges the DLL load entry without patching the binary contents of the original localization DLL. Availability depends on the game's actual imports and loader behavior—arbitrary DLL names cannot be used.

### Supported Candidate Entry DLLs

Bundled native proxy templates cover the following system DLLs (actual candidates shown depend on the game's imports and exact export match with the current Windows build):

- **x86 & x64 (12 DLLs)**: `version.dll`, `dinput8.dll`, `dinput.dll`, `dsound.dll`, `ddraw.dll`, `d3d9.dll`, `d3d11.dll`, `dxgi.dll`, `xinput1_3.dll`, `xinput1_4.dll`, `wininet.dll`, `winhttp.dll`
- **x86 only (1 DLL)**: `d3d8.dll`

## Requirements

| Use Case | Requirement |
| --- | --- |
| Running the tool | Windows 10/11, .NET Framework 4.8 |
| Installing proxies | All required binaries are bundled in the release package; no compiler needed |
| Building from source | .NET Framework C# compiler (`csc.exe`); rebuilding native SFH or proxy templates also requires MSVC, MASM, and the Windows SDK |
| Target game | Analyzable x86 or x64 Windows PE executable; patch DLL architecture must match the game |

Proxies are instantiated from precompiled native templates by patching the configuration block and verifying API exports at install time. If the current Windows build does not match a bundled template's export table, that entry point is hidden—choose another candidate or obtain an updated proxy bundle.

## Usage

After extracting the release ZIP:

1. Close the game and its launcher, and back up your game directory.
2. Launch `PatchFontBridge.exe` and select the game `.exe`; entry-point analysis runs automatically.
3. Select the **original localization patch DLL**—do not select SimpleFontHook's `winmm.dll`.
4. Choose where to place the primary proxy ("Same folder as original DLL" requires that folder to be inside the game directory).
5. Optionally open the **Font & Hotkey** tab (`字型與快捷鍵`) to adjust typography and menu hotkeys. By default the patch's original font is preserved; enable explicit font override (`明確啟用字型替換`) to write replacement entries.
6. Click **Install to Game Directory** (`安裝到遊戲目錄`); for already-installed games, this becomes **Update Integration** (`更新整合`).
7. Launch the game to verify text rendering and check the load status indicator in the tool.

Installation enforces `PickerShowOnStartup=0` and `PickerRequireGameWindow=1`. With the bundled SFH build, the default menu hotkey is **Ctrl+Alt+F10** (falling back to `Insert`, `Pause`, or `Scroll Lock` if occupied); check the SFH menu or `FontHook.trace.log` for the registered key.

To restore, close the game and click **Restore Original DLL** (`還原原 DLL`). If an installed DLL was modified externally, restore stops safely instead of silently overwriting files.

### Installed Files & Directories

| File or Folder | Purpose |
| --- | --- |
| `winmm.dll` | Architecture-matched SimpleFontHook binary |
| `version.dll` (or chosen entry DLL) | Generated forwarding proxy or root-directory subfolder bridge |
| `translation_patch_<hash>.dll` | Byte-for-byte copy of the original localization DLL keyed by its 8-char SHA-256 prefix |
| `FontHook.ini` | UTF-8 SimpleFontHook font and menu configuration |
| `.WinmmProxyMaker/` | Build artifacts, installation manifest (`install.xml`), and restore backups (`backups/`) |
| `<entry DLL>.proxy.log` | Runtime proxy load report (`load_error` / `font_error`) |

For backwards compatibility with existing installs, the internal namespace, metadata directory (`.WinmmProxyMaker/`), and legacy manifest filename retain `WinmmProxyMaker`. Do not manually delete the patch copy or edit the manifest.

## SimpleFontHook Integration

Upstream project: [SuQiandYing/SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook).

The bundled SFH binaries are built from this repository's 1.3.1 integration modifications, including:

- Configurable menu toggle hotkey (`PickerHotkeyVK` / `PickerHotkeyModifiers`).
- Waiting until the current process owns a visible game window before creating the picker (`PickerRequireGameWindow=1`).
- Calling the original `CreateFontIndirectExW` during font probing and explicit override to reduce interference from patches that force specific fonts.
- Accepting config files without `FontNameW`, and keeping startup hiding independent of hotkey registration success.

Modified SFH source lives in `vendor/SimpleFontHook/`, with 32/64-bit binaries embedded in the executable. `SimpleFontHook/` stores build inputs and `prebuilt/` holds the native proxy templates—all tracked in this repository so end users do not need to compile anything.

If your game has no `winmm.dll` conflict, use upstream [SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook#readme) directly.

## Building from Source & CLI

End users do not need these steps. Because SFH DLLs and proxy templates are committed to the repository, rebuilding only the GUI and CLI requires:

```powershell
.\build.ps1
```

This compiles `PatchFontBridge.exe`, `PatchFontBridge.Cli.exe`, and their `.config` files using the built-in .NET Framework 4.x `csc.exe`.

Rebuilding native SFH requires Visual Studio C++ Build Tools via `.\build-font-hooks.ps1`. Regenerating native proxy templates requires the same C++ toolchain: run `.\build.ps1`, then `.\tools\prepare-proxies.ps1`, and run `.\build.ps1` again to embed the updated templates.

Proxy export tables reflect the build machine's system DLLs. Because Windows releases can differ in exported APIs, the tool checks exact export matches before offering an entry point; cross-version Windows compatibility still requires broader verification.

When redistributing, keep the side-by-side `.config` files, licenses, and third-party notices. Build input hashes and build-host info are recorded in [BUILD_INPUTS.json](BUILD_INPUTS.json); the bundled SFH source is a local modified snapshot without a pinned upstream commit. See [CONTENTS.md](CONTENTS.md) for a repository map.

### CLI Usage

```powershell
.\PatchFontBridge.Cli.exe analyze "D:\Game\game.exe"
.\PatchFontBridge.Cli.exe analyze "D:\Game\game.exe" "D:\Game\patch\winmm.dll"
.\PatchFontBridge.Cli.exe build "D:\Game\game.exe" "D:\Game\patch\winmm.dll" version.dll "D:\Game\.WinmmProxyMaker\builds" --placement translation --original bak
.\PatchFontBridge.Cli.exe install "<generated-package-dir>"
.\PatchFontBridge.Cli.exe status "D:\Game\game.exe"
.\PatchFontBridge.Cli.exe apply "D:\Game\game.exe" "D:\Game\preset.xml"
.\PatchFontBridge.Cli.exe restore "D:\Game\.WinmmProxyMaker\install.xml"
```

- The entry DLL passed to `build` must appear in `analyze` output; `build` and `install` are separate steps.
- Supported `build` flags:
  - `--placement root|patch|translation|dll` (default `root`; `dll` kept for legacy compatibility)
  - `--original bak|delete` (default `bak`)
  - `--early` (enable early-load compatibility mode)
  - `--preset <preset.xml>` (embed font and hotkey preset during build)

## Compatibility & Limitations

- A successful proxy load confirms DLL loading only; it does not guarantee correct font rendering or character encoding.
- The local GDI+ font preview cannot reproduce every game engine's text renderer, outlines, or kerning.
- Localization fonts that rely on custom glyph remapping may show garbled or missing characters if replaced with standard system fonts.
- Dynamic `LoadLibrary` loading, executable packers/DRM, multi-process launchers, and patch hook ordering can affect results.
- Resource scanning detects statically recognizable `.ttf`/`.otf`/`.ttc` filenames only; other patch scripts, archives, and dynamic paths must remain where the patch expects them.
- Keeping the default "preserve original font" option does not erase replacement settings already present in an existing `FontHook.ini`.

## FAQ

<details>
<summary>What is <code>translation_patch_&lt;hash&gt;.dll</code>? Can I delete or rename it?</summary>

It is a byte-identical copy of your selected original localization DLL identified by the first 8 characters of its SHA-256 hash (older versions named it `wpm_payload_<hash>.dll`). The forwarding proxy loads this file to execute the translation patch—do not delete or rename it manually.
</details>

<details>
<summary>Why is there still an entry DLL in the game root when using subfolder placement?</summary>

Windows games do not automatically search arbitrary custom subdirectories for imported system DLLs. The tool places a lightweight bridge DLL in the game root that chains into the primary proxy inside the subfolder, while keeping SimpleFontHook (`winmm.dll`) in the game root.
</details>

<details>
<summary>What if <code>Ctrl+Alt+F10</code> conflicts with another application?</summary>

Click the hotkey box in the **Font & Hotkey** tab and press another `Ctrl`/`Alt`/`Shift` combination (`F12` is reserved by Windows). If registration fails at runtime, SFH automatically falls back through `Insert`, `Pause`, and `Scroll Lock`, logging the active binding in `FontHook.trace.log` without popping up the menu on startup.
</details>

<details>
<summary>Why are "Apply to This Game" and "Distribute Settings" disabled or rejected?</summary>

To prevent writing presets onto unverified installs, PatchFontBridge requires `<primary-proxy>.proxy.log` to be newer than installation and report `load_error=0 font_error=0`. Launch the game once after installation, then apply or distribute your font preset (takes effect on the next game launch).
</details>

<details>
<summary>Will restoring overwrite manual edits I made to <code>FontHook.ini</code>?</summary>

No data is silently lost. Before restoring, the tool verifies SHA-256 hashes: externally modified DLLs abort restoration to protect your files, while user-edited `FontHook.ini` files are automatically backed up to `.WinmmProxyMaker/backups/user-font-settings-*.ini` before the original file is restored.
</details>

<details>
<summary>Why does analysis report no supported entry points for my game?</summary>

Candidate entry points appear only when the game `.exe` (or a local static dependency) imports one of the 13 supported non-`KnownDLLs` system DLLs and the local Windows DLL's exports match a bundled template exactly. Heavily packed executables or games that load DLLs exclusively at runtime cannot be bridged via static import analysis.
</details>

## Reporting Issues

Please include the PatchFontBridge version, game and patch versions, architecture (`x86`/`x64`), selected entry DLL and placement mode, reproduction steps, and sanitized `*.proxy.log`, `FontHook.trace.log`, and config files. Do not attach copyrighted game binaries or unauthorized translation patches.

The `tests/` directory provides isolated C++ fixtures and PowerShell verification scripts (`tests/verify.ps1`, `tests/verify-qol.ps1`), which do not replace real-game compatibility testing.

## License & Acknowledgements

- Original PatchFontBridge source code is licensed under the [MIT License](LICENSE).
- Thanks to SuQiandYing for maintaining [SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook) (MIT License; copy preserved in [licenses/SimpleFontHook-LICENSE.txt](licenses/SimpleFontHook-LICENSE.txt)).
- The bundled SFH binaries use Microsoft Detours 4.0.1 (license in [licenses/Detours-LICENSE.txt](licenses/Detours-LICENSE.txt)). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for full third-party notices and redistribution requirements.

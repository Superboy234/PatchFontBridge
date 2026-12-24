<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/Superboy234/PatchFontBridge/main/docs/media/hero-dark.webp">
  <img src="https://raw.githubusercontent.com/Superboy234/PatchFontBridge/main/docs/media/hero-light.webp" width="100%" alt="兩塊活字「漢」和「字」並排成「漢字」。寫著 PatchFontBridge 的金色橋托住代表漢化補丁的「漢」，橋腳卡進 version.dll 的槽；代表 SimpleFontHook 的「字」穿過橋，插在 winmm.dll 的槽裡。旁邊寫著：漢化與字型共存。">
</picture>

**繁體中文** | [English](README.en.md)

# PatchFontBridge

[![GitHub Release](https://img.shields.io/github/v/release/Superboy234/PatchFontBridge?include_prereleases)](https://github.com/Superboy234/PatchFontBridge/releases)
[![CI](https://github.com/Superboy234/PatchFontBridge/actions/workflows/ci.yml/badge.svg)](https://github.com/Superboy234/PatchFontBridge/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
![Platform Windows](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x86%2Fx64-0078D6)
![.NET Framework 4.8](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)

**讓使用 `winmm.dll` 的遊戲漢化補丁與 SimpleFontHook 共存。**

很多漢化補丁靠一個叫 `winmm.dll` 的檔案進入遊戲，而更換字型的 [SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook) 也用同一個檔名，兩者只能留一個。PatchFontBridge（原名 `WinmmProxyMaker`）會找出遊戲本來就會載入的另一個系統 DLL，例如 `version.dll`，產生一個轉送代理，由它載入漢化補丁，把 `winmm.dll` 讓給 SimpleFontHook。

工具有圖形介面與命令列，都支援繁體中文和英文。它會自動分析遊戲、尋找漢化補丁，寫入前列出所有會變動的檔案，並可以完整還原。

本專案獨立維護，不是 SimpleFontHook 的官方產品。字型替換由 SimpleFontHook 負責，本專案負責代理與安裝。

<a href="https://github.com/Superboy234/PatchFontBridge/blob/main/docs/media/promo.mp4"><img src="https://raw.githubusercontent.com/Superboy234/PatchFontBridge/main/docs/media/promo-preview.webp" width="100%" alt="動畫：「漢」和「字」並排在寫著 PatchFontBridge 的橋上，上方印出換了字型的中文句子；接著和只有漢化、只有換字型的兩行對照，再重演橋鑄好後兩塊活字落下的過程。"></a>

<sub><a href="https://github.com/Superboy234/PatchFontBridge/blob/main/docs/media/promo.mp4">看有聲完整影片（30 秒）</a></sub><br>
<sub>活字是比喻，句子與視窗內容是示範資料。字型由 SimpleFontHook 替換，預設保留補丁原本的字型，影片示範的是另選字型後的結果；能不能用取決於遊戲實際載入哪些 DLL。</sub>

## 目錄

- [下載與快速開始](#下載與快速開始)
- [功能](#功能)
- [工作原理](#工作原理)
- [環境需求](#環境需求)
- [使用方式](#使用方式)
- [命令列](#命令列)
- [SimpleFontHook 整合](#simplefonthook-整合)
- [相容性與限制](#相容性與限制)
- [常見問題](#常見問題)
- [從原始碼建置](#從原始碼建置)
- [回報問題](#回報問題)
- [授權與致謝](#授權與致謝)

## 下載與快速開始

到 [GitHub Releases](https://github.com/Superboy234/PatchFontBridge/releases) 下載 `PatchFontBridge-<版本>-win.zip`（不是 Source code）。

1. 解壓縮後開啟 `PatchFontBridge.exe`。
2. 選擇遊戲 EXE，或直接拖進視窗。漢化補丁通常會自動找到，請確認是不是正確的檔案。
3. 按「檢查並安裝…」，看過變動清單後確認。
4. 啟動一次遊戲。工具會顯示漢化和 SimpleFontHook 是否都載入成功。

不需要另外準備 DLL，也不需要安裝 Visual Studio。要復原時關閉遊戲，按「還原…」。

## 功能

- **自動分析**：讀取遊戲 EXE 與同資料夾 DLL 的靜態匯入和延遲匯入，列出可用的載入入口；不能用的會說明原因。
- **自動尋找漢化補丁**：在遊戲資料夾內依內容辨識，不會把 SimpleFontHook 誤認為補丁。
- **支援 42 種系統 DLL**：代理依這台電腦的系統 DLL 當場產生，匯出名稱和序號一定相同，不受 Windows 版本差異影響。
- **進入點前載入**：預設在遊戲程式碼執行之前載入漢化，避免遊戲搶先跑完初始化。另有兩種載入時機可以選。
- **先看再動手**：安裝、更新、還原前都會列出每個檔案的變動。
- **可靠的還原**：每個檔案都有備份和 SHA-256。中途斷電或失敗可以繼續還原；檔案被其他工具改過時會先停下來，經你同意並備份後才還原。
- **字型設定**：字型、寬高、字距、粗體、字集、選單快捷鍵，附即時預覽，並可一次套用到多個遊戲。預設保留漢化補丁自己的字型。
- **載入檢查**：讀取代理的紀錄，失敗時說明可能的原因，例如缺少相依 DLL 或被防毒軟體隔離。

## 工作原理

同一個資料夾不能有兩個 `winmm.dll`，把其中一個改名，遊戲也不會去載入它。所以工具改用遊戲會載入的另一個系統 DLL 當入口。以 `version.dll` 為例：

```text
遊戲 EXE
├─ version.dll → 轉送代理 ─┬─ 其他呼叫轉送到系統的 version.dll
│                          └─ 漢化補丁的副本 translation_patch_<編號>.dll
└─ winmm.dll   → SimpleFontHook → 系統的 winmm.dll
```

漢化補丁的內容不會被修改。能不能用，取決於遊戲實際載入哪些 DLL。

### 支援的載入入口

- 一般：`version`、`msacm32`、`msimg32`、`avrt`、`wsock32`、`hid`、`userenv`、`powrprof`、`wtsapi32`、`mpr`、`secur32`、`dwmapi`、`uxtheme`、`iphlpapi`、`winspool.drv`、`dbghelp`、`msvfw32`、`oledlg`、`usp10`
- 輸入與音效：`xinput9_1_0`、`xinput1_3`、`xinput1_4`、`dinput8`、`dinput`、`dsound`
- 網路與媒體：`winhttp`、`wininet`、`mfreadwrite`、`mfplat`
- 繪圖：`dwrite`、`dxva2`、`ddraw`、`d3d8`（僅 32 位元）、`d3d9`、`d3d10`、`d3d10_1`、`d3d11`、`dxgi`、`glu32`、`opengl32`
- 加密：`bcrypt`、`crypt32`

清單會依遊戲和這台電腦的 Windows 篩選。Windows 固定從系統載入的 DLL（KnownDLLs）不會列為可用。

## 環境需求

- Windows 10 或 11，.NET Framework 4.8。
- 32 或 64 位元的 Windows 遊戲，漢化補丁的位元數要和遊戲相同。

## 使用方式

| 選擇遊戲 | 確認變動 |
| --- | --- |
| ![安裝頁](assets/screenshots/install-dark.png) | ![確認安裝視窗](assets/screenshots/review-dark.png) |

1. 關閉遊戲和啟動器。
2. 選擇遊戲 EXE。如果選到的是啟動器，請改選遊戲本體。
3. 確認漢化補丁。請選補丁附的 DLL，不要選 SimpleFontHook 的 `winmm.dll`。
4. 需要時調整放置位置和字型。「進階選項」可以改載入入口、原漢化 DLL 的處理方式和啟動時機，不確定就維持建議值。
5. 按「檢查並安裝…」。已經安裝過的遊戲會變成「更新整合…」。
6. 啟動遊戲，回到工具看載入結果。

選單快捷鍵預設是 `Ctrl+Alt+F10`，被占用時依序改用 `Insert`、`Pause`、`Scroll Lock`。選單不會在啟動時自己跳出來。

### 啟動時機

| 選項 | 說明 |
| --- | --- |
| 進入點前（建議） | 在主執行緒上，遊戲程式碼開始之前載入 |
| 背景執行緒 | 和遊戲同時啟動，漢化可能晚一點才生效；1.4 的預設方式 |
| DllMain 內 | 最早，但可能讓遊戲卡在啟動；只在其他方式無效時使用 |

### 安裝後的檔案

| 名稱 | 用途 |
| --- | --- |
| `winmm.dll` | SimpleFontHook |
| `version.dll` 等 | 轉送代理，固定在遊戲資料夾 |
| `translation_patch_<編號>.dll` | 漢化補丁的完整副本，編號是 SHA-256 的前 8 碼 |
| `FontHook.ini` | 字型與快捷鍵設定 |
| `<入口>.proxy.log`、`FontHook.trace.log` | 載入紀錄 |
| `.WinmmProxyMaker/` | 安裝紀錄與備份，還原時需要，請勿刪除 |

`.WinmmProxyMaker` 沿用舊名稱，以相容 1.4 以前的安裝。1.1 到 1.4 裝過的遊戲可以直接更新或還原。

## 命令列

`PatchFontBridge.Cli.exe` 提供相同的功能：

```powershell
.\PatchFontBridge.Cli.exe analyze "D:\Game\game.exe"
.\PatchFontBridge.Cli.exe install "D:\Game\game.exe" --dry-run
.\PatchFontBridge.Cli.exe install "D:\Game\game.exe"
.\PatchFontBridge.Cli.exe status "D:\Game\game.exe"
.\PatchFontBridge.Cli.exe restore "D:\Game\game.exe"
```

`install` 會自動選擇入口和補丁，也可以用 `--host`、`--placement`、`--original`、`--startup`、`--preset` 指定。`analyze`、`status`、`list` 加上 `--json` 會輸出 JSON。完整說明請執行 `PatchFontBridge.Cli.exe help`。結束碼：0 成功，1 失敗，2 用法錯誤。

1.4 的 `build` 加 `install <套件資料夾>` 兩步驟用法仍然可用。

## SimpleFontHook 整合

內建的 SimpleFontHook 以上游 2.9 版為基礎，加上以下修改：

- 可自訂選單快捷鍵，並等遊戲視窗出現後才建立選單。
- 替換字型時使用原始的 `CreateFontIndirectExW`，不受漢化補丁攔截字型函式影響。
- `FontHook.ini` 可以是 UTF-8、UTF-16 或系統字碼頁。
- 限制紀錄檔大小，過長的訊息不再讓遊戲中止。
- DLL 不加殼，附版本資訊，用相同的編譯工具可由原始碼重建出相同的檔案。

每項修改都是獨立的補丁檔，清單與重建方式見 [UPSTREAM.md](vendor/SimpleFontHook/UPSTREAM.md)。遊戲如果沒有 `winmm.dll` 衝突，直接使用[上游版本](https://github.com/SuQiandYing/SimpleFontHook#readme)就可以。

## 相容性與限制

- 自動測試在 Windows Server 2022 與 2025 執行，開發時在 Windows 11 測試。Windows 10 與大量真實遊戲尚未驗證。
- 「載入成功」代表 DLL 已經載入，不保證字型和編碼一定正確。
- 加殼的遊戲，或只在執行時才載入 DLL 的遊戲，可能找不到入口。
- 有些漢化補丁使用特製字型對應文字，換成一般字型會出現錯字或缺字。這種補丁請保留原字型。
- 預覽使用 Windows 的文字繪製，和遊戲內的效果會有差異。
- 工具會複製補丁中能辨識的 `.ttf`、`.otf`、`.ttc` 檔；其他腳本和資料檔請留在補丁原本要求的位置。

## 常見問題

<details>
<summary>防毒軟體警告怎麼辦？</summary>

代理 DLL 會攔截載入流程，這和部分惡意程式的手法相似，可能被誤判。1.5 起內建的 DLL 都不加殼，發行包也附有雜湊和建置來源證明，可以自行核對。請先核對下載的檔案，再決定是否信任；不要因此關閉防毒軟體。
</details>

<details>
<summary>安裝後遊戲打不開，或沒有漢化？</summary>

先看工具顯示的原因。可以在進階選項換一個載入入口或啟動時機，再按「更新整合…」。仍然不行就按「還原…」，遊戲會回到安裝前的狀態。
</details>

<details>
<summary>可以刪除或改名 <code>translation_patch_&lt;編號&gt;.dll</code> 嗎？</summary>

不可以，代理要載入它。更舊的版本叫 `wpm_payload_<編號>.dll`。
</details>

<details>
<summary>選了子資料夾，為什麼遊戲資料夾還有 DLL？</summary>

遊戲只會在自己的資料夾找 DLL，所以代理和 SimpleFontHook 固定放在那裡。子資料夾只放漢化補丁的副本和它的字型檔。
</details>

<details>
<summary>為什麼不能套用字型設定？</summary>

只有確認漢化載入成功的遊戲才能套用。請先啟動一次遊戲，再回到工具。設定在下次啟動遊戲時生效。
</details>

<details>
<summary>還原會覆蓋我自己改過的設定嗎？</summary>

`FontHook.ini` 如果改過，會先另存到 `.WinmmProxyMaker/backups/`。其他檔案如果被改過，工具會先問你，同意後也會先備份。
</details>

<details>
<summary>Windows 更新後需要重新安裝嗎？</summary>

通常不需要。代理是在執行時向系統 DLL 查詢函式。如果系統 DLL 變了，工具會建議更新整合，按一次「更新整合…」即可。
</details>

## 從原始碼建置

```powershell
.\build.ps1
```

只需要 Windows 內建的 .NET Framework 編譯器。重建原生 DLL 需要 Visual Studio 的 C++ Build Tools：

```powershell
.\tools\build-templates.ps1
.\build-font-hooks.ps1
.\build.ps1
.\tests\run-all.ps1
```

內嵌 DLL 的來源與 SHA-256 記錄在 [BUILD_INPUTS.json](BUILD_INPUTS.json)。檔案導覽見 [CONTENTS.md](CONTENTS.md)，架構說明見 [docs/DESIGN-1.5.md](docs/DESIGN-1.5.md)，各版本變更見 [CHANGELOG.md](CHANGELOG.md)。

## 回報問題

請附上工具版本、遊戲與補丁版本、使用的入口和放置位置、重現步驟，以及 `*.proxy.log` 與 `FontHook.trace.log`（請先移除個人路徑）。請勿上傳遊戲檔案或未獲授權的漢化補丁。

## 授權與致謝

- PatchFontBridge 採用 [MIT License](LICENSE)。
- 感謝 SuQiandYing 的 [SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook)（MIT，見[授權副本](licenses/SimpleFontHook-LICENSE.txt)）。
- SimpleFontHook 使用 Microsoft Detours 4.0.1（[授權](licenses/Detours-LICENSE.txt)）。完整聲明見 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

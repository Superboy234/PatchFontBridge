**繁體中文** | [English](README.en.md)

# PatchFontBridge

[![GitHub Release](https://img.shields.io/github/v/release/Superboy234/PatchFontBridge?include_prereleases)](https://github.com/Superboy234/PatchFontBridge/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
![Platform Windows](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x86%2Fx64-0078D6)
![.NET Framework 4.8](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)

**讓使用 `winmm.dll` 的遊戲漢化補丁與 SimpleFontHook 共存的 Windows 代理 DLL 整合工具。**

PatchFontBridge（原名 `WinmmProxyMaker`）會自動分析遊戲 EXE 的 PE 靜態匯入表，選擇其他可用的系統 DLL 作為替代載入入口（例如 `version.dll`），產生對應的 x86／x64 轉送代理來載入原漢化補丁 DLL，並將 `winmm.dll` 入口完整留給 [SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook)。內建繁體中文 Windows 圖形介面（GUI）與命令列工具（CLI），提供 SHA-256 校驗、自動備份與安全還原、字型預覽與快捷鍵預設等功能。

本專案獨立維護，並非 SimpleFontHook 官方產品。字型替換能力來自 SimpleFontHook；本專案主要負責代理建置與安裝整合。

> **English Summary** — *PatchFontBridge* (formerly `WinmmProxyMaker`) is a Windows x86/x64 DLL proxy integration tool (GUI & CLI) that lets `winmm.dll`-based game localization patches coexist with [SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook). It inspects a game executable's static PE imports, generates a forwarding proxy for another loaded system DLL (such as `version.dll`), loads the original translation DLL copy alongside SimpleFontHook on `winmm.dll`, and bundles prebuilt x86/x64 proxies and SFH binaries with atomic backup/restore—no Visual Studio or C++ Build Tools required for end users. Full English documentation: [README.en.md](README.en.md).

## 目錄

- [下載與快速開始](#下載與快速開始)
- [核心功能](#核心功能)
- [工作原理](#工作原理)
- [環境需求](#環境需求)
- [使用方式](#使用方式)
- [SimpleFontHook 整合](#simplefonthook-整合)
- [開發者建置與 CLI](#開發者建置與-cli)
- [相容性與限制](#相容性與限制)
- [常見問題（FAQ）](#常見問題faq)
- [回報問題](#回報問題)
- [授權與致謝](#授權與致謝)

## 下載與快速開始

一般使用者請前往 [GitHub Releases](https://github.com/Superboy234/PatchFontBridge/releases) 下載 **`PatchFontBridge-1.4-win.zip` 發行包**（隨附 `SHA256SUMS.txt`），不要下載 GitHub 的 Source code ZIP。

1. 解壓縮發行包，開啟 `PatchFontBridge.exe`。
2. 選擇（或拖放）遊戲 EXE 與原漢化補丁 DLL。
3. 確認代理位置後按「安裝到遊戲目錄」，再啟動遊戲即可。

**已內建 32／64 位元 SimpleFontHook 與預先編譯的原生代理 DLL，不必另外準備 DLL、安裝 Visual Studio 或 C++ Build Tools。** 一般使用只需要 Windows 10／11 與 .NET Framework 4.8。

目前發行版本為 **1.4 預覽版（Preview）**。新預編譯代理流程已完成編譯與隔離測試，尚未在所有真實遊戲與不同 Windows 版本上全面驗證。

還原時請先關閉遊戲，再開啟工具按「還原原 DLL」。

## 核心功能

- **PE 靜態匯入自動分析**：遞迴掃描遊戲 EXE 與同目錄本地相依 DLL（最深 8 層），排除系統 `KnownDLLs` 與 API Set，自動篩選可用替代入口（優先推薦 `version.dll`）並比對本機系統 DLL 匯出表。
- **預編譯 x86／x64 轉送代理**：支援 13 種常見系統 DLL 入口，安裝時寫入設定並嚴格核對每個匯出名稱與序號（Ordinal），確認與本機 Windows 系統 DLL 一致。
- **彈性代理放置與根目錄橋接**：可將漢化主代理放置於遊戲根目錄、與原漢化 DLL 同資料夾（須位於遊戲目錄內），或集中至 `漢化補丁` 資料夾；使用子資料夾時會自動在遊戲根目錄建立入口橋接 DLL。
- **原 DLL 安全處理與完整還原**：可選擇將原 DLL 改名為 `.bak`，或移除原件並由工具在 `.WinmmProxyMaker/backups/` 保留完整還原備份；所有安裝檔案皆紀錄 SHA-256 雜湊，還原或更新失敗時自動回滾保護。
- **補丁字型資源自動隨附**：靜態掃描原漢化補丁 DLL 內可辨識的 `.ttf`／`.otf`／`.ttc` 字型檔名，將找到的字型檔與補丁副本一同部署。
- **字型預覽、字集與快捷鍵預設**：支援高度／寬度縮放（50–200%）、字距調整（-10 至 30）、粗體、字集設定（保留原字集／繁體中文 Big5／簡體中文 GB2312／日文 Shift-JIS）與自訂 SFH 選單快捷鍵；預設保留漢化原字型，僅在勾選「明確啟用字型替換」時寫入替換設定。
- **載入狀態檢查與批次設定分發**：讀取代理日誌確認漢化與 SimpleFontHook 皆成功載入後，可一鍵套用字型設定至當前遊戲或分發至多個已成功載入的遊戲，亦支援「更新整合」。
- **現代化 Windows 介面與 CLI**：支援暗色／淺色主題切換、Mini 精簡模式、高 DPI 感知、檔案拖放，並隨附 `PatchFontBridge.Cli.exe` 供命令列自動化操作。

## 工作原理

Windows 同一目錄下無法同時放置兩份名稱皆為 `winmm.dll` 的模組，單純將其中一份改名也不會讓遊戲自動載入它。

本工具會分析遊戲實際匯入的其他系統 DLL，挑選可用入口並部署對應匯出表的轉送代理：代理會將所有系統 API 呼叫透明轉送給系統目錄下的原版系統 DLL，同時自動載入原漢化補丁副本與位於根目錄的 SimpleFontHook（`winmm.dll`）。

以 `version.dll` 為例：

```text
遊戲 EXE
├─ version.dll → PatchFontBridge 代理 → 系統 version.dll
│                                      └─ 原漢化補丁副本 (translation_patch_<雜湊>.dll)
└─ winmm.dll   → SimpleFontHook       → 系統 winmm.dll
```

這是載入入口的橋接方案，不會修改原漢化 DLL 的二進位內容。入口是否可用取決於遊戲的靜態匯入與載入方式，並非任意 DLL 名稱都能使用。

### 支援的候選入口 DLL

工具內建預編譯代理範本涵蓋以下系統 DLL（實際清單會依遊戲匯入表與目前 Windows 版本匯出核對結果動態篩選）：

- **x86 與 x64 皆支援（12 種）**：`version.dll`、`dinput8.dll`、`dinput.dll`、`dsound.dll`、`ddraw.dll`、`d3d9.dll`、`d3d11.dll`、`dxgi.dll`、`xinput1_3.dll`、`xinput1_4.dll`、`wininet.dll`、`winhttp.dll`
- **僅 x86 支援（1 種）**：`d3d8.dll`

## 環境需求

| 用途 | 需求 |
| --- | --- |
| 執行工具 | Windows 10／11、.NET Framework 4.8 |
| 安裝代理 | 發行包已內建所需元件，不需要編譯器或 Visual Studio |
| 開發者重建 | .NET Framework C# 編譯器（`csc.exe`）；重建原生 SFH 與代理範本另需 MSVC、MASM 與 Windows SDK |
| 目標程式 | 可分析的 x86／x64 Windows EXE；原漢化補丁須與遊戲架構（32／64 位元）相符 |

代理使用預先編譯的原生範本，安裝時填入補丁路徑並逐一核對本機系統 DLL 的 API 匯出。若此 Windows 版本沒有匹配範本，該入口不會列為可用選項；請改選其他候選入口或取得更新版本。

## 使用方式

下載並解壓縮發行包後：

1. 關閉遊戲及其啟動器，並先自行備份遊戲目錄。
2. 開啟 `PatchFontBridge.exe`，選擇（或拖放）遊戲 EXE；程式會自動分析可用載入入口。
3. 選擇**原漢化補丁 DLL**（切勿選成 SimpleFontHook 的 `winmm.dll`）。
4. 選擇漢化主代理放置位置（「與原漢化 DLL 同資料夾」要求該資料夾位於遊戲目錄內）。
5. 視需要切換至「字型與快捷鍵」分頁設定字型與開啟快捷鍵。預設保留漢化原字型；勾選「明確啟用字型替換」才會寫入字型替換設定。
6. 按「安裝到遊戲目錄」；若該遊戲已有安裝紀錄，按鈕會自動切換為「更新整合」。
7. 啟動遊戲，確認漢化與文字顯示正常，並回到工具確認載入狀態。

安裝時會自動寫入 `PickerShowOnStartup=0` 與 `PickerRequireGameWindow=1`。採用本專案修改版 SFH 時，預設選單快捷鍵為 **Ctrl+Alt+F10**（若被占用會依序回退至 `Insert`／`Pause`／`Scroll Lock`）；實際註冊結果請以 SFH 選單與 `FontHook.trace.log` 為準。

還原時請先關閉遊戲，再按「還原原 DLL」。若安裝後的 DLL 已被其他工具修改，工具會拒絕覆寫以保護檔案，需先人工檢查。

### 安裝檔案與目錄說明

| 名稱或路徑 | 用途 |
| --- | --- |
| `winmm.dll` | 與遊戲架構相符的 SimpleFontHook |
| `version.dll` 等入口 DLL | 產生的轉送代理或子資料夾根目錄橋接，名稱依分析結果決定 |
| `translation_patch_<編號>.dll` | 原漢化 DLL 的位元組副本，編號取自 SHA-256 雜湊前 8 碼 |
| `FontHook.ini` | SimpleFontHook 字型及選單快捷鍵設定（UTF-8） |
| `.WinmmProxyMaker/` | 建置紀錄、安裝清單（`install.xml`）及還原備份（`backups/`） |
| `<入口 DLL>.proxy.log` | 代理載入結果紀錄（含 `load_error` 與 `font_error`） |

為相容既有安裝，內部命名空間、安裝資料夾（`.WinmmProxyMaker/`）與舊清單名稱仍保留 `WinmmProxyMaker`。請勿自行刪除補丁副本或手動改動清單。

## SimpleFontHook 整合

上游專案：[SuQiandYing/SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook)。

內建 SFH 以本專案的 1.3.1 整合修改為基礎，包括：

- 可於 `FontHook.ini` 自訂選單快捷鍵（`PickerHotkeyVK`／`PickerHotkeyModifiers`）。
- 等待本進程出現可見遊戲視窗後才建立選單（`PickerRequireGameWindow=1`）。
- 字型探測與明確替換時使用原始 `CreateFontIndirectExW`，減少漢化補丁強制指定字型的干擾。
- 接受不含 `FontNameW` 的設定檔；啟動時隱藏選擇器不依賴快捷鍵註冊成功。

修改版原始碼位於 `vendor/SimpleFontHook/`，32／64 位元 DLL 已嵌入執行檔。`SimpleFontHook/` 保存建置輸入，`prebuilt/` 保存預編譯原生代理範本。這些元件皆隨來源儲存庫提供，一般使用者不必自行編譯。

若遊戲沒有另一份 `winmm.dll` 衝突，可直接依 [SimpleFontHook 上游說明](https://github.com/SuQiandYing/SimpleFontHook#readme) 使用該工具。

## 開發者建置與 CLI

一般使用者不需要以下步驟。儲存庫已包含 SFH DLL 與原生代理範本；僅重建 GUI／CLI 時執行：

```powershell
.\build.ps1
```

建置輸出為 `PatchFontBridge.exe`、`PatchFontBridge.Cli.exe` 及各自的 `.config`（由系統內建 `.NET Framework 4.x` 的 `csc.exe` 編譯）。

重建 SFH 需要 Visual Studio C++ Build Tools，執行 `.\build-font-hooks.ps1`。重新產生預編譯代理範本需要相同 C++ 環境：先執行 `.\build.ps1` 取得工具，再執行 `.\tools\prepare-proxies.ps1`，最後再次執行 `.\build.ps1` 將新範本嵌入執行檔。

代理支援表由建置環境的系統 DLL 匯出產生。不同 Windows 版本的系統 DLL 匯出可能存在差異，工具會在分析與建置階段逐一比對後才開放該入口。完整跨 Windows 版本相容性仍需持續確認。

發行時請保留 EXE 旁的 `.config`、授權與第三方聲明。建置輸入的 SHA-256 雜湊與系統資訊記錄於 [BUILD_INPUTS.json](BUILD_INPUTS.json)；SFH 來源為保留的本地修改快照，未固定上游 commit。完整儲存庫檔案導覽見 [CONTENTS.md](CONTENTS.md)。

### CLI 命令列用法

```powershell
.\PatchFontBridge.Cli.exe analyze "D:\Game\game.exe"
.\PatchFontBridge.Cli.exe analyze "D:\Game\game.exe" "D:\Game\patch\winmm.dll"
.\PatchFontBridge.Cli.exe build "D:\Game\game.exe" "D:\Game\patch\winmm.dll" version.dll "D:\Game\.WinmmProxyMaker\builds" --placement translation --original bak
.\PatchFontBridge.Cli.exe install "<產生的套件目錄>"
.\PatchFontBridge.Cli.exe status "D:\Game\game.exe"
.\PatchFontBridge.Cli.exe apply "D:\Game\game.exe" "D:\Game\preset.xml"
.\PatchFontBridge.Cli.exe restore "D:\Game\.WinmmProxyMaker\install.xml"
```

- `build` 指定的入口名稱須來自 `analyze` 分析結果；建置與安裝為兩個獨立步驟。
- `build` 支援選項：
  - `--placement root|patch|translation|dll`（預設 `root`；`dll` 為相容舊版保留選項）
  - `--original bak|delete`（預設 `bak`）
  - `--early`（啟用極早載入相容模式）
  - `--preset <preset.xml>`（建置時寫入字型與快捷鍵預設）

## 相容性與限制

- 代理顯示載入成功僅代表 DLL 已載入進程，不代表字型替換或文字編碼必然完全正確。
- 工具內的本機字型預覽無法完全重現每種遊戲引擎的實際渲染與描邊效果。
- 使用自訂字元映射（Custom Glyph Mapping）的漢化字型，替換成一般系統字型後可能出現錯字或缺字。
- 動態 `LoadLibrary` 載入、加殼保護、多進程啟動器及補丁自身的 Hook 順序皆可能影響結果。
- 資源掃描只會偵測補丁二進位內可辨識的靜態 `.ttf`／`.otf`／`.ttc` 檔名；其他腳本、封包資料與動態路徑仍需依原補丁說明保留。
- 預設「保留漢化原字型」模式不會主動清除既有 `FontHook.ini` 中已寫入的字型替換設定。

## 常見問題（FAQ）

<details>
<summary><code>translation_patch_&lt;編號&gt;.dll</code> 是什麼？可以自行刪除或改名嗎？</summary>

這是你選取的原漢化 DLL 的完整位元組副本，編號取自檔案 SHA-256 雜湊前 8 碼（舊版命名為 `wpm_payload_<雜湊>.dll`），用於版本識別與還原校驗。代理 DLL 會載入此副本來執行漢化邏輯，**請勿自行刪除或改名**。
</details>

<details>
<summary>為什麼選擇「漢化補丁」或子資料夾放置時，遊戲根目錄仍會出現入口 DLL？</summary>

Windows 遊戲執行時不會自動搜尋任意自訂子資料夾來載入系統 DLL。因此工具會在遊戲根目錄放入對應名稱的入口橋接 DLL，由它轉載位於子資料夾內的主代理與漢化副本，而 SimpleFontHook（`winmm.dll`）則固定留在遊戲根目錄。
</details>

<details>
<summary>預設快捷鍵 <code>Ctrl+Alt+F10</code> 被其他軟體占用怎麼辦？</summary>

可在「字型與快捷鍵」分頁點選快捷鍵欄位後按下其他組合鍵（支援 `Ctrl`／`Alt`／`Shift` 組合，系統保留鍵 `F12` 除外）。若設定的熱鍵註冊失敗，SFH 會自動依序回退嘗試 `Insert`、`Pause`、`Scroll Lock`，並將實際註冊結果記錄於 `FontHook.trace.log`，不會因此於啟動時彈出選單。
</details>

<details>
<summary>為什麼「套用到此遊戲」或「分發設定」無法套用？</summary>

為了避免對尚未確認運作正常的安裝寫入設定，工具會先檢查 `<主代理>.proxy.log` 的寫入時間與內容，確認出現 `load_error=0 font_error=0` 後才允許套用或分發字型設定。請先啟動遊戲一次，再回到工具套用設定（下次啟動遊戲生效）。
</details>

<details>
<summary>按下「還原原 DLL」時，會不會直接覆蓋我後來手動編輯的 <code>FontHook.ini</code>？</summary>

不會直接丟失。還原前工具會檢查每個檔案的 SHA-256 雜湊：若是 DLL 遭到其他工具修改，會中止還原以免誤刪；若是你在使用期間修改過 `FontHook.ini`，工具會先將該設定另存備份於 `.WinmmProxyMaker/backups/user-font-settings-*.ini`，再將原檔還原。
</details>

<details>
<summary>分析遊戲時顯示「沒有已支援的載入入口」或找不到想用的 DLL 怎麼辦？</summary>

僅當遊戲 EXE（或其同目錄靜態相依 DLL）靜態匯入工具支援的 13 種非 `KnownDLLs` 系統 DLL，且本機系統 DLL 匯出表與內建預編譯範本完全吻合時，該入口才會列入候選清單。若遊戲高度加殼或僅動態載入 DLL，目前無法透過靜態匯入分析建立代理。
</details>

## 回報問題

回報問題時請提供：工具版本、遊戲與補丁版本、x86／x64 架構、使用的代理入口與放置位置、重現步驟，以及去除個人路徑資訊後的代理日誌（`*.proxy.log`）、`FontHook.trace.log` 與相關設定。請勿上傳受版權保護的遊戲檔案或未獲授權的漢化補丁。

`tests/` 目錄提供隔離測試原始碼與 PowerShell 驗證腳本（`tests/verify.ps1`、`tests/verify-qol.ps1`），無法替代實際遊戲環境的相容性驗證。

## 授權與致謝

- PatchFontBridge 原創程式碼採用 [MIT License](LICENSE)。
- 感謝 SuQiandYing 維護 [SimpleFontHook](https://github.com/SuQiandYing/SimpleFontHook)（MIT 授權，副本獨立保留於 [licenses/SimpleFontHook-LICENSE.txt](licenses/SimpleFontHook-LICENSE.txt)）。
- 內建 SFH 使用 Microsoft Detours 4.0.1（授權見 [licenses/Detours-LICENSE.txt](licenses/Detours-LICENSE.txt)）。完整第三方元件與發行聲明請參閱 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

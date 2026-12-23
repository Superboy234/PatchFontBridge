# PatchFontBridge 1.5 設計

這份文件記錄 1.5 的架構決定與模組邊界。改動跨模組介面前先更新這裡。

## 目標

1. 載入入口不再依賴特定 Windows 版本的預編譯匯出表。
2. 漢化補丁在遊戲進入點之前載入，且不在 loader lock 內等待其他執行緒。
3. 安裝、更新、還原在檔案被短暫占用、中途失敗、檔案被他人改過時都有明確結果。
4. 降低防毒誤判：不再隨附加殼的 DLL。
5. 介面說清楚「會動到哪些檔案」與「為什麼不能用」。

## 模組

| 檔案 | 職責 |
| --- | --- |
| `src/Pe.cs` | PE 讀取：架構、靜態與延遲匯入、匯出 |
| `src/ProxyBuilder.cs`、`src/native/` | 由通用範本產生代理，寫出安裝套件 |
| `src/Analysis.cs` | 找出可用入口、跳過原因、漢化補丁候選 |
| `src/Integration.cs` | 安裝、更新、還原、載入狀態 |
| `src/Installation.cs`、`src/LegacyInstall.cs` | `install.xml` 的讀寫、路徑驗證與舊格式轉換 |
| `src/FileOps.cs` | 可重試的檔案操作、原子寫入、路徑範圍檢查 |
| `src/ProcessCheck.cs` | 檢查遊戲資料夾內是否有程式執行中 |
| `src/Profiles.cs` | 字型與快捷鍵設定、偏好 |
| `src/Cli.cs` | 命令列 |
| `src/Gui/` | Windows Forms 介面 |
| `src/Contracts.cs` | 跨模組共用型別 |
| `src/Localization.cs` | `L.T("中文", "English")` |
| `vendor/SimpleFontHook/`、`SimpleFontHook/` | SFH 原始碼與建置成品 |

## 通用代理範本

每個架構只有一個範本 DLL（`prebuilt/x86/proxy.dll`、`prebuilt/x64/proxy.dll`），內含固定數量的轉送 stub。安裝時工具讀取本機系統 DLL 的匯出表，把同名、同序號的匯出目錄寫進範本，因此匯出一定與這台電腦一致。

- stub 快速路徑只有一個間接跳躍，不動旗標與暫存器。
- 第一次呼叫某個匯出時才解析，解析可重入，不等待其他執行緒。
- 系統 DLL 缺少某個匯出時，只有實際呼叫它才會失敗。
- 對代理呼叫 `GetProcAddress` 時，得到的是 stub，不是 NULL。匯出表照抄系統 DLL，所以兩者只在「系統 DLL 自己列出、卻無法解析」的匯出上不同；目前只看到 x64 的 `uxtheme.dll` 有這種匯出。
- 範本不依賴 CRT，執行期緩衝區不放在遊戲執行緒的堆疊上。

## 啟動模式

| 模式 | 時機 |
| --- | --- |
| `Entry`（預設） | 行程初始化結束、進入點之前，在主執行緒上執行 |
| `Deferred` | 背景執行緒，行程初始化結束後 |
| `Early` | `DllMain` 內 |

代理若是在執行期間才被 `LoadLibrary` 載入，`Entry` 會退回 `Deferred`。

`Entry` 不會另外開執行緒。每條新執行緒都會先執行 EXE 的 TLS callback，而進入點之前遊戲的 CRT 還沒準備好，含有 `thread_local` 物件的遊戲會因此當掉。

平常執行行程初始化的就是主執行緒。若啟動遊戲的程式先讓另一條執行緒開跑，補丁會在那條執行緒上載入。

## 字型設定

`FontHook.ini` 是唯一的依據，遊戲內的選單也會改它。`install.xml` 裡的 `FontPreset` 只記錄安裝時選了什麼，不會用來蓋過檔案。

- 編輯是一組欄位（`FontFields`），不是整份設定。畫面顯示「檔案目前的內容＋編輯過的欄位」，寫入時也只把這些欄位疊到當下的檔案上，所以遊戲選單後來改的設定不會被蓋掉。
- 為某個遊戲編輯的設定，只會自動帶到還沒有 `FontHook.ini` 的遊戲；其他遊戲只提供選擇。
- 更新時若使用者沒有在工具裡改設定，檔案裡的字型與快捷鍵保持不變。
- 套用時只寫入和目前意思不同的項目，因為檔案能表達的比工具多（例如字重 500）。
- 關閉替換時，`EnableFontHook` 和所有字型開關都會寫成 0。只留下 `EnableFontHook=0` 不夠：遊戲內的選單會依其他開關重新計算它。

## 相容承諾

- `.WinmmProxyMaker/`、`install.xml` 的 `Format="2"`、1.1 至 1.4 的安裝都必須能還原與更新。
- 命名空間維持 `WinmmProxyMaker`。
- 一般使用者只需要 .NET Framework 4.8；`build.ps1` 只用系統內建的 `csc.exe`（C# 5）。

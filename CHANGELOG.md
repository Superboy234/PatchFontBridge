# 更新紀錄 / Changelog

每個版本先列中文，再列英文。`tools/package-release.ps1` 會把對應版本的段落當作發行說明，標題請維持 `## <版本>` 開頭。

## 1.5.0（2026-12-24）

### 中文

**載入入口與代理**

- 代理改由通用範本產生：安裝時讀取這台電腦的系統 DLL，寫入相同的匯出名稱與序號。不同 Windows 版本不再因為匯出表差異而少了入口。
- 支援的系統 DLL 由 13 種增加到 42 種，並支援延遲匯入。無法使用的入口會說明原因；遊戲資料夾已有其他 mod 的同名 DLL 時會提醒，不會自動選用。
- 新的預設啟動時機「進入點前」：漢化在主執行緒上、遊戲程式碼執行之前載入，不再和遊戲搶時間，也不在 loader lock 內等待其他執行緒。原本的背景執行緒與 `DllMain` 模式仍可選擇。
- 選擇子資料夾時只有漢化補丁的副本和字型放在裡面，不再需要第二個橋接 DLL。
- 子資料夾裡的漢化補丁如果需要遊戲資料夾中的 DLL，不論從哪裡啟動遊戲都找得到；網路路徑超過 260 個字元也能載入。
- 代理不依賴 CRT，不在遊戲的堆疊上放大型緩衝區；紀錄檔有大小上限，並包含時間與程式名稱。

**安裝與還原**

- 修正換遊戲後仍沿用上一個遊戲的漢化補丁，結果把錯的補丁裝進新遊戲的問題。
- 修正其他程式剛好在啟動或結束時，安裝、更新、還原偶爾以 `NullReferenceException` 失敗的問題；檢查執行中程式也快很多。
- 檔案被防毒軟體或尚未結束的程式短暫鎖住時會重試；寫入改為原子取代，中途斷電後可以繼續還原。
- 檔案被其他工具改過時可以強制還原，會先備份那些檔案。備份遺失時會從 `.bak` 或相同內容的檔案找回。
- 遊戲資料夾移動後仍可還原；紀錄中的路徑若離開遊戲資料夾會被拒絕。
- 更新時沿用原本的入口、位置、啟動時機與原檔處理方式，並保留在遊戲內改過的字型設定；更新失敗會回到原本的安裝。
- 還原時如果原本的漢化 DLL 已經不在了，會把安裝的那份副本留在 `.WinmmProxyMaker/backups/`。
- 工具讀取系統字碼頁（例如 Big5）的 `FontHook.ini` 時，結果和 SimpleFontHook 一致；寫入時整份轉成 UTF-8，字型名稱不會變成亂碼。
- 關閉「替換字型」會真的停用 `FontHook.ini` 裡的字型替換；以前只是不寫入新設定，原本開著的替換仍然有效。
- 套用字型設定時只改有變動的項目，`FontHook.ini` 裡的其他設定（例如行距或 500 的字重）維持原樣。
- 載入失敗時說明可能原因，例如缺少相依 DLL、被防毒軟體隔離或被 Windows 安全性原則封鎖。
- 遊戲放在 Program Files 之類一般程式不能寫入的資料夾時，以系統管理員身分安裝後也能確認載入結果。

**介面**

- 重新設計安裝、字型與說明三個頁面：自動尋找漢化補丁，安裝、更新、還原前列出每個檔案的變動。
- 安裝的檔案不見了（通常是被防毒軟體隔離），或安裝紀錄暫時讀不到時，會說明原因和下一步，不再當成沒有安裝。
- 分析與檔案操作都在背景執行，視窗不再卡住。支援鍵盤操作、螢幕閱讀器名稱、高對比與多螢幕 DPI。

**命令列**

- 新增一步完成的 `install <遊戲.exe>`、`list`、`help`、`version`，以及 `--dry-run`、`--force`、`--startup`、`--json`、`--lang`。1.4 的命令仍然可用。
- 輸出在任何主控台字碼頁都正確，重新導向時為 UTF-8。不帶參數執行會顯示說明，不再開啟視窗。結束碼 2 代表用法錯誤。

**SimpleFontHook**

- 更新到上游 2.9，本地修改改為獨立的補丁檔。
- 上游為了避免部分 KiriKiri 遊戲當掉，不再預設替換它們的預渲染（TFT）文字。更新後如果這類文字不再換字型，請在 `FontHook.ini` 的 `[FontHook]` 加上 `KrkrDisablePrerenderedFonts=1`。
- DLL 不再使用 UPX 加殼。先前版本內建的加殼 DLL 曾被 Microsoft Defender 標記並隔離。
- `FontHook.ini` 可以是 UTF-8、UTF-16 或系統字碼頁；紀錄檔有大小上限；過長的紀錄訊息不再讓遊戲中止。
- 沒有遊戲視窗時會釋放選單快捷鍵；關閉選單視窗只會隱藏它。

**建置與測試**

- 每次推送都會在 Windows Server 2022 與 2025 上建置並執行全部測試，同時記錄該版本 Windows 的系統 DLL 匯出表。
- 發行包改由 GitHub Actions 建置，附上 SHA-256 與建置來源證明（build provenance）；先建立草稿，由維護者確認後才發布。
- 同一份原始碼重複建置會得到相同的執行檔，`build.ps1` 可在 Windows PowerShell 5.1 與 PowerShell 7、任意目前目錄、含空白或中日韓文字的路徑下執行。
- 發行包的 `BUILD_INPUTS.json` 在打包時依實際檔案重新計算雜湊，並記錄來源 commit。
- 發行包新增英文說明 `README.en.md`。
- 測試失敗時會印出工具本身的完整訊息；修正 `tests/verify.ps1` 在日文系統的 Windows PowerShell 5.1 無法解析的問題。

### English

**Entry DLLs and proxies**

- Proxies are generated from one template: installing reads the system DLL on this computer and writes the same export names and ordinals. Entry DLLs no longer disappear because another Windows version exports something different.
- 42 supported system DLLs instead of 13, and delay-loaded imports are recognized. Entry DLLs that cannot be used are listed with the reason. If another mod already uses the name, you are told and it is never chosen automatically.
- New default load time, "before the entry point": the patch loads on the main thread before any game code runs. It no longer races with the game, and nothing waits for another thread inside the loader lock. The background thread and `DllMain` modes remain available.
- With a subfolder, only the copy of the patch and its fonts go there; a second bridge DLL is no longer needed.
- A patch in a subfolder finds the DLLs it needs in the game folder wherever the game is started from, and network paths of 260 characters or more work.
- The proxy does not depend on the CRT and keeps no large buffers on the game's stack. Its log has a size limit and records the time and the program.

**Installing and restoring**

- Fixed: after switching to another game, the previous game's patch stayed selected and was installed into the new game.
- Fixed: installing, updating and restoring occasionally failed with a `NullReferenceException` when some other program was starting or exiting. The check for running programs is also much faster.
- Files briefly locked by antivirus software or an exiting program are retried. Files are replaced atomically, and an interrupted operation can still be restored.
- Files changed by another tool can be restored by force; they are backed up first. A lost backup is recovered from the `.bak` file or an identical copy.
- A game folder can be moved and still be restored. Recorded paths that leave the game folder are refused.
- Updating keeps the entry DLL, location, load time, treatment of the original file and font settings changed in the game. If it fails, the previous installation comes back.
- If the original patch DLL is gone when you restore, the installed copy of it is kept in `.WinmmProxyMaker/backups/`.
- A `FontHook.ini` in the system code page, such as Big5, is read the way SimpleFontHook reads it, and is converted to UTF-8 as a whole when written, so font names are not garbled.
- Switching off "replace font" really disables the replacement in `FontHook.ini`. Before, it only wrote nothing new, and a replacement that was on stayed on.
- Applying font settings changes only what differs. Everything else in `FontHook.ini`, such as line spacing or a weight of 500, stays as it is.
- A failed load is explained, for example by a missing dependency, a quarantined file or a Windows security policy.
- For a game in a folder that ordinary programs cannot write to, such as Program Files, the load result can be confirmed after an installation as administrator.

**Interface**

- New install, font and help pages. The patch is found automatically, and every file change is listed before installing, updating or restoring.
- When installed files are missing, usually because antivirus software quarantined them, or the installation record cannot be read for a moment, the tool says why and what to do next instead of treating the game as not installed.
- Analysis and file operations run in the background, so the window no longer freezes. Keyboard use, screen reader names, high contrast and per-monitor DPI are supported.

**Command line**

- New: one-step `install <game.exe>`, `list`, `help`, `version`, and `--dry-run`, `--force`, `--startup`, `--json`, `--lang`. The commands of 1.4 still work.
- Output is correct in any console code page and UTF-8 when redirected. Running without arguments prints the help instead of opening a window. Exit code 2 means wrong usage.

**SimpleFontHook**

- Updated to upstream 2.9; local changes are now separate patch files.
- Upstream no longer replaces the prerendered (TFT) text of KiriKiri games by default, because some of them crashed. If such text stops changing its font after the update, add `KrkrDisablePrerenderedFonts=1` to `[FontHook]` in `FontHook.ini`.
- The DLLs are no longer packed with UPX. Microsoft Defender had flagged and quarantined a packed DLL bundled with an earlier version.
- `FontHook.ini` can be UTF-8, UTF-16 or in the system code page. The log has a size limit, and very long messages no longer end the game.
- The menu hotkey is released while the game has no window, and closing the menu window only hides it.

**Build and tests**

- Every push is built and tested on Windows Server 2022 and 2025, and the export tables of that Windows version's system DLLs are recorded.
- Release packages are built by GitHub Actions with SHA-256 sums and a build provenance attestation. The workflow creates a draft; a maintainer reviews and publishes it.
- Building the same sources again gives identical executables. `build.ps1` runs in Windows PowerShell 5.1 and PowerShell 7, from any current directory, and in folders with spaces or CJK characters in their names.
- `BUILD_INPUTS.json` in the package lists hashes computed from the files actually packaged and records the source commit.
- The package now includes the English guide `README.en.md`.
- Failing tests print the tool's complete output. `tests/verify.ps1` could not be parsed by Windows PowerShell 5.1 on Japanese systems; this is fixed.

## 1.4（預覽版 / preview，2026-10-10）

### 中文

- 首次公開發行。專案由 `WinmmProxyMaker` 改名為 PatchFontBridge；內部名稱與 `.WinmmProxyMaker/` 資料夾維持不變，以相容既有安裝。
- 內建 x86／x64 的 SimpleFontHook 修改版與 25 個預先編譯的代理範本，安裝時不再需要 Visual Studio 或 C++ Build Tools。
- 安裝前逐一核對代理與本機系統 DLL 的匯出名稱與序號，不一致的入口不會列出。
- 代理可放在遊戲根目錄、原補丁資料夾或「漢化補丁」資料夾；使用子資料夾時，根目錄另放一個橋接 DLL。
- 安裝前備份並記錄每個檔案的 SHA-256，支援更新整合與還原。
- 預設保留漢化補丁原本的字型，並設定 `PickerShowOnStartup=0`。
- 已知限制：發行時尚未在真實遊戲與其他 Windows 版本上驗證預先編譯的代理。

### English

- First public release. The project was renamed from `WinmmProxyMaker` to PatchFontBridge; internal names and the `.WinmmProxyMaker/` folder stay the same so that existing installations keep working.
- Bundles a modified SimpleFontHook for x86 and x64 and 25 precompiled proxy templates. Installing no longer needs Visual Studio or the C++ Build Tools.
- Compares every export name and ordinal of a proxy with this computer's system DLL before installing; hosts that do not match are not offered.
- The proxy can live in the game folder, next to the original patch, or in a `漢化補丁` folder. With a subfolder, a bridge DLL is placed in the game folder.
- Backs up files and records their SHA-256 before installing; supports updating and restoring.
- Keeps the patch's own font by default and sets `PickerShowOnStartup=0`.
- Known limitation: when released, the precompiled proxies had not been verified with real games or on other Windows versions.

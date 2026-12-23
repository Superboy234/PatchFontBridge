# 更新紀錄 / Changelog

每個版本先列中文，再列英文。`tools/package-release.ps1` 會把對應版本的段落當作發行說明，標題請維持 `## <版本>` 開頭。

## 1.5.0（未發布 / unreleased）

### 中文

**建置與測試**

- 每次推送都會在 Windows Server 2022 與 2025 上建置並執行全部測試，同時記錄該版本 Windows 的系統 DLL 匯出表。
- 發行包改由 GitHub Actions 建置，附上 SHA-256 與建置來源證明（build provenance）；先建立草稿，由維護者確認後才發布。
- 同一份原始碼重複建置會得到相同的執行檔，`build.ps1` 可在 Windows PowerShell 5.1 與 PowerShell 7、任意目前目錄、含空白或中日韓文字的路徑下執行。
- 發行包的 `BUILD_INPUTS.json` 在打包時依實際檔案重新計算雜湊，並記錄來源 commit。
- 發行包新增英文說明 `README.en.md`。
- 測試失敗時會印出工具本身的完整訊息；修正 `tests/verify.ps1` 在日文系統的 Windows PowerShell 5.1 無法解析的問題。

### English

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

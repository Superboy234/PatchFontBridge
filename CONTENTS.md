# 儲存庫內容

使用者只需要[發行包](https://github.com/Superboy234/PatchFontBridge/releases)，不需要這裡的建置工具。內部名稱 `WinmmProxyMaker` 為了相容既有安裝而保留。

| 路徑 | 內容 |
| --- | --- |
| `README.md`、`README.en.md` | 使用說明 |
| `CHANGELOG.md` | 更新紀錄，也是發行說明的來源 |
| `docs/` | 設計文件 |
| `LICENSE`、`THIRD_PARTY_NOTICES.md`、`licenses/` | 本專案與第三方授權 |
| `src/`、`assets/` | 圖形介面、命令列工具與介面素材 |
| `SimpleFontHook/` | 內嵌的 x86／x64 SFH DLL |
| `vendor/SimpleFontHook/` | 對應的 SFH 修改版原始碼與建置依賴 |
| `prebuilt/` | 內嵌的 x86／x64 通用代理範本（原始碼在 `src/native/`） |
| `BUILD_INPUTS.json` | 內嵌 DLL 的 SHA-256 與來源；更換 DLL 時要一起更新，`tests/repo/verify-scripts.ps1` 會核對 |

## 腳本

所有腳本都能在 Windows PowerShell 5.1 與 PowerShell 7 執行。

| 腳本 | 用途 |
| --- | --- |
| `build.ps1` | 建置兩個執行檔，只需要 Windows 內建的 .NET Framework |
| `build-font-hooks.ps1` | 由原始碼重建 SFH（需要 C++ Build Tools） |
| `tools/build-templates.ps1` | 由 `src/native/` 重建代理範本（需要 C++ Build Tools） |
| `tools/update-build-inputs.ps1` | 更換內嵌 DLL 後更新 `BUILD_INPUTS.json` |
| `tools/package-release.ps1` | 產生發行包 |
| `make-icon.ps1` | 重新產生圖示 |
| `tests/run-all.ps1` | 執行全部測試（需要 C++ Build Tools）；`-Only <名稱>` 只跑部分 |

## 測試

`tests/run-all.ps1` 會執行 `verify.ps1`、`verify-qol.ps1` 與每個 `tests/<資料夾>/verify-*.ps1`，新增測試時放進資料夾即可，不必登記。每個腳本在獨立的行程執行，失敗時以非零代碼結束。環境變數 `PFB_TEST_FIXTURES` 指向已編譯的測試程式，要保留的檔案（例如截圖）寫到 `PFB_TEST_RESULTS`。

## 自動化

| 工作流程 | 時機 | 內容 |
| --- | --- | --- |
| `.github/workflows/ci.yml` | 推送、pull request | 在 Windows Server 2022 與 2025 建置、測試、打包；由原始碼重建原生 DLL 並與儲存庫內的版本比對 |
| `.github/workflows/release.yml` | 標籤 `v*` | 建置、測試、打包，建立**草稿**發行；修改發行流程時只演練，不建立發行 |

發行步驟：更新 `src/AppInfo.cs` 的版本與 `CHANGELOG.md`，合併後推送標籤 `v<版本>`，等工作流程完成，再到 Releases 頁面檢查草稿並手動發布。

# SimpleFontHook 來源與本地修改

- 上游：https://github.com/SuQiandYing/SimpleFontHook
- 基準 commit：`db1d4247d1fb310ccb6e0a96de18dab7e9251ed7`（2026-12-01，2.9 版加上授權檔更新）
- 前一份快照的基準：`ef4f4bb`（2026-09-18，2.6 版）
- 授權：MIT，見 `LICENSE.txt`；Detours 4.0.1 見 `Detours-LICENSE.txt`

此目錄等於基準 commit 依序套用 `patches/` 內的補丁，但不含以下上游檔案：
`Release/`、`x64/`、`tools/upx/`、`pack_release.bat`、`build_*.bat`、`*.vcxproj.user`。
`Detours-LICENSE.txt`、`UPSTREAM.md`、`.gitattributes` 與 `patches/` 是本專案加入的。

## 本地修改

| 補丁 | 內容 |
| --- | --- |
| 0001 | 替換字型與探測字型經由原始的 `CreateFontIndirectExW` 建立，漢化補丁攔截 `CreateFont*` 時不受影響 |
| 0002 | `PickerHotkeyVK`、`PickerHotkeyModifiers`、`PickerRequireGameWindow`；`PickerShowOnStartup=0` 必定隱藏啟動；記錄快捷鍵與 Hook 提交結果；標題顯示行程名稱與 PID |
| 0003 | `Directory.Build.targets`：不加殼、靜態 CRT、可重現建置、檢查碼；版本資源；x64 匯出與系統 DLL 的名稱及序號一致 |
| 0004 | 沒有遊戲視窗時釋放快捷鍵、重新出現時再註冊；關閉選擇器視窗只會隱藏；等待視窗時降低輪詢頻率；修正快捷鍵名稱緩衝區過小 |
| 0005 | 過長的日誌訊息改為截斷（原本會終止行程）；限制 `FontHook.trace.log` 大小 |
| 0006 | `FontHook.ini` 可為 UTF-8、UTF-16 或系統字碼頁；檢查讀取結果；以暫存檔取代方式寫入 |
| 0007 | 同一行程只有第一份 DLL 安裝 Hook；安裝後固定模組；`CreateFontIndirectA` 使用寬字元字型名稱 |
| 0008 | 上述選項的說明 |

省略 `FontNameW` 的設定檔由上游自 c6098a8 起支援，舊的本地版本已移除。

## 已知限制

- 上游 `winmm_proxy.h` 的 x64 匯出轉送到固定路徑 `C:\Windows\System32\winmm.dll`，本專案沿用。
  Windows 不在 `C:\Windows` 時 x64 版無法使用；x86 版在執行時查詢系統目錄，沒有此限制。
- 沒有啟用 Control Flow Guard：引擎轉接程式會呼叫以特徵碼找到的函式，它們不是有效的 CFG 目標。

## 重建此目錄

```sh
git clone https://github.com/SuQiandYing/SimpleFontHook sfh && cd sfh
git config core.autocrlf false
git checkout -B patchfontbridge <基準 commit>
git am --keep-cr <本專案>/vendor/SimpleFontHook/patches/*.patch
```

上游檔案的行尾不一致，`--keep-cr` 與 `core.autocrlf=false` 都是必要的。
更新上游時在此分支執行 `git rebase <新 commit>`，再以下列指令重新產生補丁：

```sh
git format-patch --zero-commit --no-signature --no-stat -o <輸出目錄> <新 commit>
```

最後把工作樹複製到此目錄（排除上面列出的檔案），執行 `build-font-hooks.ps1`
與 `tests/sfh/verify-sfh.ps1`，並更新此檔案與 `BUILD_INPUTS.json`。

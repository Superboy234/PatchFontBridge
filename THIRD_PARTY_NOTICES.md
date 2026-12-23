# 第三方元件聲明

## SimpleFontHook

- 專案：https://github.com/SuQiandYing/SimpleFontHook
- 上游維護者：SuQiandYing
- 用途：提供遊戲進程內的字型 Hook、選單與設定持久化；本工具將 x86／x64 DLL 嵌入建置產物。
- 版本：2.9，上游 commit `db1d424`（2026-12-01），加上本地修改。
- 授權：MIT；完整文字見 [licenses/SimpleFontHook-LICENSE.txt](licenses/SimpleFontHook-LICENSE.txt)，取自同一 commit 的 `LICENSE.txt`。

本地修改清單、對應補丁與重建方式見 [vendor/SimpleFontHook/UPSTREAM.md](vendor/SimpleFontHook/UPSTREAM.md)；DLL 雜湊記錄於 BUILD_INPUTS.json。這些修改不應歸為上游版本的保證功能。本專案與上游獨立維護。

內建的 DLL 是連結器直接輸出的檔案，沒有加殼或壓縮。

### 含 SFH 的發行包

發行者應保留實際使用之 SFH 版本附帶的著作權與 MIT 授權文字，記錄來源 commit／版本、DLL 雜湊與本地修改。建議隨包提供對應的修改版原始碼或可取得的來源，讓使用者可以重建。

此處的本專案 MIT 授權不取代第三方授權，也不涵蓋使用者提供的遊戲、字型或漢化補丁。

## Microsoft Detours

SFH DLL 靜態連結 Microsoft Detours 4.0.1（MIT）。來源：https://github.com/microsoft/Detours；授權見 [licenses/Detours-LICENSE.txt](licenses/Detours-LICENSE.txt)。

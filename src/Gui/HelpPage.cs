using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>Short sections to scan: the files of the current game, the steps, and common questions.</summary>
sealed class HelpPage : Page {
    readonly Box files, rows;
    readonly TextBlock filesIntro;
    readonly ActionButton openFolder, openProxyLog, openFontLog;
    string shownFiles;

    public HelpPage(UiContext ui, MainForm main) : base(ui, main, "help") {
        Box steps = Section(L.T("三個步驟", "Three steps"));
        Step(steps, "1", L.T("選擇遊戲 EXE 和漢化補丁 DLL", "Choose the game EXE and the patch DLL"), L.T("可以拖放到視窗。漢化補丁通常會自動找到。", "You can drop them on the window. The patch is usually found automatically."));
        Step(steps, "2", L.T("檢查並安裝", "Review and install"), L.T("先看清楚會動到哪些檔案，再確認。原檔都會備份。", "See which files will change, then confirm. Every original is backed up."));
        Step(steps, "3", L.T("啟動一次遊戲", "Start the game once"), L.T("工具會讀取代理記錄，告訴你漢化和 SimpleFontHook 有沒有載入成功。", "The tool reads the proxy log and tells you whether the patch and SimpleFontHook were loaded."));

        files = Section(L.T("這個遊戲的檔案", "Files of this game"));
        filesIntro = files.Add(TextBlock.Body(ui, ""));
        rows = files.Add(Box.Column(ui, 6));

        Box questions = Section(L.T("常見問題", "Common questions"));
        Question(questions, L.T("沒有可用的載入入口怎麼辦？", "What if there is no usable entry DLL?"),
            L.T("漢化要靠遊戲本來就會載入的系統 DLL 帶進去。如果選到的是啟動器，請改選遊戲本體的 EXE。加殼的遊戲，或執行時才載入 DLL 的遊戲，目前不支援。", "The patch needs a system DLL that the game loads anyway. If you chose a launcher, choose the EXE of the game itself. Packed games and games that load their DLLs only at run time are not supported."));
        Question(questions, L.T("安裝後遊戲打不開，或沒有漢化", "The game does not start, or is not translated"),
            L.T("先看安裝頁顯示的原因。可以在進階選項換一個載入入口或啟動時機，再按「更新整合」。還是不行就按「還原」，遊戲會回到安裝前的狀態。", "Check the reason on the Install page first. Under Advanced options, try another entry DLL or load time and choose Update. If that does not help, Restore returns the game to its previous state."));
        Question(questions, L.T("translation_patch_<編號>.dll 是什麼？", "What is translation_patch_<number>.dll?"),
            L.T("它是漢化補丁的完整副本，編號來自檔案內容。代理會載入它，請不要刪除或改名。舊版的檔名是 wpm_payload_<編號>.dll。", "An exact copy of the localization patch; the number comes from its content. The proxy loads it, so do not delete or rename it. Older versions called it wpm_payload_<number>.dll."));
        Question(questions, L.T("放在子資料夾，為什麼遊戲資料夾還有 DLL？", "Why is there still a DLL in the game folder when I chose a subfolder?"),
            L.T("遊戲只會在自己的資料夾找 DLL，所以那裡一定要有一個入口橋接，由它轉到子資料夾。SimpleFontHook 也固定放在遊戲資料夾。", "The game only looks for DLLs in its own folder, so a bridge has to stay there and lead to the subfolder. SimpleFontHook always stays in the game folder too."));
        Question(questions, L.T("備份和設定放在哪裡？", "Where are backups and settings?"),
            L.T("字型設定是遊戲資料夾的 FontHook.ini。安裝紀錄和備份都在遊戲資料夾的 .WinmmProxyMaker，還原時要用到，請不要刪除。", "Font settings are in FontHook.ini in the game folder. The installation record and all backups are in .WinmmProxyMaker in the same folder. Restoring needs them, so do not delete it."));
        Question(questions, L.T("快捷鍵沒有反應", "The hotkey does nothing"),
            L.T("可能被其他程式占用。這時會依序改用 Insert、Pause、Scroll Lock；字型頁會顯示上次實際註冊的按鍵。", "Another program may be using it. Insert, Pause and Scroll Lock are then tried in turn; the Font page shows the key that was registered in the last run."));
        Question(questions, L.T("還原會刪掉什麼？", "What does restoring remove?"),
            L.T("只移除本工具裝進去的檔案，並放回安裝前的原檔。如果有檔案後來被改過，會先問你要不要備份。漢化補丁自帶的字型、腳本和資料檔不會動到。", "Only the files this tool installed; the originals return. If a file was changed since, you are asked whether to back it up first. Fonts, scripts and data that came with the patch are not touched."));

        openFontLog = Link("openFontLog", L.T("SimpleFontHook 記錄", "SimpleFontHook log"), main.OpenFontLog);
        openProxyLog = Link("openProxyLog", L.T("代理記錄", "Proxy log"), main.OpenProxyLog);
        openFolder = Link("openFolder", L.T("開啟遊戲資料夾", "Open game folder"), main.OpenGameFolder);
        BarText.Set("PatchFontBridge " + AppInfo.Version, Tone.Neutral);
    }

    Box Section(string title) {
        Box card = Content.Add(Box.NewCard(Ui, 12));
        card.Add(TextBlock.Heading(Ui, title));
        return card;
    }

    void Step(Box parent, string number, string title, string text) {
        Box row = parent.Add(Box.Row(Ui, 12));
        row.AlignTop = true;
        row.Add(new TextBlock(Ui, number, Ui.Heading), Ui.S(14)).Set(number, Tone.Info);
        Box column = row.Add(Box.Column(Ui, 2), Box.Fill);
        column.Add(new TextBlock(Ui, title, Ui.BodyBold));
        column.Add(TextBlock.Hint(Ui, text));
    }

    void Question(Box parent, string question, string answer) {
        Box column = parent.Add(Box.Column(Ui, 3));
        column.Add(new TextBlock(Ui, question, Ui.BodyBold));
        column.Add(TextBlock.Hint(Ui, answer));
    }

    ActionButton Link(string name, string text, Action open) {
        var button = Bar.Add(new ActionButton(Ui, text, ButtonKind.Secondary) { Name = name });
        button.Click += delegate { open(); };
        return button;
    }

    protected override void RenderPage(GameSession s) {
        bool installed = s.Install.Installed && s.Record != null;
        filesIntro.Set(s.GamePath.Length == 0 ? L.T("選擇遊戲後，這裡會列出每個檔案的用途。", "Choose a game to see what each of its files is for.")
            : installed ? s.Root : L.T("還沒安裝。按「檢查並安裝」時會先列出所有會變動的檔案。", "Not installed yet. “Review and install” lists every file that will change."), Tone.Neutral);
        string now = !installed ? "" : string.Join("\n", s.Record.Files.Select(f => f.Relative + "|" + f.Role));
        if (now != shownFiles) {
            shownFiles = now;
            rows.Clear();
            if (installed) foreach (RecordedFile file in s.Record.Files) {
                Box row = rows.Add(Box.Row(Ui, 16));
                row.AlignTop = true;
                row.Add(new TextBlock(Ui, file.Relative, Ui.Mono), Box.Fill);
                row.Add(TextBlock.Hint(Ui, file.Role), Box.Fill);
            }
        }
        files.Show(rows, installed);
        openFolder.Enabled = s.IsSettled;
        openProxyLog.Enabled = installed && s.Record.LastRun != null;
        openFontLog.Enabled = s.IsSettled && File.Exists(Path.Combine(s.Root, "FontHook.trace.log"));
    }
}
}

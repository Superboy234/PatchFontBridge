using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>Choose a game and its patch, see what state they are in, and do the next sensible thing.</summary>
sealed class InstallPage : Page {
    sealed class Choice {
        public string Value, Text;
        public override string ToString() { return Text; }
    }

    public readonly PathBox GameBox, PatchBox;
    readonly Field patchField, gameField;
    readonly TextBlock gameHint, patchHint, fontSummary, hostHint, originalHint;
    readonly ActionButton browseGame, browsePatch, recent, analyzeAgain, otherPatches, changeFont, advancedToggle;
    readonly ActionButton primary, update, launch, restore;
    readonly Banner banner;
    readonly Box options, advanced, logCard;
    readonly FlatCombo placement, host, original;
    readonly RadioOption[] startup;
    readonly TextBox log;
    Action primaryAction = delegate { };
    bool rendering;

    static readonly StartupMode[] Modes = { StartupMode.Entry, StartupMode.Deferred, StartupMode.Early };

    public InstallPage(UiContext ui, MainForm main) : base(ui, main, "install") {
        // Files
        Box files = Content.Add(Box.NewCard(ui, 6));
        GameBox = new PathBox(ui) { Name = "game", AccessibleName = L.T("遊戲 EXE 的路徑", "Path of the game EXE") };
        browseGame = Button("browseGame", L.T("選擇…", "Browse…"), ButtonKind.Secondary, main.BrowseGame);
        browseGame.AccessibleName = L.T("選擇遊戲 EXE", "Browse for the game EXE");
        gameField = new Field(ui, GameBox);
        AddRow(files, L.T("遊戲 EXE", "Game EXE"), gameField, browseGame);
        Box gameLine = AddBelow(files, Box.Row(ui, 4));
        gameHint = gameLine.Add(TextBlock.Hint(ui, ""), Box.Fill);
        recent = gameLine.Add(Button("recent", L.T("最近的遊戲", "Recent games"), ButtonKind.Quiet, delegate { main.ShowRecentMenu(recent); }));
        analyzeAgain = gameLine.Add(Button("analyzeAgain", L.T("重新分析", "Analyze again"), ButtonKind.Quiet, main.AnalyzeAgain));

        PatchBox = new PathBox(ui) { Name = "patch", AccessibleName = L.T("漢化補丁 DLL 的路徑", "Path of the localization patch DLL") };
        browsePatch = Button("browsePatch", L.T("選擇…", "Browse…"), ButtonKind.Secondary, main.BrowsePatch);
        browsePatch.AccessibleName = L.T("選擇漢化補丁 DLL", "Browse for the localization patch DLL");
        patchField = new Field(ui, PatchBox);
        Box patchRow = AddRow(files, L.T("漢化補丁 DLL", "Patch DLL"), patchField, browsePatch);
        patchRow.Padding = new Padding(0, ui.S(6), 0, 0);
        Box patchLine = AddBelow(files, Box.Row(ui, 4));
        patchHint = patchLine.Add(TextBlock.Hint(ui, ""), Box.Fill);
        otherPatches = patchLine.Add(Button("otherPatches", "", ButtonKind.Quiet, delegate { main.ShowPatchMenu(otherPatches); }));

        // State
        banner = Content.Add(new Banner(ui));

        // Options
        options = Content.Add(Box.NewCard(ui, 10));
        placement = Combo("placement", L.T("放置位置", "Install into"));
        placement.SelectedIndexChanged += delegate { if (!rendering && placement.SelectedItem != null) main.ChoosePlacement(((Choice)placement.SelectedItem).Value); };
        AddRow(options, L.T("放置位置", "Install into"), placement, null);
        changeFont = Button("changeFont", L.T("變更…", "Change…"), ButtonKind.Quiet, delegate { main.SelectPage(1); });
        changeFont.AccessibleName = L.T("變更字型與快捷鍵", "Change font and hotkey");
        fontSummary = TextBlock.Body(ui, "").OneLine();
        AddRow(options, L.T("字型", "Font"), fontSummary, changeFont);
        advancedToggle = options.Add(Button("advanced", L.T("進階選項", "Advanced options"), ButtonKind.Quiet, main.ToggleAdvanced), Box.Natural);
        advancedToggle.Flush = true;

        advanced = options.Add(Box.Column(ui, 6));
        host = Combo("host", L.T("載入入口", "Entry DLL"));
        host.SelectedIndexChanged += delegate { if (!rendering && host.SelectedItem != null) main.ChooseHost(((Choice)host.SelectedItem).Value); };
        AddRow(advanced, L.T("載入入口", "Entry DLL"), host, null);
        hostHint = AddBelow(advanced, TextBlock.Hint(ui, ""));
        original = Combo("original", L.T("原漢化 DLL 的處理方式", "What happens to the original patch DLL"));
        original.Items.Add(new Choice { Value = "bak", Text = L.T("改名為 .bak，留在原處（建議）", "Rename to .bak and keep it there (recommended)") });
        original.Items.Add(new Choice { Value = "delete", Text = L.T("移除，只留還原用的備份", "Remove it, keep only the restore backup") });
        original.SelectedIndexChanged += delegate { if (!rendering && original.SelectedItem != null) main.ChooseOriginalMode(((Choice)original.SelectedItem).Value); };
        AddRow(advanced, L.T("原漢化 DLL", "Original patch"), original, null).Padding = new Padding(0, ui.S(6), 0, 0);
        originalHint = AddBelow(advanced, TextBlock.Hint(ui, L.T("只影響遊戲資料夾內的原檔。兩種方式都能用「還原」完整復原。", "Only affects an original inside the game folder. Restoring undoes either choice.")));
        startup = new[] {
            Startup(L.T("進入點前（建議）", "Before the entry point (recommended)"), L.T("遊戲程式碼開始執行前，先在主執行緒載入漢化。", "Loads the patch on the main thread before any game code runs.")),
            Startup(L.T("背景執行緒", "Background thread"), L.T("遊戲啟動時同時載入，不會擋住遊戲，但漢化可能晚一點才生效。", "Loads while the game starts. Never blocks the game, but the patch may take effect a little late.")),
            Startup(L.T("DllMain 內", "Inside DllMain"), L.T("最早的時機。只有補丁必須搶在其他 DLL 之前時才用，可能讓遊戲卡在啟動。", "The earliest moment. Only for patches that must come before other DLLs; the game may hang at startup."))
        };
        Box modes = Box.Column(ui, 2);
        foreach (RadioOption option in startup) modes.Add(option);
        Box modeRow = AddRow(advanced, L.T("啟動時機", "Load time"), modes, null);
        modeRow.AlignTop = true;
        modeRow.Padding = new Padding(0, ui.S(6), 0, 0);

        // Log
        logCard = Content.Add(Box.NewCard(ui, 8));
        logCard.Add(TextBlock.Heading(ui, L.T("操作記錄", "Activity")));
        log = new TextBox { Name = "log", Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, AccessibleName = L.T("操作記錄", "Activity log") };
        log.HandleCreated += delegate { Native.DarkScrollBars(log.Handle, ui.Theme.Dark && !ui.Theme.HighContrast); };
        log.SizeChanged += delegate { FitLogScrollBar(); };
        logCard.Add(new Field(ui, log, 100));

        // Actions, the main one last (right)
        BarText.AsPath();
        restore = Bar.Add(Button("restore", L.T("還原…", "Restore…"), ButtonKind.Secondary, main.Restore));
        update = Bar.Add(Button("update", L.T("更新整合…", "Update…"), ButtonKind.Secondary, main.Install));
        launch = Bar.Add(Button("launch", L.T("啟動遊戲", "Start game"), ButtonKind.Secondary, main.LaunchGame));
        primary = Bar.Add(Button("primary", "", ButtonKind.Primary, delegate { primaryAction(); }));

        GameBox.TextChanged += delegate { if (!rendering) main.ChooseGame(GameBox.Text); };
        PatchBox.TextChanged += delegate { if (!rendering) main.ChoosePatch(PatchBox.Text); };
    }

    ActionButton Button(string name, string text, ButtonKind kind, Action click) {
        var button = new ActionButton(Ui, text, kind) { Name = name };
        button.Click += delegate { click(); };
        return button;
    }

    FlatCombo Combo(string name, string accessibleName) { return new FlatCombo(Ui, false) { Name = name, AccessibleName = accessibleName }; }

    RadioOption Startup(string text, string detail) {
        var option = new RadioOption(Ui, text, detail);
        option.CheckedChanged += delegate { if (!rendering && option.Checked) Main.ChooseStartup(Modes[Array.IndexOf(startup, option)]); };
        return option;
    }

    public void SetLog(string text) {
        log.Text = text;
        FitLogScrollBar();
        log.Select(log.TextLength, 0);
        if (log.IsHandleCreated) log.ScrollToCaret();
    }

    void FitLogScrollBar() {
        bool needed = Ui.Measure(log.Text, log.Font, Math.Max(1, log.Width), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height > log.Height;
        ScrollBars wanted = needed ? ScrollBars.Vertical : ScrollBars.None;
        if (log.ScrollBars != wanted) log.ScrollBars = wanted;
    }

    // ---- Rendering --------------------------------------------------------------------------

    protected override void RenderPage(GameSession s) {
        rendering = true;
        try {
            bool idle = !Main.Busy, hasGame = s.GamePath.Length > 0;
            RenderFiles(s, idle, hasGame);
            banner.Set(Main.Busy ? new BannerContent(Tone.Info, Main.BusyText, L.T("請先不要關閉工具，也不要啟動遊戲。", "Please keep this tool open and do not start the game.")) { Glyph = Glyph.Waiting } : Describe(s));
            Content.Show(options, !Main.Mini && s.IsSettled && s.Hosts.Count > 0 && !s.NeedsRestore && s.Phase != GamePhase.RecordUnreadable);
            RenderOptions(s, idle);
            Content.Show(logCard, !Main.Mini);
            RenderActions(s, idle);
        }
        finally { rendering = false; }
    }

    void RenderFiles(GameSession s, bool idle, bool hasGame) {
        if (GameBox.Text != s.GameText) GameBox.Text = s.GameText;
        if (PatchBox.Text != s.PatchText) PatchBox.Text = s.PatchText;
        GameBox.ReadOnly = !idle;
        PatchBox.ReadOnly = !idle || !hasGame;
        GamePhase phase = s.Phase;
        bool badGame = phase == GamePhase.NotFound || phase == GamePhase.AnalysisFailed;
        browseGame.Enabled = recent.Enabled = idle;
        analyzeAgain.Enabled = idle && hasGame;
        browsePatch.Enabled = otherPatches.Enabled = idle && hasGame && !badGame;
        ((Box)recent.Parent).Show(recent, !Main.SidebarShown && Main.RecentGames.Count > 0);
        ((Box)analyzeAgain.Parent).Show(analyzeAgain, s.IsSettled);

        gameField.Error = badGame;
        gameHint.Set(!hasGame ? L.T("也可以把 EXE 拖到視窗任何位置", "You can also drop the EXE anywhere on this window")
            : s.Analysis != null ? GameScan.Bits(s.Analysis.Game) + L.T("，找到 " + s.Hosts.Count + " 個可用的載入入口", s.Hosts.Count == 1 ? ", 1 usable entry DLL" : ", " + s.Hosts.Count + " usable entry DLLs")
            : badGame ? L.T("無法使用這個檔案", "This file cannot be used") : L.T("正在分析…", "Analyzing…"), badGame ? Tone.Error : Tone.Neutral);

        patchField.Error = s.PatchProblem != null;
        patchHint.Set(DescribePatch(s, hasGame), s.PatchProblem != null ? Tone.Error : Tone.Neutral);
        List<PatchCandidate> others = s.OtherPatches;
        otherPatches.Text = L.T("其他候選（" + others.Count + "）", "Other candidates (" + others.Count + ")");
        ((Box)otherPatches.Parent).Show(otherPatches, others.Count > 0);
    }

    static string DescribePatch(GameSession s, bool hasGame) {
        GamePhase phase = s.Phase;
        if (!hasGame || phase == GamePhase.NotFound || phase == GamePhase.AnalysisFailed)
            return L.T("先選擇遊戲，工具會在它的資料夾尋找漢化補丁", "Choose the game first; its folder is searched for a patch");
        if (s.PatchProblem != null) return s.PatchProblem;
        if (phase == GamePhase.NoHost) return L.T("找到可用的載入入口後才需要漢化補丁", "Only needed once there is a usable entry DLL");
        switch (s.PatchOrigin) {
            case PatchOrigin.Detected: return L.T("自動找到的，請確認是這個遊戲的漢化補丁", "Found automatically; please check it is the patch for this game") + (s.PatchEvidence.Length > 0 ? L.T("（" + s.PatchEvidence + "）", " (" + s.PatchEvidence + ")") : "");
            case PatchOrigin.Installed: return s.PatchAdvice != null ? L.T("這次安裝的來源，但檔案已經不在了；更新前要先選擇另一份", "The source of the current installation, but the file is gone; choose another copy before an update") : L.T("目前這次安裝的來源；更新時會先取回這個原件", "The source of the current installation; an update brings this original back first");
            case PatchOrigin.User: return L.T("你為這個遊戲選擇的檔案", "The file you chose for this game");
            default: return s.IsSettled ? L.T("遊戲資料夾裡沒有找到，請自己選擇（通常叫 winmm.dll）", "None found in the game folder. Choose it yourself; it is usually called winmm.dll") : L.T("正在尋找…", "Searching…");
        }
    }

    BannerContent Describe(GameSession s) {
        BannerContent c;
        string host = s.Record != null && s.Record.Host.Length > 0 ? s.Record.Host : s.Host;
        switch (s.Phase) {
            case GamePhase.Empty:
                return new BannerContent(Tone.Info, L.T("先選擇要安裝漢化的遊戲", "Start by choosing the game"),
                    L.T("工具會找出可用的載入入口和漢化補丁。安裝前會先列出所有會變動的檔案，你確認後才寫入。", "The tool looks for a usable entry DLL and the localization patch. Before installing it lists every file that will change and waits for your confirmation.")) { Glyph = Glyph.Drop };
            case GamePhase.NotFound:
                return new BannerContent(Tone.Error, L.T("找不到這個檔案", "This file does not exist"), L.T("請檢查路徑，或重新選擇遊戲 EXE。", "Check the path, or choose the game EXE again."));
            case GamePhase.Analyzing:
                return new BannerContent(Tone.Info, L.T("正在分析遊戲…", "Analyzing the game…"), L.T("只讀取檔案，不會變更任何東西。", "This only reads files and changes nothing.")) { Glyph = Glyph.Waiting };
            case GamePhase.AnalysisFailed:
                c = new BannerContent(Tone.Error, L.T("無法分析這個檔案", "This file cannot be analyzed"), s.AnalysisError);
                c.Points.Add(L.T("如果選到的是啟動器或安裝程式，請改選遊戲本體的 EXE。", "If this is a launcher or an installer, choose the EXE of the game itself."));
                return c;
            case GamePhase.NoHost: return DescribeNoHost(s);
            case GamePhase.NeedsPatch:
                return new BannerContent(Tone.Info, L.T("再選擇漢化補丁就可以安裝", "Choose the localization patch to continue"), L.T("請選擇補丁附的 DLL，不要選 SimpleFontHook 的 winmm.dll。", "Choose the DLL that came with the patch, not the winmm.dll of SimpleFontHook."));
            case GamePhase.PatchRejected:
                return new BannerContent(Tone.Error, L.T("這個漢化補丁不能用", "This patch cannot be used"),
                    s.OtherPatches.Count > 0 ? L.T("請改選這個遊戲的漢化補丁，或從「其他候選」挑選。", "Choose the patch made for this game, or pick one of the other candidates.") : L.T("請改選這個遊戲的漢化補丁。", "Choose the patch made for this game."));
            case GamePhase.NeedsHost: {
                string taken = string.Join(L.T("、", ", "), s.Hosts.Select(h => h.Name));
                c = new BannerContent(Tone.Warning, L.T("可用的載入入口已經被其他 mod 使用", "Another mod already uses the entry DLL"),
                    L.T("這個遊戲只能透過 " + taken + " 載入漢化，但遊戲資料夾裡已經有其他 mod 的同名檔案。取代它之後，那個 mod 就不會載入。", "This game can only load the patch through " + taken + ", but another mod already has a file of that name in the game folder. If you replace it, that mod no longer loads."));
                c.Advice = L.T("如果可以接受，請在進階選項選擇要取代的入口。原檔會備份，還原時會放回。", "If that is fine, choose the entry DLL to replace under Advanced options. The original is backed up and returns when you restore.");
                return c;
            }
            case GamePhase.Ready:
                if (s.PresetProblem != null) return new BannerContent(Tone.Error, L.T("字型設定需要修正", "The font settings need a correction"), s.PresetProblem).Offer(L.T("前往字型設定", "Go to font settings"), delegate { Main.SelectPage(1); });
                if (s.SelectedHost.Foreign) return new BannerContent(Tone.Warning, L.T("可以安裝，但會取代其他 mod 的 " + host, "Ready to install, but this replaces the " + host + " of another mod"),
                    L.T("安裝後那個 mod 不會載入。原檔會備份，還原時會放回。下一步會先列出所有變動。", "That mod no longer loads afterwards. Its file is backed up and returns when you restore. A review comes first."));
                return new BannerContent(Tone.Success, L.T("可以安裝了", "Ready to install"),
                    L.T("漢化會改由 " + host + " 載入，winmm.dll 留給 SimpleFontHook。下一步會先列出所有變動。", "The patch will load through " + host + ", leaving winmm.dll to SimpleFontHook. A review comes first."));
            case GamePhase.Waiting:
                return Main.WatchingLaunch
                    ? new BannerContent(Tone.Info, L.T("正在等遊戲載入漢化…", "Waiting for the game to load the patch…"), L.T("載入結果出現後，這裡會自動更新。", "This updates by itself as soon as there is a result.")) { Glyph = Glyph.Waiting }
                    : new BannerContent(Tone.Info, L.T("已安裝，還沒確認載入", "Installed, not confirmed yet"), L.T("啟動一次遊戲，工具會自動檢查漢化和 SimpleFontHook 有沒有載入成功。", "Start the game once. The tool then checks whether the patch and SimpleFontHook were loaded.")) { Glyph = Glyph.Waiting };
            case GamePhase.Loaded:
                c = new BannerContent(Tone.Success, L.T("漢化和 SimpleFontHook 都已載入", "The patch and SimpleFontHook are both loaded"),
                    s.Record != null && s.Record.LastRun != null ? L.T("上次確認：" + When(s.Record.LastRun.Value) + "。", "Last confirmed " + When(s.Record.LastRun.Value) + ".") : "");
                if (s.Install.Version.Length > 0 && s.Install.Version != AppInfo.Version) c.Points.Add(L.T("這是 " + s.Install.Version + " 版安裝的，可以用「更新整合」換成 " + AppInfo.Version + "。", "Installed by version " + s.Install.Version + ". Use Update to move to " + AppInfo.Version + "."));
                return c;
            case GamePhase.LoadFailed: return DescribeFailure(s);
            case GamePhase.Modified:
                c = new BannerContent(Tone.Warning, L.T("安裝的檔案被改過", "Installed files were changed"), L.T("可能是其他工具或遊戲更新覆蓋了它們。還原時會先備份它們，之後可以重新安裝。", "Another tool or a game update probably overwrote them. Restoring backs these files up first; after that you can install again."));
                foreach (string file in s.Install.Modified) c.Points.Add(ShortPath(file, s.Root));
                return c;
            case GamePhase.FilesMissing:
                c = new BannerContent(Tone.Error, L.T("安裝的檔案不見了", "Installed files are missing"), L.T("通常是防毒軟體把它們隔離了。少了這些檔案，漢化可能無法載入：", "Antivirus software has probably quarantined them. Without these files the patch may not load:"));
                c.Points.AddRange(s.Record.Missing);
                c.Advice = L.T("先查看防毒軟體的隔離區或保護歷程記錄。確認信任這些檔案後，在那裡允許它們，", "Check the quarantine or protection history of your antivirus software first. If you trust the files, allow them there, ")
                    + (s.PatchAdvice == null ? L.T("再按「更新整合」重新裝入。", "then choose Update to install them again.")
                        : L.T("再依下面的方式重新裝入。\n", "then install them again as follows.\n") + s.PatchAdvice + L.T("最後按「更新整合」。", " Finally, choose Update."));
                return c;
            case GamePhase.RecordUnreadable:
                c = new BannerContent(Tone.Error, L.T("讀不到安裝紀錄", "The installation record cannot be read"), s.Install.Reason);
                c.Advice = L.T("在讀得到之前不能更新或還原。還原用的備份在 .WinmmProxyMaker 資料夾，請不要刪除它。如果檔案只是暫時被占用，重新檢查就會恢復。", "Until it can be read, updating and restoring are not possible. The backups for restoring are in the .WinmmProxyMaker folder, so do not delete it. If the file was only in use for a moment, checking again is enough.");
                return c.Offer(L.T("開啟遊戲資料夾", "Open the game folder"), Main.OpenGameFolder);
            case GamePhase.HostOutdated:
                return new BannerContent(Tone.Warning, L.T("Windows 的 " + host + " 換過版本", "Windows has a newer " + host), L.T("目前的代理是依舊版產生的，少數功能可能找不到。按「更新整合」就會重新產生。", "The installed proxy was made for the older version, so a few functions may be missing. Update generates it again for this computer."));
            case GamePhase.LegacyInstall:
                return new BannerContent(Tone.Warning, L.T("這是早期版本的安裝", "This installation is from an early version"), L.T("請先還原，再用這個版本重新安裝。", "Restore it first, then install again with this version."));
            case GamePhase.Interrupted:
                return new BannerContent(Tone.Error, L.T("上次安裝中斷了", "The last installation was interrupted"), L.T("檔案可能只裝了一部分，請先不要啟動遊戲。按「還原」回到安裝前的狀態，再重新安裝。", "Only some files may be in place, so do not start the game yet. Restore returns it to its previous state; then install again."));
            default: throw new InvalidOperationException(s.Phase.ToString());
        }
    }

    BannerContent DescribeNoHost(GameSession s) {
        var c = new BannerContent(Tone.Warning, L.T("這個遊戲沒有可用的載入入口", "This game has no usable entry DLL"),
            s.Analysis.Skipped.Count > 0 ? L.T("找到了下列系統 DLL，但都不能用：", "These system DLLs were found, but none can be used:") : L.T("這個 EXE 沒有直接使用任何支援的系統 DLL。它可能是啟動器、加了殼，或到執行時才載入 DLL。", "This EXE does not directly use any supported system DLL. It may be a launcher, be packed, or load its DLLs only at run time."));
        foreach (SkippedHost skipped in s.Analysis.Skipped) c.Points.Add(skipped.Name + L.T("：", ": ") + skipped.Reason);
        c.Advice = L.T("如果這是啟動器，請改選遊戲本體的 EXE。它通常比較大，或放在 bin、Binaries 之類的資料夾。", "If this is a launcher, choose the EXE of the game itself. It is usually larger, or in a folder such as bin or Binaries.");
        return c.Offer(L.T("查看說明", "Open help"), delegate { Main.SelectPage(2); });
    }

    BannerContent DescribeFailure(GameSession s) {
        var c = new BannerContent(Tone.Error, L.T("上次啟動時沒有成功載入", "Loading failed in the last run"), s.Install.Reason);
        c.Advice = L.T("可以在進階選項換一個載入入口或啟動時機，再按「更新整合」。", "Under Advanced options, try another entry DLL or load time, then choose Update.");
        return c.Offer(L.T("開啟代理記錄", "Open the proxy log"), Main.OpenProxyLog);
    }

    static string When(DateTime time) { return time.ToString("yyyy-MM-dd HH:mm"); }

    static string ShortPath(string file, string root) {
        string prefix = root.TrimEnd('\\') + "\\";
        return file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? file.Substring(prefix.Length) : file;
    }

    void RenderOptions(GameSession s, bool idle) {
        Fill(placement, s.Placements.Select(p => new Choice { Value = p, Text = PlacementText(p) }), s.Placement);
        Fill(host, s.Hosts.Select(h => new Choice { Value = h.Name, Text = h.Name + (h == s.Hosts[0] && !h.Foreign ? L.T("（建議）", " (recommended)") : "") + "　" + h.Evidence }), s.Host);
        if (s.Hosts.Count > 0 && s.SelectedHost == null) hostHint.Set(L.T("這些檔案屬於其他 mod，請自己決定要取代哪一個。", "These files belong to another mod. Decide which one to replace."), Tone.Warning);
        else if (s.SelectedHost != null && s.SelectedHost.Foreign) hostHint.Set(L.T("會取代其他 mod 的檔案，那個 mod 將不會載入。", "This replaces the file of another mod, which then no longer loads."), Tone.Warning);
        else hostHint.Set(L.T("遊戲本來就會載入的系統 DLL，漢化改由它帶進遊戲。不確定就維持第一個。", "A system DLL the game loads anyway; it will bring the patch in. If unsure, keep the first one."), Tone.Neutral);
        original.SelectedIndex = s.OriginalMode == "delete" ? 1 : 0;
        for (int i = 0; i < Modes.Length; i++) startup[i].Checked = s.Startup == Modes[i];
        FontPreset p1 = s.Preset;
        fontSummary.Set((p1.OverrideFont ? p1.Face.Length > 0 ? p1.Face : L.T("不換字型，只調整大小與樣式", "Only size and style change") : L.T("保留漢化補丁的字型", "Keep the patch's font")) + L.T("，選單快捷鍵 ", ", menu hotkey ") + p1.HotkeyText(), Tone.Neutral);
        advancedToggle.Glyph = Main.AdvancedOpen ? Glyph.ChevronUp : Glyph.ChevronDown;
        advancedToggle.AccessibleDescription = Main.AdvancedOpen ? L.T("已展開", "Expanded") : L.T("已收合", "Collapsed");
        options.Show(advanced, Main.AdvancedOpen);
        foreach (Control c in new Control[] { placement, host, original }) c.Enabled = idle;
        foreach (RadioOption option in startup) option.Enabled = idle;
    }

    static string PlacementText(string placement) {
        switch (placement) {
            case "patch": return L.T("漢化補丁原本的資料夾", "The folder the patch is in now");
            case "translation": return L.T("獨立的「" + InstallRecord.TranslationFolder + "」資料夾", "A separate folder named " + InstallRecord.TranslationFolder);
            case "dll": return L.T("維持目前的「dll」資料夾", "Keep the current dll folder");
            default: return L.T("遊戲資料夾", "The game folder");
        }
    }

    static void Fill(FlatCombo combo, IEnumerable<Choice> choices, string selected) {
        List<Choice> list = choices.ToList();
        bool same = list.Count == combo.Items.Count;
        for (int i = 0; same && i < list.Count; i++) same = combo.Items[i].ToString() == list[i].Text;
        if (!same) {
            combo.Items.Clear();
            combo.Items.AddRange(list.ToArray());
        }
        int index = list.FindIndex(c => c.Value == selected);
        if (combo.SelectedIndex != index) combo.SelectedIndex = index;
    }

    // Exactly one filled button: the next sensible step for the current state.
    void RenderActions(GameSession s, bool idle) {
        GamePhase phase = s.Phase;
        bool installed = s.IsSettled && s.Install.Installed;
        bool runs = phase == GamePhase.Waiting || phase == GamePhase.Loaded;
        bool updates = phase == GamePhase.HostOutdated || phase == GamePhase.LoadFailed || phase == GamePhase.FilesMissing;
        if (runs) Primary(L.T("啟動遊戲", "Start game"), Main.LaunchGame, true);
        else if (updates) Primary(L.T("更新整合…", "Update…"), Main.Install, s.CanInstall);
        else if (s.NeedsRestore) Primary(L.T("還原…", "Restore…"), Main.Restore, true);
        else if (phase == GamePhase.RecordUnreadable) Primary(L.T("重新檢查", "Check again"), Main.AnalyzeAgain, true);
        else if (phase == GamePhase.NeedsHost) Primary(L.T("選擇載入入口…", "Choose the entry DLL…"), Main.ShowHostChoice, true);
        else if (phase == GamePhase.Ready) Primary(L.T("檢查並安裝…", "Review and install…"), Main.Install, s.CanInstall);
        else if (phase == GamePhase.NeedsPatch || phase == GamePhase.PatchRejected) Primary(L.T("選擇漢化補丁…", "Choose the patch…"), Main.BrowsePatch, true);
        else if (phase == GamePhase.Analyzing) Primary(L.T("分析中…", "Analyzing…"), delegate { }, false);
        else Primary(L.T("選擇遊戲…", "Choose the game…"), Main.BrowseGame, true);
        if (!idle) primary.Enabled = false;

        Bar.Show(launch, installed && !runs && phase != GamePhase.LegacyInstall && phase != GamePhase.Interrupted && phase != GamePhase.FilesMissing);
        Bar.Show(update, runs);
        Bar.Show(restore, installed && !s.NeedsRestore && phase != GamePhase.RecordUnreadable);
        launch.Enabled = restore.Enabled = idle;
        update.Enabled = idle && s.CanInstall;
        BarText.Set(s.GamePath.Length == 0 ? "" : s.Root, Tone.Neutral);
    }

    void Primary(string text, Action action, bool enabled) {
        primary.Text = text;
        primaryAction = action;
        primary.Enabled = enabled;
    }
}
}

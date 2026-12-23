using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>What the user can do. Everything that touches files runs on a worker thread.</summary>
sealed partial class MainForm {
    const int SlowPoll = 5000, FastPoll = 1000;

    readonly HashSet<string> missingGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    DateTime watchLaunchUntil;
    bool polling, rendering;

    /// <summary>The running operation, or null.</summary>
    public string BusyText { get; private set; }
    public bool Busy { get { return BusyText != null; } }
    /// <summary>The outcome of the last operation, shown on every page until the next one.</summary>
    public BannerContent Notice { get; private set; }
    public bool WatchingLaunch { get { return DateTime.UtcNow < watchLaunchUntil; } }

    // ---- Choosing the game ------------------------------------------------------------------

    public void ChooseGame(string text) {
        if (Busy) return;
        debounce.Stop();
        if (!session.SelectGame(text)) { RenderPages(); return; }
        analysis = null;
        Notice = null;
        watchLaunchUntil = DateTime.MinValue;
        if (session.GamePath.Length > 0) {
            // Shows "analyzing" at once; the scan itself waits until typing stops.
            session.BeginScan(false);
            debounce.Start();
        }
        RenderPages();
    }

    public void AnalyzeAgain() { if (!Busy) StartScan(false); }

    async void StartScan(bool quiet) {
        debounce.Stop();
        if (session.GamePath.Length == 0) return;
        await Scan(quiet);
    }

    async Task Scan(bool quiet) {
        string path = session.GamePath;
        int ticket = session.BeginScan(quiet);
        if (!quiet) analysis = null;
        RenderPages();
        GameScan scan = await Task.Run(() => {
            try { return GameScan.Run(path); }
            catch (Exception e) { return new GameScan { Game = path, Found = true, AnalysisError = e.Message }; }
        });
        // The user may have chosen another game in the meantime; then this result belongs to nobody.
        if (IsDisposed || !session.Accept(ticket, scan)) return;
        analysis = scan.Analysis;
        if (scan.Analysis != null) {
            Remember(path);
            if (!quiet) WriteLog(L.T("分析完成：", "Analyzed: ") + Path.GetFileName(path) + L.T("，", ", ") + GameScan.Bits(scan.Analysis.Game) + L.T("，可用入口 " + scan.Analysis.Candidates.Count + " 個", ", usable entry DLLs: " + scan.Analysis.Candidates.Count));
        }
        else if (scan.AnalysisError != null) WriteLog(L.T("無法分析：", "Cannot analyze: ") + scan.AnalysisError);
        RenderPages();
        await CheckPatch();
    }

    void Remember(string path) {
        missingGames.Remove(path);
        // Another window may have removed it since the list was read.
        preferences.Refresh();
        if (preferences.Games.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        preferences.Remember(path);
        preferences.Save();
    }

    void Forget(string path) {
        preferences.Forget(path);
        preferences.Save();
        RenderPages();
    }

    async void FindMissingGames() {
        string[] games = preferences.Games.ToArray();
        string[] missing = await Task.Run(() => games.Where(g => !File.Exists(g)).ToArray());
        if (IsDisposed || missing.Length == 0) return;
        foreach (string path in missing) missingGames.Add(path);
        foreach (RecentGame item in recentList.Items) item.Missing = missingGames.Contains(item.Path);
        recentList.Invalidate();
    }

    public void BrowseGame() {
        if (Busy) return;
        string path = AskForFile(L.T("選擇遊戲 EXE", "Choose the game EXE"), L.T("遊戲 EXE|*.exe", "Game EXE|*.exe"));
        if (path == null) return;
        ChooseGame(path);
        SelectPage(0);
    }

    // ---- Choosing the patch -----------------------------------------------------------------

    public async void ChoosePatch(string text) {
        if (Busy || !session.ChoosePatch(text)) return;
        Notice = null;
        RenderPages();
        await CheckPatch();
    }

    async Task CheckPatch() {
        string patch = session.PatchToCheck;
        if (patch == null) return;
        int ticket = session.PatchTicket;
        Analysis current = session.Analysis;
        InstallRecord record = session.Record;
        string problem = await Task.Run(() => GameScan.PatchProblem(patch, current, record));
        if (IsDisposed || !session.AcceptPatchCheck(ticket, problem)) return;
        RenderPages();
    }

    public void BrowsePatch() {
        if (Busy || session.GamePath.Length == 0) return;
        string path = AskForFile(L.T("選擇「" + GameName + "」的漢化補丁 DLL", "Choose the localization patch DLL for “" + GameName + "”"), L.T("漢化 DLL 或備份|*.dll;*.bak|所有檔案|*.*", "Patch DLL or backup|*.dll;*.bak|All files|*.*"));
        if (path != null) ChoosePatch(path);
    }

    string AskForFile(string title, string filter) {
        using (var dialog = new OpenFileDialog { Title = title, Filter = filter, RestoreDirectory = true }) {
            if (session.IsSettled) dialog.InitialDirectory = session.Root;
            return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }
    }

    // ---- Options ----------------------------------------------------------------------------

    public void ToggleAdvanced() { AdvancedOpen = !AdvancedOpen; RenderPages(); }
    public void ChoosePlacement(string placement) { session.ChoosePlacement(placement); RenderPages(); }
    /// <summary>Opens the options at the entry DLL, which the user has to choose.</summary>
    public void ShowHostChoice() {
        // Leaving mini mode disposes the button that was clicked, so not inside its click.
        BeginInvoke((Action)delegate {
            AdvancedOpen = true;
            if (Mini) {
                SwitchMini();
                preferences.Save();
                Rebuild();
            } else RenderPages();
            Control host = Controls.Find("host", true)[0];
            host.Select();
            CurrentPage.Reveal(host);
        });
    }
    public void ChooseHost(string host) { session.ChooseHost(host); RenderPages(); }
    public void ChooseOriginalMode(string mode) { session.OriginalMode = mode; RenderPages(); }
    public void ChooseStartup(StartupMode mode) { session.Startup = mode; RenderPages(); }
    public void EditPreset(FontPreset preset) { session.EditPreset(preset); RenderPages(); }
    public void UseDraft() { session.UseDraft(); RenderPages(); }

    // ---- Installing and restoring -----------------------------------------------------------

    public async void Install() {
        if (Busy || !session.CanInstall) return;
        // From here on only this copy counts, whatever happens to the fields.
        InstallRequest request = session.CreateRequest();
        InstallPlan plan = null;
        if (!await Work(L.T("正在列出會變動的檔案…", "Listing the files that will change…"), () => plan = InstallPlan.ForInstall(request))) return;
        if (plan.Blocker != null) {
            Tell(Tone.Error, L.T("還不能安裝", "Cannot install yet"), plan.Blocker);
            return;
        }
        if (!Confirm(ReviewContent.ForInstall(request, plan))) return;
        string doing = request.IsUpdate ? L.T("正在更新…", "Updating…") : L.T("正在安裝…", "Installing…");
        if (await Work(doing, () => request.Execute(WriteLog))) session.PresetWritten();
        await Scan(true);
    }

    public async void Restore() {
        if (Busy || session.GamePath.Length == 0) return;
        string path = session.GamePath;
        InstallState state = null;
        InstallRecord record = null;
        if (!await Work(L.T("正在檢查已安裝的檔案…", "Checking the installed files…"), () => { state = GameScan.Inspect(path); record = InstallRecord.Read(path); })) return;
        if (state.Installed && record == null) {
            Tell(Tone.Error, L.T("讀不到安裝紀錄", "The installation record cannot be read"), state.Reason);
            await Scan(true);
            return;
        }
        if (!state.Installed) {
            Tell(Tone.Info, L.T("這個遊戲沒有安裝紀錄", "There is no installation record for this game"), L.T("沒有需要還原的檔案。", "Nothing has to be restored."));
            await Scan(true);
            return;
        }
        if (!Confirm(ReviewContent.ForRestore(path, record, state))) return;
        bool force = state.Modified.Count + state.Lost.Count > 0;
        if (await Work(L.T("正在還原…", "Restoring…"), () => Integration.Restore(state.Marker, WriteLog, force)))
            if (state.Lost.Count > 0) Tell(Tone.Warning, L.T("已還原，但有檔案沒有備份", "Restored, except for files without a backup"), L.T("這些原檔沒有備份，所以沒有還原。請用原來的補丁或遊戲檔案補上：", "These originals had no backup and were not restored. Put back the files of the patch or the game:") + "\n" + string.Join("\n", state.Lost));
            else Tell(Tone.Success, L.T("已還原", "Restored"), L.T("遊戲資料夾回到安裝前的狀態。", "The game folder is back to its state before the installation."));
        await Scan(true);
    }

    bool Confirm(ReviewContent content) {
        using (var dialog = new ReviewDialog(content, preferences.Dark, highContrast, dpi)) return dialog.ShowDialog(this) == DialogResult.OK;
    }

    /// <summary>Runs one operation with the inputs locked. A failure becomes a notice that every mode shows.</summary>
    async Task<bool> Work(string text, Action work) {
        Notice = null;
        BusyText = text;
        RenderPages();
        Exception failure = null;
        try { await Task.Run(work); }
        catch (Exception e) { failure = e; }
        BusyText = null;
        if (IsDisposed) return false;
        if (failure != null) {
            WriteLog(failure.Message);
            Tell(Tone.Error, L.T("操作沒有完成", "The operation did not finish"), Problems.Explain(failure));
        }
        else RenderPages();
        return failure == null;
    }

    void Tell(Tone tone, string title, string detail) {
        Notice = new BannerContent(tone, title, detail).Offer(L.T("關閉", "Dismiss"), delegate { BeginInvoke((Action)delegate { Notice = null; RenderPages(); }); });
        RenderPages();
        foreach (Page page in viewPanels) page.ScrollToTop();
    }

    // ---- Font settings of installed games ---------------------------------------------------

    public async void ApplyPreset() {
        if (Busy || !session.IsSettled || !session.Install.Loaded) return;
        string path = session.GamePath;
        FontPreset preset = session.Preset;
        if (await Work(L.T("正在寫入字型設定…", "Writing the font settings…"), () => Integration.ApplyPreset(path, preset, WriteLog))) {
            session.PresetWritten();
            Tell(Tone.Success, L.T("設定已套用", "Settings applied"), L.T("下次啟動「" + GameName + "」生效。", "They take effect the next time “" + GameName + "” starts."));
        }
        await Scan(true);
    }

    public async void Distribute() {
        if (Busy) return;
        FontPreset preset = session.Preset.With(FontFields.All);
        string[] games = preferences.Games.ToArray();
        var ready = new List<string>();
        var skipped = new List<KeyValuePair<string, string>>();
        if (!await Work(L.T("正在確認每個遊戲的載入狀態…", "Checking which games load correctly…"), () => {
            foreach (string path in games) {
                string reason;
                if (!File.Exists(path)) skipped.Add(new KeyValuePair<string, string>(path, L.T("找不到檔案", "File not found")));
                else if (Integration.Loaded(path, out reason)) ready.Add(path);
                else skipped.Add(new KeyValuePair<string, string>(path, reason));
            }
        })) return;
        if (ready.Count == 0) {
            Tell(Tone.Warning, L.T("沒有可以套用的遊戲", "There is no game to apply this to"), L.T("只會套用到確認漢化載入成功的遊戲。請先安裝並啟動一次遊戲。", "Settings are only applied to games whose patch is confirmed to load. Install and start a game once first."));
            return;
        }
        if (!Confirm(ReviewContent.ForDistribution(preset, ready, skipped))) return;
        int done = 0;
        var failed = new List<string>();
        await Work(L.T("正在寫入字型設定…", "Writing the font settings…"), () => {
            foreach (string path in ready)
                try { Integration.ApplyPreset(path, preset, WriteLog); done++; }
                catch (Exception e) { failed.Add(new RecentGame(path).Name + L.T("：", ": ") + e.Message); }
        });
        foreach (string line in failed) WriteLog(line);
        if (failed.Count > 0) Tell(Tone.Warning, L.T("完成 " + done + " 個，" + failed.Count + " 個沒有成功", done + " done, " + failed.Count + " failed"), string.Join("\n", failed));
        else Tell(Tone.Success, L.T("已套用到 " + done + " 個遊戲", done == 1 ? "Applied to 1 game" : "Applied to " + done + " games"), L.T("下次啟動遊戲生效。", "It takes effect the next time each game starts."));
        if (session.GamePath.Length > 0) await Scan(true);
    }

    // ---- Starting the game and watching the result ------------------------------------------

    public void LaunchGame() {
        if (Busy || !session.IsSettled) return;
        Notice = null;
        try {
            using (Process.Start(new ProcessStartInfo(session.GamePath) { WorkingDirectory = session.Root, UseShellExecute = true })) { }
        }
        catch (Win32Exception e) {
            const int CancelledByUser = 1223;
            if (e.NativeErrorCode != CancelledByUser) Tell(Tone.Error, L.T("無法啟動遊戲", "The game could not be started"), e.Message);
            return;
        }
        WriteLog(L.T("已啟動：", "Started: ") + session.GamePath);
        watchLaunchUntil = DateTime.UtcNow.AddMinutes(1);
        poll.Interval = FastPoll;
        RenderPages();
    }

    /// <summary>Looks for a changed status in the background: one check at a time, none while minimized or busy.</summary>
    async void CheckStatus() {
        if (polling || Busy || !Visible || WindowState == FormWindowState.Minimized || !session.IsSettled) return;
        if (poll.Interval == FastPoll && !WatchingLaunch) { poll.Interval = SlowPoll; RenderPages(); }
        polling = true;
        string path = session.GamePath, known = session.Fingerprint, stamp = known, hotkey = null;
        int revision = session.Revision;
        InstallRecord record = session.Record;
        InstallState state = null;
        FontPreset preset = null;
        try {
            await Task.Run(() => {
                stamp = InstallRecord.Fingerprint(path, record);
                if (stamp == known) return;
                hotkey = InstallRecord.RegisteredHotkey(path);
                record = InstallRecord.Read(path);
                state = GameScan.Inspect(path);
                preset = GameScan.ReadPreset(path, state.Installed);
            });
        }
        catch (IOException) { state = null; }
        catch (UnauthorizedAccessException) { state = null; }
        polling = false;
        if (state == null || IsDisposed || Busy || revision != session.Revision) return;
        if (state.Installed != session.Install.Installed) { StartScan(true); return; }
        bool wasLoaded = session.Install.Loaded;
        session.UpdateInstall(state, record, hotkey, stamp);
        session.SettingsRead(preset);
        if (state.Loaded || session.Phase == GamePhase.LoadFailed) watchLaunchUntil = DateTime.MinValue;
        if (state.Loaded != wasLoaded) WriteLog(state.Reason);
        RenderPages();
    }

    // ---- Opening files ----------------------------------------------------------------------

    public void OpenGameFolder() { if (session.IsSettled) Open(session.Root); }
    public void OpenProxyLog() { if (session.Record != null) Open(session.Record.ProxyLog); }
    public void OpenFontLog() { if (session.IsSettled) Open(Path.Combine(session.Root, "FontHook.trace.log")); }

    void Open(string path) {
        try { using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) { } }
        catch (Win32Exception e) { Tell(Tone.Error, L.T("無法開啟", "Cannot open"), path + "\n" + e.Message); }
    }

    // ---- Menus ------------------------------------------------------------------------------

    void AddMenuItem(string text, Action run) {
        var item = new ToolStripMenuItem(text.Replace("&", "&&"));
        item.Click += delegate { run(); };
        menu.Items.Add(item);
    }

    public void ShowRecentMenu(Control anchor) {
        menu.Items.Clear();
        foreach (string path in preferences.Games.Take(15)) {
            string chosen = path;
            AddMenuItem(new RecentGame(path).ToString(), delegate { ChooseGame(chosen); });
        }
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    public void ShowPatchMenu(Control anchor) {
        menu.Items.Clear();
        foreach (PatchCandidate patch in session.OtherPatches) {
            string chosen = patch.Path;
            AddMenuItem(patch.Path + (string.IsNullOrEmpty(patch.Evidence) ? "" : L.T("（" + patch.Evidence + "）", " (" + patch.Evidence + ")")), delegate { ChoosePatch(chosen); });
        }
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    void ShowListMenu(string path, Point location) {
        menu.Items.Clear();
        AddMenuItem(L.T("開啟資料夾", "Open folder"), delegate { Open(Path.GetDirectoryName(path)); });
        AddMenuItem(L.T("從清單移除", "Remove from the list"), delegate { Forget(path); });
        menu.Show(recentList, location);
    }

    // ---- Keyboard ---------------------------------------------------------------------------

    protected override bool ProcessCmdKey(ref Message message, Keys keyData) {
        switch (keyData) {
            case Keys.Control | Keys.O: BrowseGame(); return true;
            case Keys.F5: AnalyzeAgain(); return true;
            case Keys.Control | Keys.D1: SelectPage(0); return true;
            case Keys.Control | Keys.D2: SelectPage(1); return true;
            case Keys.Control | Keys.D3: SelectPage(2); return true;
        }
        return base.ProcessCmdKey(ref message, keyData);
    }

    // ---- Drag and drop ----------------------------------------------------------------------

    /// <summary>What letting go of the dragged files would do.</summary>
    sealed class DropPlan {
        public string Game, Patch, Title, Detail = "";
        public bool Accepted { get { return Game != null || Patch != null; } }
    }

    static bool HasExtension(string file, params string[] extensions) { return extensions.Contains(Path.GetExtension(file).ToLowerInvariant()); }

    DropPlan PlanDrop(string[] files) {
        string[] games = files.Where(f => HasExtension(f, ".exe")).ToArray(), patches = files.Where(f => HasExtension(f, ".dll", ".bak")).ToArray();
        if (Busy) return new DropPlan { Title = L.T("操作進行中", "An operation is running"), Detail = L.T("完成後再試一次。", "Try again when it is done.") };
        if (games.Length + patches.Length != files.Length || games.Length > 1 || patches.Length > 1 || files.Length == 0)
            return new DropPlan { Title = L.T("這裡只接受遊戲 EXE 或漢化補丁 DLL", "Only a game EXE or a patch DLL fits here"), Detail = L.T("一次放一個 EXE、一個 DLL，或兩個一起。", "Drop one EXE, one DLL, or both together.") };
        if (games.Length == 1)
            return new DropPlan { Game = games[0], Patch = patches.FirstOrDefault(), Title = L.T("放開以選擇這個遊戲", "Release to choose this game"), Detail = string.Join("\n", files) };
        if (session.GamePath.Length == 0) return new DropPlan { Title = L.T("請先選擇遊戲", "Choose the game first"), Detail = L.T("漢化補丁屬於某個遊戲。先放遊戲 EXE，或 EXE 和 DLL 一起放。", "A patch belongs to a game. Drop the game EXE first, or the EXE and the DLL together.") };
        return new DropPlan { Patch = patches[0], Title = L.T("放開以用於「" + GameName + "」", "Release to use it for “" + GameName + "”"), Detail = patches[0] };
    }

    void ApplyDrop(DropPlan plan) {
        if (plan.Game != null) ChooseGame(plan.Game);
        if (plan.Patch != null) ChoosePatch(plan.Patch);
        if (plan.Accepted) SelectPage(0);
    }

    static string[] DraggedFiles(DragEventArgs e) { return e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] ?? new string[0] : new string[0]; }

    protected override void OnDragEnter(DragEventArgs e) {
        base.OnDragEnter(e);
        string[] files = DraggedFiles(e);
        if (files.Length == 0) return;
        DropPlan plan = PlanDrop(files);
        e.Effect = plan.Accepted ? DragDropEffects.Copy : DragDropEffects.None;
        overlay.Set(plan.Accepted, plan.Title, plan.Detail);
        overlay.Visible = true;
        overlay.BringToFront();
    }

    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); overlay.Visible = false; }

    protected override void OnDragDrop(DragEventArgs e) {
        base.OnDragDrop(e);
        overlay.Visible = false;
        ApplyDrop(PlanDrop(DraggedFiles(e)));
    }

    // ---- Log --------------------------------------------------------------------------------

    void ShowLog() {
        installPage.SetLog(logText.Length > 0 ? logText.ToString() : L.T("選擇遊戲後會自動分析。分析只讀取檔案，不會變更任何東西。", "Choosing a game analyzes it automatically. That only reads files and changes nothing."));
    }

    void WriteLog(string text) {
        if (IsDisposed) return;
        if (InvokeRequired) {
            try { BeginInvoke((Action<string>)WriteLog, text); }
            catch (InvalidOperationException) { }
            return;
        }
        const int Limit = 40000;
        if (logText.Length > 0) logText.Append(Environment.NewLine);
        logText.Append(DateTime.Now.ToString("HH:mm:ss")).Append("  ").Append(text.Replace("\r", "").Replace("\n", Environment.NewLine));
        if (logText.Length > Limit) logText.Remove(0, logText.Length - Limit);
        ShowLog();
    }
}
}

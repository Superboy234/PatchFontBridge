using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>One block of a review: a heading with text, or a heading with a list of files.</summary>
sealed class ReviewSection {
    public string Heading = "", Text = "";
    public bool IsPath;
    public List<PlanItem> Files = new List<PlanItem>();
}

/// <summary>Everything the user is asked to confirm, without any controls.</summary>
sealed class ReviewContent {
    public string Title = "", Intro = "", Confirm = "", Warning = "", WarningTitle = "";
    public bool Danger;
    public readonly List<ReviewSection> Sections = new List<ReviewSection>();

    ReviewContent Say(string heading, string text) { Sections.Add(new ReviewSection { Heading = heading, Text = text }); return this; }
    ReviewContent Path(string heading, string path) { Sections.Add(new ReviewSection { Heading = heading, Text = path, IsPath = true }); return this; }
    ReviewContent Files(string heading, IEnumerable<PlanItem> items) { Sections.Add(new ReviewSection { Heading = heading, Files = items.ToList() }); return this; }

    public static ReviewContent ForInstall(InstallRequest r, InstallPlan plan) {
        var c = new ReviewContent {
            Title = r.IsUpdate ? L.T("確認更新", "Confirm the update") : L.T("確認安裝", "Confirm the installation"),
            Confirm = r.IsUpdate ? L.T("更新", "Update") : L.T("安裝", "Install"),
            Intro = r.IsUpdate
                ? L.T("會先還原目前的安裝，再裝入新版。中途失敗時會回到目前的版本。請先關閉遊戲。", "The current installation is restored first, then the new one is installed. If a step fails, the current version comes back. Close the game first.")
                : L.T("確認後才會寫入檔案。被取代的檔案都會備份，之後可以用「還原」復原。請先關閉遊戲。", "Files are written only after you confirm. Every replaced file is backed up and Restore brings it back. Close the game first.")
        };
        string source = r.PatchOrigin == PatchOrigin.User ? L.T("你選擇的檔案", "chosen by you") : r.PatchOrigin == PatchOrigin.Installed ? L.T("與目前的安裝相同", "same as the current installation") : L.T("自動找到，請確認", "found automatically, please check");
        c.Path(L.T("安裝到", "Install into"), r.Root);
        c.Path(L.T("漢化補丁來源（" + source + "）", "Patch source (" + source + ")"), r.Patch);
        c.Files(L.T("會變動的檔案", "Files that change"), plan.Items);
        c.Say(L.T("原漢化 DLL", "Original patch DLL"), plan.OriginalNote);
        c.Say(L.T("字型與快捷鍵", "Font and hotkey"), DescribeChange(r.Preset.Fields) + Describe(r.Preset));
        c.Say(L.T("載入入口與啟動時機", "Entry DLL and load time"), r.Host + L.T("（", " (") + r.HostEvidence + L.T("）", ")") + "\n" + Describe(r.Startup));
        return c;
    }

    public static ReviewContent ForRestore(string game, InstallRecord record, InstallState state) {
        bool modified = state.Modified.Count > 0;
        var c = new ReviewContent {
            Title = L.T("確認還原", "Confirm restoring"), Danger = true,
            Confirm = modified ? L.T("備份後還原", "Back up, then restore") : L.T("還原", "Restore"),
            Intro = L.T("會移除本工具安裝的檔案，並放回安裝前的原檔。請先關閉遊戲。", "The files this tool installed are removed and the originals return. Close the game first.")
        };
        if (modified) c.Warning = L.T("有 " + state.Modified.Count + " 個檔案在安裝後被改過。繼續的話，會先把它們備份到 .WinmmProxyMaker\\backups，再還原。", (state.Modified.Count == 1 ? "1 file was" : state.Modified.Count + " files were") + " changed after the installation. If you continue, they are first backed up to .WinmmProxyMaker\\backups, then restored.");
        if (state.Lost.Count > 0) c.Warning += (modified ? "\n" : "") + L.T("有 " + state.Lost.Count + " 個原檔的備份不見了，無法放回。繼續的話，其餘檔案會照常還原；這些檔案的情況列在下面。", "The backup of " + (state.Lost.Count == 1 ? "1 original file" : state.Lost.Count + " original files") + " is gone, so " + (state.Lost.Count == 1 ? "it" : "they") + " cannot return. If you continue, everything else is restored; the list below says what happens to " + (state.Lost.Count == 1 ? "this file." : "these files."));
        c.WarningTitle = state.Lost.Count == 0 ? L.T("有檔案被改過", "Some files were changed")
            : modified ? L.T("有檔案被改過，也有備份不見了", "Some files were changed, and a backup is gone") : L.T("有原檔的備份不見了", "The backup of an original file is gone");
        string root = System.IO.Path.GetDirectoryName(game);
        c.Path(L.T("遊戲資料夾", "Game folder"), root);
        if (modified) c.Files(L.T("被改過的檔案", "Changed files"), state.Modified.Select(m => new PlanItem { Action = FileAction.Update, Path = Relative(m, root), Note = L.T("目前的內容會先備份", "The current content is backed up first") }));
        if (record != null) c.Files(L.T("會變動的檔案", "Files that change"), InstallPlan.ForRestore(record, state).Items);
        return c;
    }

    public static ReviewContent ForDistribution(FontPreset preset, List<string> ready, List<KeyValuePair<string, string>> skipped) {
        var c = new ReviewContent {
            Title = L.T("套用到 " + ready.Count + " 個遊戲", ready.Count == 1 ? "Apply to 1 game" : "Apply to " + ready.Count + " games"), Confirm = L.T("套用", "Apply"),
            Intro = L.T("只會改寫各遊戲的 FontHook.ini，下次啟動生效。", "Only FontHook.ini of each game is rewritten. It takes effect the next time the game starts.")
        };
        c.Say(L.T("字型與快捷鍵", "Font and hotkey"), Describe(preset));
        c.Files(L.T("會套用", "Applies to"), ready.Select(g => new PlanItem { Action = FileAction.Update, Path = g }));
        if (skipped.Count > 0) c.Files(L.T("略過", "Skipped"), skipped.Select(g => new PlanItem { Action = FileAction.Keep, Path = g.Key, Note = g.Value }));
        return c;
    }

    static string Relative(string file, string root) {
        string prefix = root.TrimEnd('\\') + "\\";
        return file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? file.Substring(prefix.Length) : file;
    }

    static string DescribeChange(FontFields fields) {
        if (fields == FontFields.All) return "";
        if (fields == FontFields.None) return L.T("維持遊戲目前的設定：", "The game's present settings stay: ");
        string names = FontPreset.NamesOf(fields);
        return L.T("只改變：" + names + "。其他設定維持遊戲目前的內容。\n結果：", "This changes: " + names + ". Every other setting stays as it is in the game now.\nResult: ");
    }

    static string Describe(FontPreset p) {
        string text;
        if (!p.OverrideFont) text = L.T("保留漢化補丁的字型", "The patch's own font is kept");
        else {
            text = (p.Face.Length > 0 ? p.Face : L.T("不換字型", "The font itself stays")) + L.T("，高度 " + p.Height + "%，寬度 " + p.Width + "%，字距 " + p.Spacing, ", height " + p.Height + "%, width " + p.Width + "%, spacing " + p.Spacing);
            if (p.Bold) text += L.T("，粗體", ", bold");
            if (p.Charset >= 0) text += L.T("，字集 ", ", character set ") + FontPreset.CharsetName(p.Charset);
        }
        return text + L.T("。選單快捷鍵 " + p.HotkeyText() + "，啟動時不顯示選單。", ". Menu hotkey " + p.HotkeyText() + "; the menu stays hidden at startup.");
    }

    static string Describe(StartupMode mode) {
        switch (mode) {
            case StartupMode.Deferred: return L.T("背景執行緒", "Background thread");
            case StartupMode.Early: return L.T("DllMain 內", "Inside DllMain");
            default: return L.T("進入點前（建議）", "Before the entry point (recommended)");
        }
    }
}

/// <summary>Shows a ReviewContent and returns OK only when the user confirms it.</summary>
sealed class ReviewDialog : Form {
    readonly ReviewContent content;
    readonly bool dark, highContrast;
    UiContext ui;
    int dpi;
    ScrollView view;
    Box bar;

    public ReviewDialog(ReviewContent content, bool dark, bool highContrast, int dpi) {
        this.content = content;
        this.dark = dark;
        this.highContrast = highContrast;
        this.dpi = dpi;
        Name = "ReviewDialog";
        Text = content.Title;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = ShowIcon = MinimizeBox = MaximizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        KeyPreview = true;
        Build();
        int width = ui.S(680), height = view.Content.GetPreferredSize(new Size(width, 0)).Height + bar.GetPreferredSize(new Size(width, 0)).Height;
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize = new Size(Math.Min(width, area.Width - ui.S(40)), Math.Min(height, Math.Min(ui.S(720), area.Height - ui.S(80))));
        MinimumSize = new Size(Math.Min(ui.S(480), area.Width), Math.Min(ui.S(320), area.Height));
    }

    void Build() {
        SuspendLayout();
        UiContext old = ui;
        ui = new UiContext(Theme.Create(dark, highContrast), dpi) { Frozen = true };
        while (Controls.Count > 0) Controls[0].Dispose();
        Font = ui.Body;
        if (old != null) old.Dispose();
        BackColor = ui.Theme.Window;
        ForeColor = ui.Theme.Text;

        view = new ScrollView(ui, 14);
        Box page = view.Content;
        page.Add(new TextBlock(ui, content.Title, ui.Title));
        page.Add(TextBlock.Body(ui, content.Intro));
        if (content.Warning.Length > 0) page.Add(new Banner(ui)).Set(new BannerContent(Tone.Warning, content.WarningTitle, content.Warning));
        foreach (ReviewSection section in content.Sections) AddSection(page, section);

        bar = Box.Row(ui, 8);
        bar.Padding = new Padding(ui.S(24), ui.S(12), ui.S(24), ui.S(16));
        bar.Add(TextBlock.Hint(ui, ""), Box.Fill);
        var cancel = bar.Add(new ActionButton(ui, L.T("取消", "Cancel"), ButtonKind.Secondary) { Name = "cancel", DialogResult = DialogResult.Cancel });
        var confirm = bar.Add(new ActionButton(ui, content.Confirm, content.Danger ? ButtonKind.Danger : ButtonKind.Primary) { Name = "confirm", DialogResult = DialogResult.OK });
        Controls.Add(view);
        Controls.Add(bar);
        CancelButton = cancel;
        // Enter confirms harmless changes; restoring needs a deliberate choice.
        AcceptButton = content.Danger ? cancel : confirm;
        ActiveControl = content.Danger ? cancel : confirm;
        ui.Frozen = false;
        ResumeLayout(true);
    }

    void AddSection(Box page, ReviewSection section) {
        Box card = page.Add(Box.NewCard(ui, 8));
        card.Padding = new Padding(ui.S(16), ui.S(12), ui.S(16), ui.S(12));
        card.Add(TextBlock.Hint(ui, section.Heading));
        if (section.Text.Length > 0) card.Add(section.IsPath ? new TextBlock(ui, section.Text, ui.BodyBold) : TextBlock.Body(ui, section.Text));
        int label = section.Files.Count == 0 ? 0 : section.Files.Max(f => ui.Measure(ActionText(f.Action), ui.BodyBold).Width) + ui.S(12);
        foreach (PlanItem item in section.Files) {
            Box row = card.Add(Box.Row(ui, 8));
            row.AlignTop = true;
            row.Add(new TextBlock(ui, ActionText(item.Action), ui.BodyBold), label).Set(ActionText(item.Action), ToneOf(item.Action));
            Box text = row.Add(Box.Column(ui, 1), Box.Fill);
            text.Add(TextBlock.Body(ui, item.Path));
            if (item.Note.Length > 0) text.Add(TextBlock.Hint(ui, item.Note));
        }
    }

    static string ActionText(FileAction action) {
        switch (action) {
            case FileAction.Add: return L.T("新增", "Add");
            case FileAction.Replace: return L.T("取代", "Replace");
            case FileAction.Update: return L.T("更新", "Update");
            case FileAction.Move: return L.T("改名", "Rename");
            case FileAction.Remove: return L.T("移除", "Remove");
            case FileAction.Restore: return L.T("還原", "Restore");
            case FileAction.Missing: return L.T("缺少", "Missing");
            default: return L.T("不變", "Keep");
        }
    }

    static Tone ToneOf(FileAction action) {
        switch (action) {
            case FileAction.Add:
            case FileAction.Restore: return Tone.Success;
            case FileAction.Replace:
            case FileAction.Missing:
            case FileAction.Move: return Tone.Warning;
            case FileAction.Remove: return Tone.Error;
            case FileAction.Update: return Tone.Info;
            default: return Tone.Neutral;
        }
    }

    protected override void OnLayout(LayoutEventArgs e) {
        if (view == null || bar == null || ClientSize.Width <= 0) return;
        int height = bar.GetPreferredSize(new Size(ClientSize.Width, 0)).Height;
        view.SetBounds(0, 0, ClientSize.Width, Math.Max(0, ClientSize.Height - height));
        bar.SetBounds(0, ClientSize.Height - height, ClientSize.Width, height);
        view.PerformLayout();
        bar.PerformLayout();
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Native.DarkTitleBar(Handle, ui.Theme.Dark && !ui.Theme.HighContrast);
    }

    protected override void WndProc(ref Message m) {
        if (m.Msg == Native.WM_DPICHANGED) {
            dpi = (int)(m.WParam.ToInt64() & 0xFFFF);
            var suggested = (Native.Rect)Marshal.PtrToStructure(m.LParam, typeof(Native.Rect));
            MinimumSize = Size.Empty;
            Bounds = suggested.ToRectangle();
            Build();
            return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing) {
        base.Dispose(disposing);
        if (disposing) ui.Dispose();
    }
}
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WinmmProxyMaker {
/// <summary>
/// The window: builds the shell and the pages, and forwards what the user does to the session.
/// What the buttons do is in MainForm.Actions.cs. A new language, theme or DPI rebuilds all controls from the
/// session, which holds every choice, so nothing the user entered is lost.
/// </summary>
sealed partial class MainForm : Form {
    // tests/verify.ps1 and tests/verify-qol.ps1 read these three by name.
    TextBox game;
#pragma warning disable 0414
    Analysis analysis;
#pragma warning restore 0414
    readonly List<Control> viewPanels = new List<Control>();

    static readonly Size FullSize = new Size(980, 740), MiniSize = new Size(620, 460);

    readonly GameSession session = new GameSession();
    readonly Preferences preferences = Preferences.Load();
    readonly GuiSettings settings = GuiSettings.Load();
    readonly Timer debounce = new Timer { Interval = 400 }, poll = new Timer();
    readonly StringBuilder logText = new StringBuilder();
    UiContext ui;
    int dpi, selectedView;
    bool highContrast = SystemInformation.HighContrast, building;

    Box sidebar, topBar;
    InstallPage installPage;
    readonly List<ActionButton> tabs = new List<ActionButton>();
    GameList recentList;
    TextBlock recentEmpty;
    DropOverlay overlay;
    ContextMenuStrip menu;

    public MainForm() {
        using (Graphics screen = Graphics.FromHwnd(IntPtr.Zero)) dpi = (int)Math.Round(screen.DpiX);
        if (settings.Language.Length > 0 && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PFB_LANG"))) L.English = settings.Language == "en";
        AutoScaleMode = AutoScaleMode.None;
        Text = AppInfo.Name + " " + AppInfo.Version;
        DoubleBuffered = true;
        KeyPreview = true;
        AllowDrop = true;
        using (Stream icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.icon")) if (icon != null) Icon = new Icon(icon, new Size(256, 256));
        SampleText = L.T("「夢想與約定，在這座城市綻放。」", "“Dreams and promises bloom in this city.”") + Environment.NewLine + "繁體中文 · 简体中文 · 日本語の文字" + Environment.NewLine + "ABC abc 0123456789";
        logText.Append(L.T("選擇遊戲後會自動分析。分析只讀取檔案，不會變更任何東西。", "Choosing a game analyzes it automatically. That only reads files and changes nothing."));

        Build();
        PlaceWindow();
        debounce.Tick += delegate { StartScan(false); };
        poll.Interval = SlowPoll;
        poll.Tick += delegate { CheckStatus(); };
        poll.Start();
        SystemEvents.UserPreferenceChanged += SystemPreferenceChanged;
        RenderPages();
    }

    // ---- State shown by the pages -----------------------------------------------------------

    public bool Mini { get { return preferences.Mini; } }
    public bool AdvancedOpen { get; private set; }
    public string SampleText { get; set; }
    public List<string> RecentGames { get { return preferences.Games; } }
    public bool SidebarShown { get { return !Mini && ClientSize.Width >= ui.S(800); } }
    public string GameName { get { return session.GamePath.Length == 0 ? "" : new RecentGame(session.GamePath).Name; } }

    // ---- Building ---------------------------------------------------------------------------

    void Build() {
        building = true;
        SuspendLayout();
        UiContext old = ui;
        ui = new UiContext(Theme.Create(preferences.Dark, highContrast), dpi) { Frozen = true };
        while (Controls.Count > 0) Controls[0].Dispose();
        viewPanels.Clear();
        tabs.Clear();
        if (menu != null) menu.Dispose();
        menu = new ContextMenuStrip { Font = ui.Body, Renderer = new MenuRenderer(ui.Theme), ShowImageMargin = false };
        Font = ui.Body;
        BackColor = ui.Theme.Window;
        ForeColor = ui.Theme.Text;
        MinimumSize = Size.Empty;

        overlay = new DropOverlay(ui);
        Controls.Add(overlay);
        BuildSidebar();
        BuildTopBar();
        installPage = new InstallPage(ui, this);
        installPage.SetLog(logText.ToString());
        game = installPage.GameBox;
        foreach (Page page in new Page[] { installPage, new FontPage(ui, this), new HelpPage(ui, this) }) {
            // Hidden pages get their windows when they are opened, which makes a rebuild much faster.
            page.Visible = viewPanels.Count == selectedView;
            viewPanels.Add(page);
            Controls.Add(page);
        }
        if (old != null) old.Dispose();
        if (IsHandleCreated) Native.DarkTitleBar(Handle, ui.Theme.Dark && !ui.Theme.HighContrast);
        SelectPage(selectedView);
        building = false;
        ui.Frozen = false;
        ResumeLayout(true);
        LimitWindow();
    }

    void BuildSidebar() {
        sidebar = Box.Column(ui, 8);
        sidebar.BackColor = ui.Theme.Sidebar;
        sidebar.Padding = new Padding(ui.S(16), ui.S(16), ui.S(16), ui.S(8));

        Box brand = sidebar.Add(Box.Row(ui, 10));
        var logo = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, MinimumSize = new Size(ui.S(36), ui.S(36)), Margin = Padding.Empty, AccessibleRole = AccessibleRole.Graphic, AccessibleName = AppInfo.Name };
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.logo")) if (s != null) using (Image image = Image.FromStream(s)) logo.Image = new Bitmap(image, new Size(ui.S(36) * 2, ui.S(36) * 2));
        logo.Disposed += delegate { if (logo.Image != null) logo.Image.Dispose(); };
        brand.Add(logo, ui.S(36));
        Box name = brand.Add(Box.Column(ui, 0), Box.Fill);
        name.Add(new TextBlock(ui, AppInfo.Name, ui.BodyBold));
        name.Add(TextBlock.Hint(ui, L.T("漢化與字型共存", "Patch and font hook")));

        Box heading = sidebar.Add(Box.Row(ui, 4));
        heading.Padding = new Padding(0, ui.S(14), 0, 0);
        heading.Add(TextBlock.Hint(ui, L.T("最近的遊戲", "Recent games")), Box.Fill);
        var add = heading.Add(new ActionButton(ui, L.T("開啟", "Open"), ButtonKind.Quiet) { Name = "open", Glyph = Glyph.Plus, AccessibleName = L.T("開啟遊戲 EXE", "Open a game EXE") });
        add.Click += delegate { BrowseGame(); };
        recentEmpty = sidebar.Add(TextBlock.Hint(ui, L.T("分析過的遊戲會列在這裡，方便切換。", "Games you analyze are listed here so you can switch quickly.")));

        recentList = new GameList(ui) { Name = "recentList" };
        recentList.SelectedIndexChanged += delegate {
            if (!building && !rendering && recentList.SelectedItem != null) ChooseGame(((RecentGame)recentList.SelectedItem).Path);
        };
        recentList.KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.KeyCode == Keys.Delete && recentList.SelectedItem != null) Forget(((RecentGame)recentList.SelectedItem).Path);
        };
        recentList.MouseUp += delegate(object sender, MouseEventArgs e) {
            int index = recentList.IndexFromPoint(e.Location);
            if (e.Button == MouseButtons.Right && index >= 0 && index < recentList.Items.Count) ShowListMenu(((RecentGame)recentList.Items[index]).Path, e.Location);
        };
        Controls.Add(recentList);
        Controls.Add(sidebar);
    }

    void BuildTopBar() {
        topBar = Box.Row(ui, 4);
        topBar.Padding = new Padding(ui.S(12), ui.S(6), ui.S(16), 0);
        string[] names = { L.T("安裝", "Install"), L.T("字型與快捷鍵", "Font and hotkey"), L.T("說明", "Help") };
        for (int i = 0; i < names.Length; i++) {
            int index = i;
            var tab = topBar.Add(new ActionButton(ui, names[i], ButtonKind.Tab) { Name = "tab" + i });
            tab.Click += delegate { SelectPage(index); };
            tabs.Add(tab);
        }
        topBar.Add(TextBlock.Hint(ui, ""), Box.Fill);
        AddToggle("theme", preferences.Dark ? L.T("淺色", "Light") : L.T("暗色", "Dark"), L.T("切換成淺色或暗色", "Switch between light and dark"), delegate { preferences.Dark = !preferences.Dark; });
        AddToggle("language", L.T("English", "中文"), L.T("Switch to English", "切換成中文"), SwitchLanguage);
        AddToggle("mini", Mini ? L.T("完整", "Full") : L.T("精簡", "Mini"), Mini ? L.T("顯示所有選項和記錄", "Show all options and the log") : L.T("只留下必要的欄位和狀態", "Keep only the essential fields and the status"), SwitchMini);
        Controls.Add(topBar);
    }

    void AddToggle(string name, string text, string tip, Action change) {
        var button = topBar.Add(new ActionButton(ui, text, ButtonKind.Quiet) { Name = name, AccessibleDescription = tip });
        ui.Tips.SetToolTip(button, tip);
        // The rebuild disposes this button, so it must not run inside the button's own click.
        button.Click += delegate { BeginInvoke((Action)delegate { change(); preferences.Save(); Rebuild(); }); };
    }

    void SwitchLanguage() {
        L.English = !L.English;
        settings.Language = L.English ? "en" : "zh";
        settings.Save();
        // Texts made by the analysis are in the old language.
        if (session.IsSettled && !Busy) StartScan(true);
    }

    void SwitchMini() {
        if (!preferences.Mini) RememberWindow();
        preferences.Mini = !preferences.Mini;
        WindowState = FormWindowState.Normal;
        MinimumSize = Size.Empty;
        ClientSize = WindowSize();
        LimitWindow();
    }

    /// <summary>Builds every control again and puts focus and scroll positions back.</summary>
    void Rebuild() {
        string focus = ActiveControl == null ? "" : FocusedName(this);
        int[] scroll = viewPanels.Select(p => ((Page)p).ScrollPosition).ToArray();
        bool visible = IsHandleCreated && Visible;
        if (visible) Native.SendMessage(Handle, Native.WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        Build();
        RenderPages();
        for (int i = 0; i < scroll.Length; i++) ((Page)viewPanels[i]).ScrollPosition = scroll[i];
        Control target = focus.Length == 0 ? null : Controls.Find(focus, true).FirstOrDefault();
        if (target != null) target.Select();
        if (visible) {
            Native.SendMessage(Handle, Native.WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
            Refresh();
        }
    }

    static string FocusedName(Control parent) {
        foreach (Control child in parent.Controls) if (child.ContainsFocus) return child.Name.Length > 0 && !(child is Page) ? child.Name : FocusedName(child);
        return "";
    }

    public void SelectPage(int page) {
        selectedView = page;
        for (int i = 0; i < viewPanels.Count; i++) {
            viewPanels[i].Visible = i == page;
            tabs[i].Selected = i == page;
        }
        if (building) return;
        ((Page)viewPanels[page]).Render(session);
    }

    /// <summary>The page on screen; the other two are not laid out.</summary>
    public Page CurrentPage { get { return viewPanels.Count > selectedView ? (Page)viewPanels[selectedView] : null; } }

    public void RenderPages() {
        if (building || IsDisposed) return;
        rendering = true;
        try { RenderRecent(); }
        finally { rendering = false; }
        foreach (Page page in viewPanels) page.Render(session);
    }

    void RenderRecent() {
        List<string> games = preferences.Games;
        bool same = recentList.Items.Count == games.Count;
        for (int i = 0; same && i < games.Count; i++) same = ((RecentGame)recentList.Items[i]).Path == games[i];
        if (!same) {
            recentList.BeginUpdate();
            recentList.Items.Clear();
            foreach (string path in games) recentList.Items.Add(new RecentGame(path) { Missing = missingGames.Contains(path) });
            recentList.EndUpdate();
        }
        int selected = games.FindIndex(g => string.Equals(g, session.GamePath, StringComparison.OrdinalIgnoreCase));
        if (recentList.SelectedIndex != selected) recentList.SelectedIndex = selected;
        recentList.Enabled = !Busy;
        if (sidebar.IsShown(recentEmpty) != (games.Count == 0)) {
            sidebar.Show(recentEmpty, games.Count == 0);
            PerformLayout();
        }
    }

    protected override void OnLayout(LayoutEventArgs e) {
        base.OnLayout(e);
        if (building || ui == null || ClientSize.Width <= 0) return;
        bool side = SidebarShown;
        int left = side ? ui.S(232) : 0, height = ClientSize.Height, width = ClientSize.Width - left;
        sidebar.Visible = side;
        recentList.Visible = side && preferences.Games.Count > 0;
        if (side) {
            int head = sidebar.GetPreferredSize(new Size(left, 0)).Height;
            sidebar.SetBounds(0, 0, left, height);
            sidebar.PerformLayout();
            recentList.SetBounds(ui.S(4), head, left - ui.S(8), Math.Max(0, height - head - ui.S(8)));
        }
        int top = topBar.GetPreferredSize(new Size(width, 0)).Height;
        topBar.SetBounds(left, 0, width, top);
        topBar.PerformLayout();
        foreach (Control page in viewPanels) page.SetBounds(left, top, width, Math.Max(0, height - top));
        overlay.SetBounds(0, 0, ClientSize.Width, height);
    }

    protected override void OnClientSizeChanged(EventArgs e) {
        base.OnClientSizeChanged(e);
        // The recent-games button on the page replaces a sidebar that no longer fits.
        if (!building && ui != null && sidebar != null && sidebar.Visible != SidebarShown && IsHandleCreated) BeginInvoke((Action)RenderPages);
    }

    // ---- Window size, DPI and system colours ------------------------------------------------

    Size WindowSize() {
        Size size = Mini ? MiniSize : settings.Window.Width > 0 ? settings.Window.Size : FullSize;
        return new Size(ui.S(size.Width), ui.S(size.Height));
    }

    void PlaceWindow() {
        ClientSize = WindowSize();
        Point saved = settings.Window.Location;
        bool onScreen = settings.Window.Width > 0 && Screen.AllScreens.Any(s => s.WorkingArea.Contains(saved.X + ui.S(60), saved.Y + ui.S(10)));
        StartPosition = onScreen ? FormStartPosition.Manual : FormStartPosition.CenterScreen;
        if (onScreen) Location = saved;
        if (settings.Maximized && !Mini) WindowState = FormWindowState.Maximized;
        LimitWindow();
    }

    void RememberWindow() {
        Rectangle bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        int frameWidth = WindowState == FormWindowState.Normal ? Width - ClientSize.Width : 0, frameHeight = WindowState == FormWindowState.Normal ? Height - ClientSize.Height : 0;
        settings.Maximized = !Mini && WindowState == FormWindowState.Maximized;
        Size size = Mini ? (settings.Window.Width > 0 ? settings.Window.Size : FullSize)
            : new Size((int)Math.Round((bounds.Width - frameWidth) * 96.0 / dpi), (int)Math.Round((bounds.Height - frameHeight) * 96.0 / dpi));
        settings.Window = new Rectangle(bounds.Location, size);
    }

    /// <summary>Keeps the window usable but never larger than the screen it is on.</summary>
    void LimitWindow() {
        if (WindowState != FormWindowState.Normal) return;
        Rectangle area = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(ui.S(Mini ? 520 : 640), area.Width), Math.Min(ui.S(Mini ? 400 : 480), area.Height));
        if (Width > area.Width) Width = area.Width;
        if (Height > area.Height) Height = area.Height;
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Native.DarkTitleBar(Handle, ui.Theme.Dark && !ui.Theme.HighContrast);
    }

    protected override void OnLoad(EventArgs e) {
        base.OnLoad(e);
        int actual = Native.DpiOf(Handle);
        // The window may open on a monitor with another scale than the main one.
        if (actual > 0 && actual != dpi) ChangeDpi(actual, new Rectangle(Location, new Size(Width * actual / dpi, Height * actual / dpi)));
    }

    protected override void OnShown(EventArgs e) {
        base.OnShown(e);
        if (selectedView == 0) game.Select();
        FindMissingGames();
    }

    void ChangeDpi(int next, Rectangle bounds) {
        dpi = next;
        MinimumSize = Size.Empty;
        Bounds = bounds;
        Rebuild();
    }

    protected override void WndProc(ref Message m) {
        // Handled here in full: rebuilding at the new scale is exact, rescaling existing controls is not.
        if (m.Msg == Native.WM_DPICHANGED) {
            var suggested = (Native.Rect)Marshal.PtrToStructure(m.LParam, typeof(Native.Rect));
            ChangeDpi((int)(m.WParam.ToInt64() & 0xFFFF), suggested.ToRectangle());
            return;
        }
        base.WndProc(ref m);
    }

    void SystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) {
        if (!IsHandleCreated || IsDisposed) return;
        if (e.Category != UserPreferenceCategory.Accessibility && e.Category != UserPreferenceCategory.Color && e.Category != UserPreferenceCategory.General) return;
        BeginInvoke((Action)delegate {
            bool now = SystemInformation.HighContrast;
            if (now == highContrast && !now) return;
            highContrast = now;
            Rebuild();
        });
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        base.OnFormClosing(e);
        if (Busy) {
            e.Cancel = true;
            WriteLog(L.T("操作還在進行，完成後就可以關閉視窗。", "An operation is still running. The window can be closed when it is done."));
            return;
        }
        RememberWindow();
        settings.Save();
        preferences.Save();
        debounce.Stop();
        poll.Stop();
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            SystemEvents.UserPreferenceChanged -= SystemPreferenceChanged;
            debounce.Dispose();
            poll.Dispose();
            menu.Dispose();
        }
        base.Dispose(disposing);
        if (disposing) ui.Dispose();
    }
}

/// <summary>Context menus in the colours of the theme.</summary>
sealed class MenuRenderer : ToolStripProfessionalRenderer {
    sealed class Colors : ProfessionalColorTable {
        readonly Theme theme;
        public Colors(Theme theme) { this.theme = theme; UseSystemColors = false; }
        public override Color ToolStripDropDownBackground { get { return theme.Surface; } }
        public override Color MenuBorder { get { return theme.FieldBorder; } }
        public override Color MenuItemBorder { get { return theme.Selected; } }
        public override Color MenuItemSelected { get { return theme.Selected; } }
        public override Color SeparatorDark { get { return theme.Border; } }
        public override Color SeparatorLight { get { return theme.Border; } }
    }

    readonly Theme theme;

    public MenuRenderer(Theme theme) : base(new Colors(theme)) { this.theme = theme; RoundedEdges = false; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
        e.TextColor = !e.Item.Enabled ? theme.Disabled : e.Item.Selected ? theme.OnSelected : theme.Text;
        base.OnRenderItemText(e);
    }
}
}

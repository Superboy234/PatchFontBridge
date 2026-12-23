using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>A follow-up offered inside a banner.</summary>
sealed class BannerAction {
    public readonly string Text;
    public readonly Action Run;
    public BannerAction(string text, Action run) { Text = text; Run = run; }
}

/// <summary>The words of a banner, without any controls.</summary>
sealed class BannerContent {
    public Glyph Glyph;
    public Tone Tone;
    public string Title = "", Detail = "";
    /// <summary>What to do next, below the points.</summary>
    public string Advice = "";
    public readonly List<string> Points = new List<string>();
    public readonly List<BannerAction> Actions = new List<BannerAction>();

    public BannerContent(Tone tone, string title, string detail) {
        Tone = tone;
        Glyph = Glyphs.For(tone);
        Title = title;
        Detail = detail;
    }

    public BannerContent Offer(string text, Action run) { Actions.Add(new BannerAction(text, run)); return this; }

    public string Signature {
        get { return Glyph + "\n" + Tone + "\n" + Title + "\n" + Detail + "\n" + string.Join("\n", Points) + "\n" + Advice + "\n" + string.Join("\n", Actions.ConvertAll(a => a.Text)); }
    }
}

/// <summary>What the current state means and what happens next: icon, title, explanation, details and at most a few actions.</summary>
sealed class Banner : Box {
    readonly GlyphView icon;
    readonly TextBlock title, detail, advice;
    readonly Box text, points, actions;
    string signature = "";

    public Banner(UiContext ui) : base(ui, true, 12) {
        Card = true;
        AlignTop = true;
        BackColor = ui.Theme.Surface;
        Padding = new Padding(ui.S(16), ui.S(14), ui.S(16), ui.S(14));
        AccessibleRole = AccessibleRole.Alert;
        icon = Add(new GlyphView(ui, 22), Natural);
        text = Add(Column(ui, 4), Fill);
        title = text.Add(TextBlock.Heading(ui, ""));
        detail = text.Add(TextBlock.Body(ui, ""));
        points = text.Add(Column(ui, 4));
        points.Padding = new Padding(0, ui.S(4), 0, 0);
        advice = text.Add(TextBlock.Body(ui, ""));
        actions = text.Add(Row(ui, 16));
        actions.Padding = new Padding(0, ui.S(4), 0, 0);
        actions.Margin = Padding.Empty;
    }

    /// <summary>Replaces the content; the same content again changes nothing, so buttons keep the focus.</summary>
    public void Set(BannerContent content) {
        string next = content.Signature;
        if (next == signature) return;
        signature = next;
        icon.Set(content.Glyph, content.Tone);
        title.Set(content.Title, Tone.Neutral);
        detail.Set(content.Detail, Tone.Neutral);
        text.Show(detail, content.Detail.Length > 0);

        points.Clear();
        foreach (string point in content.Points) {
            Box line = points.Add(Row(Ui, 8));
            line.AlignTop = true;
            line.Add(TextBlock.Hint(Ui, "•"));
            line.Add(TextBlock.Hint(Ui, point), Fill);
        }
        text.Show(points, content.Points.Count > 0);

        advice.Set(content.Advice, Tone.Neutral);
        text.Show(advice, content.Advice.Length > 0);

        actions.Clear();
        foreach (BannerAction action in content.Actions) {
            BannerAction current = action;
            var button = actions.Add(new ActionButton(Ui, action.Text, ButtonKind.Quiet) { Flush = true });
            button.Click += delegate { current.Run(); };
        }
        text.Show(actions, content.Actions.Count > 0);

        AccessibleName = content.Title + "。" + content.Detail;
        if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
    }
}

/// <summary>A thin moving line while something runs in the background.</summary>
sealed class BusyBar : Control {
    readonly UiContext ui;
    readonly Timer timer = new Timer { Interval = 30 };
    float position;
    bool busy;

    public BusyBar(UiContext ui) {
        this.ui = ui;
        TabStop = false;
        AccessibleRole = AccessibleRole.ProgressBar;
        AccessibleName = L.T("處理中", "Working");
        SetStyle(ControlStyles.Selectable, false);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        timer.Tick += delegate { position = (position + 0.012f) % 1.3f; Invalidate(); };
    }

    public bool Busy {
        get { return busy; }
        set {
            if (busy == value) return;
            busy = value;
            position = 0.3f;
            timer.Enabled = value && SystemInformation.UIEffectsEnabled;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e) {
        e.Graphics.Clear(BackColor);
        using (var line = new SolidBrush(ui.Theme.Border)) e.Graphics.FillRectangle(line, 0, 0, Width, 1);
        if (!busy) return;
        float length = Width * 0.3f, x = position * Width - length;
        using (var bar = new SolidBrush(ui.Theme.Link)) e.Graphics.FillRectangle(bar, x, 0, length, Height);
    }

    protected override void Dispose(bool disposing) {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Covers the window while a file is dragged over it and says what letting go will do.</summary>
sealed class DropOverlay : Control {
    readonly UiContext ui;
    string title = "", detail = "";
    bool accepted;

    public DropOverlay(UiContext ui) {
        this.ui = ui;
        Visible = false;
        TabStop = false;
        BackColor = ui.Theme.Window;
        AccessibleRole = AccessibleRole.Alert;
        SetStyle(ControlStyles.Selectable, false);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public void Set(bool accept, string newTitle, string newDetail) {
        accepted = accept;
        title = newTitle;
        detail = newDetail;
        AccessibleName = title + "。" + detail;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        Theme theme = ui.Theme;
        g.Clear(BackColor);
        Color color = accepted ? theme.Link : theme.Error;
        var frame = Rectangle.Inflate(ClientRectangle, -ui.S(20), -ui.S(20));
        if (frame.Width <= ui.S(40) || frame.Height <= ui.S(40)) return;
        Shapes.Fill(g, ui, frame, 14, theme.Surface, theme.Surface, 0);
        using (var pen = new Pen(color, 2f * ui.Dpi / 96f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
        using (var path = Shapes.Round(frame, ui.S(14))) g.DrawPath(pen, path);
        int size = ui.S(44), middle = frame.Top + frame.Height / 2;
        Glyphs.Draw(g, accepted ? Glyph.Drop : Glyph.Error, new RectangleF(frame.Left + (frame.Width - size) / 2f, middle - ui.S(80), size, size), color, theme.Surface);
        const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, title, ui.Title, new Rectangle(frame.Left + ui.S(16), middle - ui.S(22), frame.Width - ui.S(32), ui.S(34)), theme.Text, Center | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, detail, ui.Body, new Rectangle(frame.Left + ui.S(16), middle + ui.S(16), frame.Width - ui.S(32), ui.S(70)), theme.Muted, Center | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
    }
}
}

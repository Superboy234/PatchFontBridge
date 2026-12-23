using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>
/// Draws sample text with GDI the way SimpleFontHook changes it: the height scales the requested font height,
/// the width becomes an average character width of half that height, and the spacing is added after every character.
/// </summary>
sealed class FontPreview : Control {
    const int GameTextHeight = 26;
    readonly UiContext ui;
    FontPreset preset = new FontPreset();
    string sample = "";

    public FontPreview(UiContext ui) {
        this.ui = ui;
        Margin = Padding.Empty;
        TabStop = false;
        AccessibleRole = AccessibleRole.Graphic;
        AccessibleName = L.T("字型預覽", "Font preview");
        SetStyle(ControlStyles.Selectable, false);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public void Set(FontPreset newPreset, string newSample) {
        preset = newPreset;
        sample = newSample;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposed) { return new Size(proposed.Width > 0 ? proposed.Width : ui.S(300), ui.S(150)); }

    protected override void OnPaint(PaintEventArgs e) {
        if (Width < 2 || Height < 2) return;
        Theme theme = ui.Theme;
        e.Graphics.Clear(Parent == null ? BackColor : Parent.BackColor);
        Color top = theme.HighContrast ? theme.Window : theme.Dark ? Color.FromArgb(15, 24, 43) : Color.FromArgb(236, 241, 253);
        Color bottom = theme.HighContrast ? theme.Window : theme.Dark ? Color.FromArgb(32, 36, 64) : Color.FromArgb(249, 250, 255);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var back = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), top, bottom, 45f))
        using (var pen = new Pen(theme.Border, 1))
        using (GraphicsPath path = Shapes.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), ui.S(6))) {
            e.Graphics.FillPath(back, path);
            e.Graphics.DrawPath(pen, path);
        }
        IntPtr dc = e.Graphics.GetHdc();
        try { DrawSample(dc, theme.Text); }
        finally { e.Graphics.ReleaseHdc(dc); }
    }

    void DrawSample(IntPtr dc, Color color) {
        const int Transparent = 1;
        int height = Math.Max(1, ui.S(GameTextHeight) * preset.Height / 100);
        int width = preset.Width == 100 ? 0 : Math.Max(1, height / 2 * preset.Width / 100);
        IntPtr font = Native.CreateTextFont(preset.Face, height, width, preset.Bold, preset.Charset);
        if (font == IntPtr.Zero) return;
        IntPtr previous = Native.SelectObject(dc, font);
        try {
            int margin = ui.S(16), y = ui.S(14);
            Native.IntersectClipRect(dc, 1, 1, Width - 2, Height - 2);
            Native.SetBkMode(dc, Transparent);
            Native.SetTextColor(dc, ColorTranslator.ToWin32(color));
            Native.SetTextCharacterExtra(dc, (int)Math.Round(preset.Spacing * ui.Dpi / 96.0));
            int step = Native.TextExtent(dc, "Ag字").Height + ui.S(4);
            foreach (string line in sample.Replace("\r", "").Split('\n')) {
                if (y >= Height) break;
                Native.TextOutW(dc, margin, y, line, line.Length);
                y += step;
            }
        } finally {
            Native.SetTextCharacterExtra(dc, 0);
            Native.SelectObject(dc, previous);
            Native.DeleteObject(font);
        }
    }
}
}

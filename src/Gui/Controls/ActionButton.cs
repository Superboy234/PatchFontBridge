using System;
using System.Drawing;
using System.Windows.Forms;

namespace WinmmProxyMaker {
enum ButtonKind { Primary, Secondary, Quiet, Danger, Tab }

/// <summary>Every push button and page tab. Keyboard and accessibility behaviour comes from Button.</summary>
sealed class ActionButton : Button {
    readonly UiContext ui;
    ButtonKind kind;
    Glyph glyph;
    bool hover, selected;
    /// <summary>Starts at the left edge, in line with the labels above it.</summary>
    public bool Flush;

    public ActionButton(UiContext ui, string text, ButtonKind kind) {
        this.ui = ui;
        this.kind = kind;
        Margin = Padding.Empty;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseMnemonic = false;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        Font = kind == ButtonKind.Quiet ? ui.Small : ui.Body;
        Text = text;
        if (kind == ButtonKind.Tab) AccessibleRole = AccessibleRole.PageTab;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    public ButtonKind Kind { get { return kind; } set { if (kind != value) { kind = value; Invalidate(); } } }
    public Glyph Glyph { get { return glyph; } set { if (glyph != value) { glyph = value; Invalidate(); } } }

    /// <summary>The page this tab opens is showing.</summary>
    public bool Selected {
        get { return selected; }
        set {
            if (selected == value) return;
            selected = value;
            AccessibleDescription = value ? L.T("目前頁面", "Current page") : null;
            Invalidate();
        }
    }

    int SidePadding { get { return ui.S(kind == ButtonKind.Quiet ? 8 : kind == ButtonKind.Tab ? 12 : 16); } }
    int GlyphSpace { get { return glyph == Glyph.None ? 0 : ui.S(16 + 6); } }

    public override Size GetPreferredSize(Size proposed) {
        int text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + ui.S(2);
        int width = text + GlyphSpace + SidePadding * (Flush ? 1 : 2);
        if (kind != ButtonKind.Quiet && kind != ButtonKind.Tab) width = Math.Max(width, ui.S(88));
        return new Size(width, ui.S(kind == ButtonKind.Quiet ? 28 : kind == ButtonKind.Tab ? 44 : 36));
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e) {
        Theme theme = ui.Theme;
        Graphics g = e.Graphics;
        g.Clear(BackColor);
        var bounds = new Rectangle(0, 0, Width, Height);
        bool filled = kind == ButtonKind.Primary || kind == ButtonKind.Danger;
        Color text;
        if (!Enabled) {
            text = theme.Disabled;
            if (kind != ButtonKind.Quiet && kind != ButtonKind.Tab) Shapes.Fill(g, ui, bounds, 7, BackColor, theme.HighContrast ? theme.Disabled : theme.Border, 1);
        } else if (filled) {
            text = theme.OnAccent;
            Color fill = kind == ButtonKind.Danger && !theme.HighContrast ? Color.FromArgb(hover ? 168 : 186, 38, 52) : hover ? theme.AccentHover : theme.Accent;
            Shapes.Fill(g, ui, bounds, 7, fill, fill, 1);
        } else if (kind == ButtonKind.Secondary) {
            text = theme.Text;
            Shapes.Fill(g, ui, bounds, 7, hover ? theme.RaisedHover : theme.Raised, hover && theme.HighContrast ? theme.Accent : theme.Border, hover && theme.HighContrast ? 2 : 1);
        } else if (kind == ButtonKind.Quiet) {
            text = theme.Link;
            if (hover) Shapes.Fill(g, ui, bounds, 6, theme.RaisedHover, theme.HighContrast ? theme.Accent : theme.RaisedHover, 1);
        } else {
            text = selected || hover ? theme.Text : theme.Muted;
            if (selected) using (var bar = new SolidBrush(theme.Accent)) g.FillRectangle(bar, ui.S(12), Height - ui.S(3), Width - ui.S(24), ui.S(3));
        }

        var content = Rectangle.Inflate(bounds, -Math.Min(SidePadding, Width / 4), 0);
        if (Flush) content = new Rectangle(ui.S(1), 0, Width - ui.S(1), Height);
        if (glyph != Glyph.None) {
            int size = ui.S(16), measured = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
            int x = Flush ? content.Left : Math.Max(content.Left, content.Left + (content.Width - measured - GlyphSpace) / 2);
            Glyphs.Draw(g, glyph, new RectangleF(x, (Height - size) / 2f, size, size), text, BackColor);
            content = Rectangle.FromLTRB(x + GlyphSpace, 0, bounds.Right - ui.S(4), Height);
        }
        TextRenderer.DrawText(g, Text, Font, content, text,
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
            (glyph == Glyph.None ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));

        if (Focused && ShowFocusCues) DrawFocus(g, bounds, filled);
    }

    void DrawFocus(Graphics g, Rectangle bounds, bool filled) {
        int inset = filled ? ui.S(3) : 0;
        var ring = Rectangle.Inflate(bounds, -inset, -inset);
        float line = Math.Max(2f, 2 * ui.Dpi / 96f);
        using (var path = Shapes.Round(new RectangleF(ring.X + line / 2, ring.Y + line / 2, ring.Width - line - 0.5f, ring.Height - line - 0.5f), ui.S(filled ? 5 : 7)))
        using (var pen = new Pen(filled ? ui.Theme.OnAccent : ui.Theme.Link, line)) g.DrawPath(pen, path);
    }
}
}

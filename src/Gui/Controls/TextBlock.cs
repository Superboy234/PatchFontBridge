using System;
using System.Drawing;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>Static text. Wraps by default; a single line is cut with an ellipsis and shows the full text as a tooltip.</summary>
sealed class TextBlock : Control {
    readonly UiContext ui;
    TextFormatFlags cut = TextFormatFlags.Default;
    Tone tone = Tone.Neutral;
    bool muted;

    public TextBlock(UiContext ui, string text, Font font) {
        this.ui = ui;
        Margin = Padding.Empty;
        TabStop = false;
        AccessibleRole = AccessibleRole.StaticText;
        SetStyle(ControlStyles.Selectable, false);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = font;
        Text = text;
    }

    public static TextBlock Body(UiContext ui, string text) { return new TextBlock(ui, text, ui.Body); }
    public static TextBlock Heading(UiContext ui, string text) { return new TextBlock(ui, text, ui.Heading) { AccessibleRole = AccessibleRole.TitleBar }; }
    public static TextBlock Hint(UiContext ui, string text) { return new TextBlock(ui, text, ui.Small) { muted = true }; }

    /// <summary>One line; long text loses its end.</summary>
    public TextBlock OneLine() { cut = TextFormatFlags.EndEllipsis; return this; }
    /// <summary>One line; long paths lose their middle.</summary>
    public TextBlock AsPath() { cut = TextFormatFlags.PathEllipsis; return this; }

    public void Set(string text, Tone newTone) {
        if (Text == text && tone == newTone) return;
        tone = newTone;
        Text = text;
        Invalidate();
    }

    public bool SingleLine { get { return cut != TextFormatFlags.Default; } }

    /// <summary>True when the control is too small for its text.</summary>
    public bool IsCut {
        get {
            if (Text.Length == 0) return false;
            return SingleLine ? Measure(int.MaxValue).Width > Width : Measure(Width).Height > Height;
        }
    }

    TextFormatFlags Flags {
        get {
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            // TextBoxControl also breaks words (paths) that are longer than a whole line.
            return SingleLine ? flags | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | cut : flags | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
        }
    }

    Size Measure(int width) {
        TextFormatFlags flags = Flags & ~(TextFormatFlags.EndEllipsis | TextFormatFlags.PathEllipsis);
        return TextRenderer.MeasureText(Text, Font, new Size(width, int.MaxValue), flags);
    }

    public override Size GetPreferredSize(Size proposed) {
        if (Text.Length == 0) return Size.Empty;
        int width = proposed.Width > 0 ? proposed.Width : int.MaxValue;
        Size size = Measure(SingleLine ? int.MaxValue : width);
        return new Size(Math.Min(size.Width + 1, width), size.Height);
    }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); UpdateTip(); }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); UpdateTip(); }

    void UpdateTip() {
        if (SingleLine) ui.Tips.SetToolTip(this, IsCut ? Text : null);
    }

    protected override void OnPaint(PaintEventArgs e) {
        e.Graphics.Clear(BackColor);
        Color color = !Enabled ? ui.Theme.Disabled : tone != Tone.Neutral ? ui.Theme.Of(tone) : muted ? ui.Theme.Muted : ForeColor;
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, color, Flags);
    }
}
}

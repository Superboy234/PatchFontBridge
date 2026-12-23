using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>Text layout shared by the check box and the radio button: a mark, a label and an explanation below it.</summary>
static class ChoiceArt {
    const TextFormatFlags Wrap = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;

    static int Indent(UiContext ui) { return ui.S(18 + 10); }

    static Size Measure(string text, Font font, int width) {
        return text.Length == 0 ? Size.Empty : TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), int.MaxValue), Wrap);
    }

    public static Size Preferred(UiContext ui, string text, string detail, Size proposed) {
        int width = proposed.Width > 0 ? proposed.Width : int.MaxValue, inner = width == int.MaxValue ? width : width - Indent(ui) - ui.S(4);
        Size label = Measure(text, ui.Body, inner), more = Measure(detail, ui.Small, inner);
        int natural = Math.Max(label.Width, more.Width) + Indent(ui) + ui.S(5);
        return new Size(Math.Min(natural, width), Math.Max(ui.S(20), label.Height) + (more.Height == 0 ? 0 : more.Height + ui.S(1)) + ui.S(6));
    }

    public static void Paint(Graphics g, ButtonBase control, UiContext ui, string detail, bool round, bool on, bool focus) {
        Theme theme = ui.Theme;
        g.Clear(control.BackColor);
        int size = ui.S(18), top = ui.S(3), inner = control.Width - Indent(ui) - ui.S(4);
        Size label = Measure(control.Text, ui.Body, inner);
        int first = TextRenderer.MeasureText("Ag字", ui.Body, Size.Empty, TextFormatFlags.NoPadding).Height;
        var mark = new Rectangle(ui.S(2), top + (first - size) / 2, size, size);
        Color frame = !control.Enabled ? theme.Disabled : on ? theme.Accent : theme.FieldBorder;
        Shapes.Fill(g, ui, mark, round ? 9 : 4, on && !round && control.Enabled ? theme.Accent : theme.Input, frame, round && on ? 2 : 1);
        if (on && round) {
            int inset = ui.S(5);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var dot = new SolidBrush(control.Enabled ? theme.Accent : theme.Disabled))
                g.FillEllipse(dot, mark.X + inset, mark.Y + inset, mark.Width - 2 * inset - 0.5f, mark.Height - 2 * inset - 0.5f);
        } else if (on) {
            using (var pen = new Pen(control.Enabled ? theme.OnAccent : theme.Disabled, 2f * ui.Dpi / 96f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                float u = mark.Width / 18f;
                g.DrawLines(pen, new[] { new PointF(mark.X + 4.6f * u, mark.Y + 9.2f * u), new PointF(mark.X + 7.8f * u, mark.Y + 12.4f * u), new PointF(mark.X + 13.4f * u, mark.Y + 5.8f * u) });
            }
        }
        var text = new Rectangle(Indent(ui), top, inner, Math.Max(first, label.Height));
        TextRenderer.DrawText(g, control.Text, ui.Body, text, control.Enabled ? theme.Text : theme.Disabled, Wrap);
        if (detail.Length > 0) {
            var more = new Rectangle(text.X, text.Bottom + ui.S(1), inner, control.Height - text.Bottom - ui.S(1));
            TextRenderer.DrawText(g, detail, ui.Small, more, control.Enabled ? theme.Muted : theme.Disabled, Wrap);
        }
        if (focus) {
            float line = Math.Max(1f, ui.Dpi / 96f);
            using (var pen = new Pen(theme.Link, line)) using (var path = Shapes.Round(new RectangleF(line / 2, line / 2, control.Width - line - 0.5f, control.Height - line - 0.5f), ui.S(5))) g.DrawPath(pen, path);
        }
    }

    /// <summary>True when the control is too small for its text.</summary>
    public static bool IsCut(Control control, UiContext ui, string detail) {
        return Preferred(ui, control.Text, detail, new Size(control.Width, 0)).Height > control.Height;
    }
}

sealed class CheckOption : CheckBox {
    readonly UiContext ui;
    readonly string detail;

    public CheckOption(UiContext ui, string text, string detail) {
        this.ui = ui;
        this.detail = detail;
        Margin = Padding.Empty;
        Cursor = Cursors.Hand;
        UseMnemonic = false;
        AutoSize = false;
        Text = text;
        AccessibleDescription = detail;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    public bool IsCut { get { return ChoiceArt.IsCut(this, ui, detail); } }
    public override Size GetPreferredSize(Size proposed) { return ChoiceArt.Preferred(ui, Text, detail, proposed); }
    protected override void OnPaint(PaintEventArgs e) { ChoiceArt.Paint(e.Graphics, this, ui, detail, false, Checked, Focused && ShowFocusCues); }
}

sealed class RadioOption : RadioButton {
    readonly UiContext ui;
    readonly string detail;

    public RadioOption(UiContext ui, string text, string detail) {
        this.ui = ui;
        this.detail = detail;
        Margin = Padding.Empty;
        Cursor = Cursors.Hand;
        UseMnemonic = false;
        AutoSize = false;
        Text = text;
        AccessibleDescription = detail;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    public bool IsCut { get { return ChoiceArt.IsCut(this, ui, detail); } }
    public override Size GetPreferredSize(Size proposed) { return ChoiceArt.Preferred(ui, Text, detail, proposed); }
    protected override void OnPaint(PaintEventArgs e) { ChoiceArt.Paint(e.Graphics, this, ui, detail, true, Checked, Focused && ShowFocusCues); }
}
}

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WinmmProxyMaker {
enum Glyph { None, ChevronDown, ChevronUp, Success, Warning, Error, Info, Waiting, Play, Plus, Drop }

/// <summary>Line icons drawn at any scale, so there are no bitmaps or emoji to keep sharp.</summary>
static class Glyphs {
    public static Glyph For(Tone tone) {
        switch (tone) {
            case Tone.Success: return Glyph.Success;
            case Tone.Warning: return Glyph.Warning;
            case Tone.Error: return Glyph.Error;
            default: return Glyph.Info;
        }
    }

    /// <param name="ink">Colour of the mark inside a filled icon.</param>
    public static void Draw(Graphics g, Glyph glyph, RectangleF r, Color color, Color ink) {
        if (glyph == Glyph.None || r.Width < 2) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float u = r.Width / 16f;
        using (var line = Rounded(color, 1.7f * u))
        using (var mark = Rounded(ink, 1.9f * u))
        using (var fill = new SolidBrush(color))
        using (var dot = new SolidBrush(ink)) {
            switch (glyph) {
                case Glyph.ChevronDown: Line(g, line, r, u, 4, 6, 8, 10, 12, 6); break;
                case Glyph.ChevronUp: Line(g, line, r, u, 4, 10, 8, 6, 12, 10); break;
                case Glyph.Plus: Line(g, line, r, u, 8, 3, 8, 13); Line(g, line, r, u, 3, 8, 13, 8); break;
                case Glyph.Success:
                    Circle(g, fill, r, u);
                    Line(g, mark, r, u, 4.8f, 8.3f, 7.1f, 10.6f, 11.4f, 5.8f);
                    break;
                case Glyph.Error:
                    Circle(g, fill, r, u);
                    Line(g, mark, r, u, 5.6f, 5.6f, 10.4f, 10.4f);
                    Line(g, mark, r, u, 10.4f, 5.6f, 5.6f, 10.4f);
                    break;
                case Glyph.Info:
                    Circle(g, fill, r, u);
                    Line(g, mark, r, u, 8, 7.6f, 8, 11.4f);
                    Dot(g, dot, r, u, 8, 4.8f);
                    break;
                case Glyph.Warning:
                    using (var edge = Rounded(color, 2 * u)) {
                        var points = Points(r, u, 8, 2.2f, 14.6f, 13.6f, 1.4f, 13.6f);
                        g.FillPolygon(fill, points);
                        g.DrawPolygon(edge, points);
                    }
                    Line(g, mark, r, u, 8, 6.2f, 8, 9.4f);
                    Dot(g, dot, r, u, 8, 12);
                    break;
                case Glyph.Waiting:
                    g.DrawEllipse(line, r.X + 1.5f * u, r.Y + 1.5f * u, 13 * u, 13 * u);
                    Line(g, line, r, u, 8, 4.6f, 8, 8.2f, 10.6f, 9.8f);
                    break;
                case Glyph.Play: g.FillPolygon(fill, Points(r, u, 4.5f, 2.8f, 13, 8, 4.5f, 13.2f)); break;
                case Glyph.Drop:
                    Line(g, line, r, u, 8, 1.8f, 8, 9.6f);
                    Line(g, line, r, u, 4.9f, 6.7f, 8, 9.8f, 11.1f, 6.7f);
                    Line(g, line, r, u, 2, 10.6f, 2, 14, 14, 14, 14, 10.6f);
                    break;
            }
        }
        g.PixelOffsetMode = PixelOffsetMode.Default;
    }

    static Pen Rounded(Color color, float width) {
        return new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
    }

    static PointF[] Points(RectangleF r, float u, params float[] xy) {
        var points = new PointF[xy.Length / 2];
        for (int i = 0; i < points.Length; i++) points[i] = new PointF(r.X + xy[i * 2] * u, r.Y + xy[i * 2 + 1] * u);
        return points;
    }

    static void Line(Graphics g, Pen pen, RectangleF r, float u, params float[] xy) { g.DrawLines(pen, Points(r, u, xy)); }
    static void Circle(Graphics g, Brush brush, RectangleF r, float u) { g.FillEllipse(brush, r.X + u, r.Y + u, 14 * u, 14 * u); }
    static void Dot(Graphics g, Brush brush, RectangleF r, float u, float x, float y) {
        g.FillEllipse(brush, r.X + (x - 1.1f) * u, r.Y + (y - 1.1f) * u, 2.2f * u, 2.2f * u);
    }
}

/// <summary>A single icon next to text that already says the same thing, so screen readers skip it.</summary>
sealed class GlyphView : Control {
    readonly UiContext ui;
    readonly int size;
    Glyph glyph;
    Tone tone;

    public GlyphView(UiContext ui, int size) {
        this.ui = ui;
        this.size = ui.S(size);
        Margin = Padding.Empty;
        TabStop = false;
        AccessibleRole = AccessibleRole.Graphic;
        SetStyle(ControlStyles.Selectable, false);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    public void Set(Glyph newGlyph, Tone newTone) { glyph = newGlyph; tone = newTone; Invalidate(); }
    public override Size GetPreferredSize(Size proposed) { return new Size(size, size); }

    protected override void OnPaint(PaintEventArgs e) {
        e.Graphics.Clear(BackColor);
        Glyphs.Draw(e.Graphics, glyph, new RectangleF(0, 0, Width - 1, Height - 1), ui.Theme.Of(tone), BackColor);
    }
}
}

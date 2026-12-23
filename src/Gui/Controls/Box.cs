using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>
/// Stacks its children in a column or a row. Heights come from GetPreferredSize, so wrapped text
/// always gets the room it needs, whatever the language, width or DPI.
/// </summary>
class Box : Panel {
    /// <summary>Row: take the remaining width. Column: use the full width (default).</summary>
    public const int Fill = -1;
    /// <summary>Use the control's own width.</summary>
    public const int Natural = 0;

    sealed class Slot { public int Size; public bool Shown = true; }

    protected readonly UiContext Ui;
    readonly bool row;
    readonly int gap;
    readonly Dictionary<Control, Slot> slots = new Dictionary<Control, Slot>();
    /// <summary>Row children keep to the top instead of the middle.</summary>
    public bool AlignTop;
    /// <summary>Drawn as a rounded surface with a border.</summary>
    public bool Card;

    public Box(UiContext ui, bool row, int gap) {
        Ui = ui;
        this.row = row;
        this.gap = ui.S(gap);
        Margin = Padding.Empty;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public static Box Column(UiContext ui, int gap) { return new Box(ui, false, gap); }
    public static Box Row(UiContext ui, int gap) { return new Box(ui, true, gap); }

    public static Box NewCard(UiContext ui, int gap) {
        return new Box(ui, false, gap) { Card = true, BackColor = ui.Theme.Surface, Padding = new Padding(ui.S(16)) };
    }

    /// <summary>Adds a child; size is Fill, Natural or a width in device pixels.</summary>
    public T Add<T>(T child, int size) where T : Control {
        slots[child] = new Slot { Size = size };
        Controls.Add(child);
        return child;
    }

    public T Add<T>(T child) where T : Control { return Add(child, row ? Natural : Fill); }

    /// <summary>Shows or hides a child. Control.Visible also depends on the parents, so layout needs its own flag.</summary>
    public void Show(Control child, bool shown) {
        slots[child].Shown = shown;
        child.Visible = shown;
    }

    public bool IsShown(Control child) { return slots[child].Shown; }

    public void Clear() {
        var old = new List<Control>(slots.Keys);
        slots.Clear();
        Controls.Clear();
        foreach (Control child in old) child.Dispose();
    }

    public override Size GetPreferredSize(Size proposed) {
        int width = proposed.Width > 0 && proposed.Width < 0x7000 ? proposed.Width : NaturalWidth();
        return new Size(width, Arrange(width, false));
    }

    protected override void OnLayout(LayoutEventArgs e) {
        if (!Ui.Frozen && ClientSize.Width > 0) Arrange(ClientSize.Width, true);
    }

    List<Control> Shown() {
        var shown = new List<Control>();
        foreach (Control child in Controls) if (slots.ContainsKey(child) && slots[child].Shown) shown.Add(child);
        return shown;
    }

    int NaturalWidth() {
        int total = 0;
        List<Control> shown = Shown();
        foreach (Control child in shown) {
            int size = slots[child].Size;
            int width = size > 0 ? size : child.GetPreferredSize(Size.Empty).Width;
            total = row ? total + width : Math.Max(total, width);
        }
        if (row && shown.Count > 1) total += gap * (shown.Count - 1);
        return total + Padding.Horizontal;
    }

    int Arrange(int width, bool apply) {
        List<Control> shown = Shown();
        if (shown.Count == 0) return 0;
        int inner = Math.Max(1, width - Padding.Horizontal);
        return row ? ArrangeRow(shown, inner, apply) : ArrangeColumn(shown, inner, apply);
    }

    int ArrangeColumn(List<Control> shown, int inner, bool apply) {
        int y = Padding.Top;
        foreach (Control child in shown) {
            int size = slots[child].Size;
            int width = size == Fill ? inner : Math.Min(inner, size > 0 ? size : child.GetPreferredSize(Size.Empty).Width);
            int height = child.GetPreferredSize(new Size(width, 0)).Height;
            if (height == 0) continue;
            if (apply) Place(child, new Rectangle(Padding.Left, y, width, height));
            y += height + gap;
        }
        return y - gap + Padding.Bottom;
    }

    int ArrangeRow(List<Control> shown, int inner, bool apply) {
        var widths = new int[shown.Count];
        int used = gap * (shown.Count - 1), fills = 0;
        for (int i = 0; i < shown.Count; i++) {
            int size = slots[shown[i]].Size;
            if (size == Fill) { fills++; continue; }
            widths[i] = size > 0 ? size : shown[i].GetPreferredSize(Size.Empty).Width;
            used += widths[i];
        }
        int left = Math.Max(0, inner - used), height = 0;
        var heights = new int[shown.Count];
        for (int i = 0; i < shown.Count; i++) {
            if (slots[shown[i]].Size == Fill) { widths[i] = left / fills; left -= widths[i]; fills--; }
            heights[i] = widths[i] > 0 ? shown[i].GetPreferredSize(new Size(widths[i], 0)).Height : 0;
            height = Math.Max(height, heights[i]);
        }
        if (apply) {
            int x = Padding.Left;
            for (int i = 0; i < shown.Count; i++) {
                int y = Padding.Top + (AlignTop ? 0 : (height - heights[i]) / 2);
                Place(shown[i], new Rectangle(x, y, widths[i], heights[i]));
                x += widths[i] + gap;
            }
        }
        return height + Padding.Vertical;
    }

    static void Place(Control child, Rectangle bounds) {
        bool resized = child.Size != bounds.Size;
        child.Bounds = bounds;
        // A new size already caused a layout. The same size did not, but a nested box may hold changed text.
        if (!resized && child is Box) child.PerformLayout();
    }

    protected override void OnPaint(PaintEventArgs e) {
        if (!Card) { e.Graphics.Clear(BackColor); return; }
        e.Graphics.Clear(Parent == null ? BackColor : Parent.BackColor);
        Shapes.Fill(e.Graphics, Ui, ClientRectangle, 10, BackColor, Ui.Theme.Border, 1);
        base.OnPaint(e);
    }
}

/// <summary>Scrolls one column of content vertically.</summary>
sealed class ScrollView : Panel {
    readonly UiContext ui;
    public readonly Box Content;

    public ScrollView(UiContext ui, int gap) {
        this.ui = ui;
        AutoScroll = true;
        Margin = Padding.Empty;
        Content = Box.Column(ui, gap);
        Content.Padding = new Padding(ui.S(24), ui.S(20), ui.S(24), ui.S(20));
        Controls.Add(Content);
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Native.DarkScrollBars(Handle, ui.Theme.Dark && !ui.Theme.HighContrast);
    }

    protected override void OnLayout(LayoutEventArgs e) {
        // The base constructor already asks for a layout.
        if (Content == null || ui.Frozen || Width <= 0 || Height <= 0) return;
        int width = Width, height = Content.GetPreferredSize(new Size(width, 0)).Height;
        if (height > Height) {
            width -= SystemInformation.VerticalScrollBarWidth;
            height = Content.GetPreferredSize(new Size(width, 0)).Height;
        }
        AutoScrollMinSize = new Size(0, height);
        Content.Bounds = new Rectangle(0, AutoScrollPosition.Y, width, height);
        Content.PerformLayout();
        base.OnLayout(e);
    }

    /// <summary>Lets fields that would swallow the mouse wheel scroll the page instead.</summary>
    public static void ForwardWheel(Control from, MouseEventArgs e) {
        for (Control c = from.Parent; c != null; c = c.Parent) {
            var view = c as ScrollView;
            if (view == null) continue;
            var position = view.AutoScrollPosition;
            view.AutoScrollPosition = new Point(-position.X, -position.Y - e.Delta);
            return;
        }
    }

    // Focusing a tall child must not make the page jump when the child is already partly visible.
    protected override Point ScrollToControl(Control active) {
        Rectangle area = RectangleToClient(active.RectangleToScreen(active.ClientRectangle));
        if (area.Height > ClientSize.Height && area.IntersectsWith(ClientRectangle)) return DisplayRectangle.Location;
        return base.ScrollToControl(active);
    }
}

static class Shapes {
    public static GraphicsPath Round(RectangleF r, float radius) {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { path.AddRectangle(r); return path; }
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Rounded rectangle; radius and border width are 96 DPI pixels, a border width of 0 draws none.</summary>
    public static void Fill(Graphics g, UiContext ui, Rectangle bounds, int radius, Color fill, Color border, int borderWidth) {
        if (bounds.Width < 2 || bounds.Height < 2) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float line = borderWidth == 0 ? 0 : Math.Max(1f, borderWidth * ui.Dpi / 96f);
        var r = new RectangleF(bounds.X + line / 2, bounds.Y + line / 2, bounds.Width - line - 0.5f, bounds.Height - line - 0.5f);
        if (r.Width <= 0 || r.Height <= 0) return;
        using (GraphicsPath path = Round(r, ui.S(radius))) {
            using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
            if (line > 0) using (var pen = new Pen(border, line)) g.DrawPath(pen, path);
        }
    }
}
}

using System;
using System.Drawing;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>Draws one consistent frame (normal, focused, error) around a native input control.</summary>
sealed class Field : Panel {
    readonly UiContext ui;
    readonly Control inner;
    readonly int height;
    bool error;

    public Field(UiContext ui, Control inner, int height) {
        this.ui = ui;
        this.inner = inner;
        this.height = ui.S(height);
        Margin = Padding.Empty;
        Cursor = Cursors.IBeam;
        BackColor = ui.Theme.Surface;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        inner.Font = ui.Body;
        inner.ForeColor = ui.Theme.Text;
        inner.BackColor = ui.Theme.Input;
        inner.Margin = Padding.Empty;
        inner.Enter += delegate { Invalidate(); };
        inner.Leave += delegate { Invalidate(); };
        Controls.Add(inner);
    }

    public Field(UiContext ui, Control inner) : this(ui, inner, 34) { }

    public bool Error { get { return error; } set { if (error != value) { error = value; Invalidate(); } } }

    public override Size GetPreferredSize(Size proposed) { return new Size(proposed.Width > 0 ? proposed.Width : ui.S(120), height); }
    protected override void OnMouseDown(MouseEventArgs e) { inner.Focus(); base.OnMouseDown(e); }

    protected override void OnLayout(LayoutEventArgs e) {
        int side = ui.S(10), edge = ui.S(3);
        var box = inner as TextBox;
        bool multiline = box != null && box.Multiline;
        int right = inner is NumericUpDown || multiline ? edge : side;
        int innerHeight = multiline ? Height - ui.S(14) : inner is NumericUpDown ? inner.PreferredSize.Height : Math.Min(inner.Height, Height - 2 * edge);
        inner.SetBounds(side, multiline ? ui.S(7) : (Height - innerHeight) / 2, Math.Max(1, Width - side - right), innerHeight);
    }

    protected override void OnPaint(PaintEventArgs e) {
        e.Graphics.Clear(Parent == null ? BackColor : Parent.BackColor);
        bool focus = inner.ContainsFocus;
        Color border = error ? ui.Theme.Error : focus ? ui.Theme.Link : ui.Theme.FieldBorder;
        Shapes.Fill(e.Graphics, ui, ClientRectangle, 6, ui.Theme.Input, inner.Enabled ? border : ui.Theme.Border, focus || error ? 2 : 1);
    }
}

/// <summary>A file path. Shows its end (the file name) while not being edited, and all of it as a tooltip.</summary>
sealed class PathBox : TextBox {
    readonly UiContext ui;

    public PathBox(UiContext ui) { this.ui = ui; BorderStyle = BorderStyle.None; }

    protected override void OnTextChanged(EventArgs e) {
        base.OnTextChanged(e);
        ui.Tips.SetToolTip(this, Text.Length == 0 ? null : Text);
        if (!Focused) ShowEnd();
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ShowEnd(); }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); if (!Focused) ShowEnd(); }
    protected override void OnLeave(EventArgs e) { base.OnLeave(e); ShowEnd(); }

    void ShowEnd() {
        if (!IsHandleCreated) return;
        Select(0, 0);
        ScrollToCaret();
        Select(TextLength, 0);
        ScrollToCaret();
    }
}

/// <summary>NumericUpDown without the light native spinner, and without changing its value when the page is scrolled.</summary>
sealed class NumberBox : NumericUpDown {
    readonly UiContext ui;

    public NumberBox(UiContext ui, int minimum, int maximum) {
        this.ui = ui;
        BorderStyle = BorderStyle.None;
        Minimum = minimum;
        Maximum = maximum;
        Controls[0].Paint += PaintSpinner;
    }

    void PaintSpinner(object sender, PaintEventArgs e) {
        var spinner = (Control)sender;
        e.Graphics.Clear(BackColor);
        Color color = Enabled ? ui.Theme.Muted : ui.Theme.Disabled;
        float size = Math.Min(spinner.Width, spinner.Height / 2f + ui.S(3));
        float x = (spinner.Width - size) / 2f, half = spinner.Height / 2f;
        Glyphs.Draw(e.Graphics, Glyph.ChevronUp, new RectangleF(x, (half - size) / 2f, size, size), color, BackColor);
        Glyphs.Draw(e.Graphics, Glyph.ChevronDown, new RectangleF(x, half + (half - size) / 2f, size, size), color, BackColor);
    }

    protected override void OnMouseWheel(MouseEventArgs e) {
        var handled = e as HandledMouseEventArgs;
        if (handled != null) handled.Handled = true;
        ScrollView.ForwardWheel(this, e);
    }
}

/// <summary>Combo box drawn by the theme, for both fixed lists and editable text.</summary>
sealed class FlatCombo : ComboBox {
    readonly UiContext ui;
    readonly int height;
    IntPtr editFont, editBrush;

    public FlatCombo(UiContext ui, bool editable) {
        this.ui = ui;
        height = ui.S(34);
        Margin = Padding.Empty;
        FlatStyle = FlatStyle.Flat;
        // In this order, or the combo box creates its window right here, and again for every later setting.
        ItemHeight = ui.S(28);
        DrawMode = DrawMode.OwnerDrawFixed;
        DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList;
        Font = ui.Body;
        BackColor = ui.Theme.Input;
        ForeColor = ui.Theme.Text;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    int ArrowWidth { get { return ui.S(30); } }

    public override Size GetPreferredSize(Size proposed) { return new Size(proposed.Width > 0 ? proposed.Width : ui.S(180), height); }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        // The frame Windows adds around the item depends on the system DPI, not on ours.
        if (Height != height) ItemHeight = Math.Max(ui.S(16), ItemHeight + height - Height);
        IntPtr edit, list;
        Native.ComboParts(Handle, out edit, out list);
        if (list != IntPtr.Zero) Native.DarkScrollBars(list, ui.Theme.Dark && !ui.Theme.HighContrast);
        if (edit != IntPtr.Zero) {
            // Windows Forms does not pass the font on to the edit field of a user-painted combo box.
            FreeEditFont();
            editFont = Font.ToHfont();
            Native.SendMessage(edit, Native.WM_SETFONT, editFont, new IntPtr(1));
        }
        PlaceEdit();
    }

    protected override void OnHandleDestroyed(EventArgs e) {
        base.OnHandleDestroyed(e);
        FreeEditFont();
        if (editBrush != IntPtr.Zero) Native.DeleteObject(editBrush);
        editBrush = IntPtr.Zero;
    }

    // Windows Forms returns no brush for a user-painted combo box, which leaves the edit field without a background.
    protected override void WndProc(ref Message m) {
        const int ColorEdit = 0x133, ColorListBox = 0x134, WindowPosChanged = 0x47;
        if (m.Msg != ColorEdit && m.Msg != ColorListBox) {
            base.WndProc(ref m);
            if (m.Msg == WindowPosChanged) Deselect();
            return;
        }
        if (editBrush == IntPtr.Zero) editBrush = Native.CreateSolidBrush(ColorTranslator.ToWin32(ui.Theme.Input));
        Native.SetTextColor(m.WParam, ColorTranslator.ToWin32(ui.Theme.Text));
        Native.SetBkColor(m.WParam, ColorTranslator.ToWin32(ui.Theme.Input));
        m.Result = editBrush;
    }

    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); PlaceEdit(); }

    /// <summary>The font name is drawn by us while disabled: Windows would show the edit field in its own light colours.</summary>
    bool ShowsEdit { get { return DropDownStyle == ComboBoxStyle.DropDown && Enabled; } }

    void FreeEditFont() {
        if (editFont != IntPtr.Zero) Native.DeleteObject(editFont);
        editFont = IntPtr.Zero;
    }

    void PlaceEdit() {
        if (!IsHandleCreated || DropDownStyle != ComboBoxStyle.DropDown) return;
        IntPtr edit, list;
        Native.ComboParts(Handle, out edit, out list);
        if (edit == IntPtr.Zero) return;
        int line = ui.Measure("Ag字", Font).Height;
        Native.Place(edit, new Rectangle(ui.S(8), (Height - line) / 2, Math.Max(1, Width - ui.S(8) - ArrowWidth), line), Enabled);
        Deselect();
    }

    /// <summary>Windows selects the whole text when it is set and when the field is resized, which would stay visible without the focus.</summary>
    void Deselect() {
        if (IsHandleCreated && ShowsEdit && !ContainsFocus && SelectionLength > 0) SelectionLength = 0;
    }

    protected override void OnPaint(PaintEventArgs e) {
        Theme theme = ui.Theme;
        e.Graphics.Clear(Parent == null ? BackColor : Parent.BackColor);
        bool focus = ContainsFocus || DroppedDown;
        Shapes.Fill(e.Graphics, ui, ClientRectangle, 6, theme.Input, !Enabled ? theme.Border : focus ? theme.Link : theme.FieldBorder, focus ? 2 : 1);
        int size = ui.S(16);
        Glyphs.Draw(e.Graphics, Glyph.ChevronDown, new RectangleF(Width - ui.S(9) - size, (Height - size) / 2f, size, size), Enabled ? theme.Muted : theme.Disabled, theme.Input);
        if (ShowsEdit) return;
        var area = new Rectangle(ui.S(10), 0, Width - ui.S(10) - ArrowWidth, Height);
        TextRenderer.DrawText(e.Graphics, Text, Font, area, Enabled ? theme.Text : theme.Disabled,
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    protected override void OnDrawItem(DrawItemEventArgs e) {
        if ((e.State & DrawItemState.ComboBoxEdit) != 0) { Invalidate(); return; }
        if (e.Bounds.Width <= 0 || e.Index < 0) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var back = new SolidBrush(selected ? ui.Theme.Selected : ui.Theme.Input)) e.Graphics.FillRectangle(back, e.Bounds);
        var area = Rectangle.Inflate(e.Bounds, -ui.S(10), 0);
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, area, selected ? ui.Theme.OnSelected : ui.Theme.Text,
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnEnter(EventArgs e) { base.OnEnter(e); Invalidate(); }
    protected override void OnLeave(EventArgs e) { base.OnLeave(e); Invalidate(); }
    protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); PlaceEdit(); Invalidate(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Deselect(); Invalidate(); }

    protected override void OnSelectedIndexChanged(EventArgs e) {
        base.OnSelectedIndexChanged(e);
        Deselect();
        Invalidate();
        if (DropDownStyle == ComboBoxStyle.DropDownList) ui.Tips.SetToolTip(this, Text);
    }

    protected override void OnMouseWheel(MouseEventArgs e) {
        if (DroppedDown) { base.OnMouseWheel(e); return; }
        var handled = e as HandledMouseEventArgs;
        if (handled != null) handled.Handled = true;
        ScrollView.ForwardWheel(this, e);
    }
}
}

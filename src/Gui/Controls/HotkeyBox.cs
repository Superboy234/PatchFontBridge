using System;
using System.Drawing;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>
/// Records a key combination. Recording only starts on click, Space or Enter, so Tab moves past the
/// field like any other; while recording, Esc or Tab gives up without changing anything.
/// </summary>
sealed class HotkeyBox : Button {
    const int Alt = 1, Ctrl = 2, Shift = 4;
    readonly UiContext ui;
    bool recording;
    string shown = "";

    /// <summary>Raised with the virtual key and the RegisterHotKey modifiers.</summary>
    public event Action<int, int> Recorded;
    /// <summary>Raised when a combination is refused, with the reason.</summary>
    public event Action<string> Refused;

    public HotkeyBox(UiContext ui) {
        this.ui = ui;
        Margin = Padding.Empty;
        FlatStyle = FlatStyle.Flat;
        Font = ui.Body;
        Cursor = Cursors.Hand;
        UseMnemonic = false;
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    public bool Recording { get { return recording; } }

    public void ShowKeys(string keys) {
        shown = keys;
        UpdateText();
    }

    void UpdateText() {
        Text = recording ? L.T("請按下組合鍵…　Esc 取消", "Press the keys… Esc cancels") : shown;
        AccessibleName = L.T("開啟選單的快捷鍵：", "Menu hotkey: ") + shown;
        AccessibleDescription = L.T("按 Enter 開始錄製新的組合鍵", "Press Enter to record a new combination");
        Invalidate();
    }

    void SetRecording(bool value) {
        if (recording == value) return;
        recording = value;
        UpdateText();
    }

    protected override void OnClick(EventArgs e) { base.OnClick(e); SetRecording(true); }
    protected override void OnLeave(EventArgs e) { SetRecording(false); base.OnLeave(e); }
    protected override void OnLostFocus(EventArgs e) { SetRecording(false); base.OnLostFocus(e); }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData) {
        if (!recording) return base.ProcessCmdKey(ref message, keyData);
        Keys key = keyData & Keys.KeyCode, modifiers = keyData & Keys.Modifiers;
        if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin) return true;
        if (key == Keys.Escape && modifiers == Keys.None) { SetRecording(false); return true; }
        if (key == Keys.Tab && (modifiers & (Keys.Control | Keys.Alt)) == 0) { SetRecording(false); return base.ProcessCmdKey(ref message, keyData); }
        string problem = Check(key, modifiers);
        if (problem != null) {
            if (Refused != null) Refused(problem);
            return true;
        }
        SetRecording(false);
        int mask = ((modifiers & Keys.Alt) != 0 ? Alt : 0) | ((modifiers & Keys.Control) != 0 ? Ctrl : 0) | ((modifiers & Keys.Shift) != 0 ? Shift : 0);
        if (Recorded != null) Recorded((int)key, mask);
        return true;
    }

    /// <summary>Why the combination cannot be used, or null.</summary>
    public static string Check(Keys key, Keys modifiers) {
        if (key == Keys.F12) return L.T("F12 由 Windows 保留給偵錯工具，請換一個按鍵。", "Windows reserves F12 for debuggers. Choose another key.");
        if (key == Keys.F4 && (modifiers & Keys.Alt) != 0) return L.T("Alt+F4 會關閉遊戲，請換一個組合。", "Alt+F4 closes the game. Choose another combination.");
        bool standalone = (key >= Keys.F1 && key <= Keys.F24) || key == Keys.Insert || key == Keys.Pause || key == Keys.Scroll;
        if (!standalone && (modifiers & (Keys.Control | Keys.Alt)) == 0)
            return L.T("這個按鍵在遊戲中會用到，請加上 Ctrl 或 Alt。", "Games use this key by itself. Add Ctrl or Alt.");
        return null;
    }

    public override Size GetPreferredSize(Size proposed) { return new Size(proposed.Width > 0 ? proposed.Width : ui.S(220), ui.S(34)); }

    protected override void OnPaint(PaintEventArgs e) {
        e.Graphics.Clear(BackColor);
        bool active = recording || (Focused && ShowFocusCues);
        Shapes.Fill(e.Graphics, ui, ClientRectangle, 6, ui.Theme.Input, active ? ui.Theme.Link : ui.Theme.FieldBorder, active ? 2 : 1);
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(ui.S(10), 0, Width - ui.S(20), Height), !Enabled ? ui.Theme.Disabled : recording ? ui.Theme.Link : ui.Theme.Text,
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}
}

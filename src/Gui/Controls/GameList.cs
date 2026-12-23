using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>One recent game. Many games call their EXE game.exe, so the folder name comes first.</summary>
sealed class RecentGame {
    public readonly string Path, Name, File;
    public bool Missing;

    public RecentGame(string path) {
        Path = path;
        File = System.IO.Path.GetFileName(path);
        string folder = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path) ?? "");
        Name = string.IsNullOrEmpty(folder) ? path : folder;
    }

    public override string ToString() { return Name + " — " + File; }
}

sealed class GameList : ListBox {
    readonly UiContext ui;

    public GameList(UiContext ui) {
        this.ui = ui;
        BorderStyle = BorderStyle.None;
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = ui.S(48);
        IntegralHeight = false;
        BackColor = ui.Theme.Sidebar;
        ForeColor = ui.Theme.Text;
        Font = ui.Body;
        AccessibleName = L.T("最近的遊戲", "Recent games");
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Native.DarkScrollBars(Handle, ui.Theme.Dark && !ui.Theme.HighContrast);
    }

    protected override void OnDrawItem(DrawItemEventArgs e) {
        if (e.Index < 0 || e.Index >= Items.Count || e.Bounds.Width <= 0) return;
        var item = (RecentGame)Items[e.Index];
        Theme theme = ui.Theme;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var back = new SolidBrush(BackColor)) e.Graphics.FillRectangle(back, e.Bounds);
        var tile = new Rectangle(e.Bounds.X + ui.S(8), e.Bounds.Y + ui.S(1), e.Bounds.Width - ui.S(16), e.Bounds.Height - ui.S(2));
        bool focus = selected && Focused && (e.State & DrawItemState.NoFocusRect) == 0;
        if (selected) Shapes.Fill(e.Graphics, ui, tile, 6, theme.Selected, focus ? theme.Link : theme.Selected, focus ? 2 : 1);
        Color main = item.Missing ? theme.Disabled : selected ? theme.OnSelected : theme.Text;
        Color sub = item.Missing ? theme.Disabled : selected && theme.HighContrast ? theme.OnSelected : theme.Muted;
        const TextFormatFlags Line = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        var name = new Rectangle(tile.X + ui.S(10), tile.Y + ui.S(4), tile.Width - ui.S(20), ui.S(20));
        TextRenderer.DrawText(e.Graphics, item.Name, Font, name, main, Line);
        name.Offset(0, ui.S(19));
        TextRenderer.DrawText(e.Graphics, item.Missing ? L.T("找不到檔案", "File not found") : item.File, ui.Small, name, sub, Line);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        int index = IndexFromPoint(e.Location);
        string tip = index >= 0 && index < Items.Count ? ((RecentGame)Items[index]).Path : null;
        if (ui.Tips.GetToolTip(this) != (tip ?? "")) ui.Tips.SetToolTip(this, tip);
    }
}
}

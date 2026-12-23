using System;
using System.Drawing;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>A page: a scrolling column, and a bar below it that keeps the main action in reach.</summary>
abstract class Page : Panel {
    protected readonly UiContext Ui;
    protected readonly MainForm Main;
    protected readonly ScrollView View;
    protected readonly Box Bar;
    protected readonly TextBlock BarText;
    readonly BusyBar progress;
    readonly Banner notice;

    protected Page(UiContext ui, MainForm main, string name) {
        Ui = ui;
        Main = main;
        Name = name;
        Margin = Padding.Empty;
        View = new ScrollView(ui, 16);
        notice = View.Content.Add(new Banner(ui));
        View.Content.Show(notice, false);
        Bar = Box.Row(ui, 8);
        Bar.Padding = new Padding(ui.S(24), ui.S(12), ui.S(24), ui.S(14));
        BarText = Bar.Add(TextBlock.Hint(ui, ""), Box.Fill);
        progress = new BusyBar(ui);
        Controls.Add(View);
        Controls.Add(progress);
        Controls.Add(Bar);
    }

    protected Box Content { get { return View.Content; } }

    /// <summary>Shows the session. Called after every change, so it must be cheap when nothing changed.</summary>
    public void Render(GameSession session) {
        progress.Busy = Main.CurrentPage == this && (Main.Busy || session.Phase == GamePhase.Analyzing);
        if (Main.Notice != null) notice.Set(Main.Notice);
        Content.Show(notice, Main.Notice != null);
        bool frozen = Ui.Frozen;
        Ui.Frozen = true;
        try { RenderPage(session); }
        finally { Ui.Frozen = frozen; }
        PerformLayout();
    }

    protected abstract void RenderPage(GameSession session);

    public int ScrollPosition {
        get { return -View.AutoScrollPosition.Y; }
        set { View.AutoScrollPosition = new Point(0, value); }
    }

    public void ScrollToTop() { ScrollPosition = 0; }

    public void Reveal(Control control) {
        PerformLayout();
        View.ScrollControlIntoView(control);
    }

    protected override void OnLayout(LayoutEventArgs e) {
        // A hidden page is laid out when it is opened.
        if (Ui.Frozen || Main.CurrentPage != this || Width <= 0 || Height <= 0) return;
        int line = Ui.S(3), bar = Bar.GetPreferredSize(new Size(Width, 0)).Height;
        View.SetBounds(0, 0, Width, Math.Max(0, Height - bar - line));
        progress.SetBounds(0, Height - bar - line, Width, line);
        Bar.SetBounds(0, Height - bar, Width, bar);
        View.PerformLayout();
        Bar.PerformLayout();
    }

    // ---- Form rows --------------------------------------------------------------------------

    protected int LabelWidth { get { return Ui.S(L.English ? 124 : 104); } }

    /// <summary>Label on the left, input in the middle, an optional button on the right.</summary>
    protected Box AddRow(Box parent, string label, Control input, ActionButton button) {
        Box row = parent.Add(Box.Row(Ui, 12));
        row.Add(TextBlock.Body(Ui, label), LabelWidth);
        row.Add(input, Box.Fill);
        if (button != null) row.Add(button);
        return row;
    }

    /// <summary>A line aligned with the inputs, for explanations.</summary>
    protected T AddBelow<T>(Box parent, T control) where T : Control {
        Box row = parent.Add(Box.Row(Ui, 12));
        row.Add(new TextBlock(Ui, "", Ui.Small), LabelWidth);
        row.Add(control, Box.Fill);
        return control;
    }
}
}

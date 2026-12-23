// Opens the main window of PatchFontBridge.exe on a separate desktop, so it is never visible and cannot take the focus.
// Usage: gui-smoke.exe <PatchFontBridge.exe> [<game.exe>]   With a game, also waits for the analysis and visits every page.
using System;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class GuiSmoke {
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    static int Main(string[] args) {
        Exception failure = null;
        IntPtr desktop = CreateDesktopW("pfb-tests-" + Guid.NewGuid().ToString("N"), null, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception();
        var tool = Assembly.LoadFrom(args[0]);
        var thread = new Thread(() => {
            try {
                if (!SetThreadDesktop(desktop)) throw new Win32Exception();
                Configure(tool);
                Window(tool, args.Length > 1 ? args[1] : null);
            } catch (Exception e) { failure = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(120000)) { Console.Error.WriteLine("The window did not finish within two minutes."); Environment.Exit(3); }
        if (failure != null) { Console.Error.WriteLine(failure); return 1; }
        return 0;
    }

    static void Window(Assembly tool, string game) {
        Application.EnableVisualStyles();
        using (var form = (Form)Activator.CreateInstance(tool.GetType("WinmmProxyMaker.MainForm", true), true)) {
            form.Show(); Application.DoEvents();
            Check(form.IsHandleCreated && form.Visible, "The main window did not open.");
            if (game != null) Navigate(form, game);
            form.Close();
            Check(form.IsDisposed, "The main window did not close.");
        }
        Console.WriteLine("PASS window opens" + (game == null ? "" : ", analyzes a game, shows every page") + " and closes");
    }

    static void Navigate(Form form, string game) {
        ((Control)Field(form, "game")).Text = game;
        for (int i = 0; i < 400 && Field(form, "analysis") == null; i++) { Application.DoEvents(); Thread.Sleep(50); }
        Check(Field(form, "analysis") != null, "Choosing an EXE did not start its analysis.");
        for (int page = 0; page < 3; page++) {
            form.GetType().GetMethod("SelectPage", Any).Invoke(form, new object[] { page }); Application.DoEvents();
            var views = (System.Collections.IList)Field(form, "viewPanels");
            for (int i = 0; i < views.Count; i++) Check(((Control)views[i]).Visible == (i == page), "Page " + page + " is not shown on its own.");
        }
    }

    // SimpleFontHook reads its settings as UTF-8, whatever encoding the user's file had.
    static void Configure(Assembly tool) {
        const string font = "\u601d\u6e90\u9ed1\u9ad4";
        byte[] text = Encoding.Unicode.GetBytes("\ufeff[FontHook]\r\nFontNameW=" + font + "\r\nPickerShowOnStartup=1\r\n");
        var method = tool.GetType("WinmmProxyMaker.Integration", true).GetMethod("Configure", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(byte[]) }, null);
        Check(method != null, "Integration.Configure(byte[]) no longer exists; update tests/gui-smoke.cs.");
        string result = Encoding.UTF8.GetString((byte[])method.Invoke(null, new object[] { text }));
        Check(result.Contains("FontNameW=" + font) && result.Contains("PickerShowOnStartup=0") && !result.Contains("PickerShowOnStartup=1"), "UTF-16 settings were not converted:\n" + result);
        Console.WriteLine("PASS UTF-16 settings become UTF-8");
    }

    static object Field(object target, string name) {
        var field = target.GetType().GetField(name, Any);
        Check(field != null, "MainForm." + name + " no longer exists; update tests/gui-smoke.cs.");
        return field.GetValue(target);
    }
    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateDesktopW(string name, string device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr desktop);
}

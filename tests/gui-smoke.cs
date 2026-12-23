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

    [STAThread] static int Main(string[] args) {
        if (args[0] != "--window") return RunOnOwnDesktop(args);
        try {
            // Without this an exception in an event handler opens a dialog that nobody can see or close.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            var tool = Assembly.LoadFrom(args[1]);
            Configure(tool);
            Window(tool, args.Length > 2 ? args[2] : null);
            return 0;
        } catch (Exception e) { Console.Error.WriteLine(e is TargetInvocationException && e.InnerException != null ? e.InnerException : e); return 1; }
    }

    // A thread cannot move to another desktop once COM has given it a window, so the check runs in a process that starts there.
    static int RunOnOwnDesktop(string[] args) {
        string desktop = "pfb-tests-" + Guid.NewGuid().ToString("N");
        if (CreateDesktopW(desktop, null, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero) == IntPtr.Zero) throw new Win32Exception();
        string self = Assembly.GetExecutingAssembly().Location;
        var start = new StartupInfo { Desktop = desktop, Flags = 0x100, Input = GetStdHandle(-10), Output = GetStdHandle(-11), Error = GetStdHandle(-12) };
        start.Size = Marshal.SizeOf(start);
        ProcessInformation process;
        var line = new StringBuilder("\"" + self + "\" --window \"" + string.Join("\" \"", args) + "\"");
        if (!CreateProcessW(self, line, IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref start, out process)) throw new Win32Exception();
        if (WaitForSingleObject(process.Process, 120000) != 0) {
            TerminateProcess(process.Process, 3);
            Console.Error.WriteLine("The window did not finish within two minutes."); return 3;
        }
        int code; return GetExitCodeProcess(process.Process, out code) ? code : 1;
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
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessW(string file, StringBuilder line, IntPtr processSecurity, IntPtr threadSecurity, bool inherit, int flags, IntPtr environment, string directory, ref StartupInfo start, out ProcessInformation process);
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out int code);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct StartupInfo {
        public int Size; public string Reserved, Desktop, Title; public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, Reserved2Size; public IntPtr Reserved2, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInformation { public IntPtr Process, Thread; public int ProcessId, ThreadId; }
}

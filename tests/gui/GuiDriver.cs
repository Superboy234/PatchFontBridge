// Drives PatchFontBridge.exe for verify-gui.ps1. See there for how it is built and started.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

static class GuiDriver {
    static Assembly tool;
    static string fixtures, games, output, screenshots, group;
    static int passed;
    static readonly List<string> failures = new List<string>();

    // ---- Start ------------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo {
        public int Size; public string Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCount, YCount, Fill, Flags; public short Show, Reserved2; public IntPtr Reserved3, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInfo { public IntPtr Process, Thread; public int ProcessId, ThreadId; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessW(string application, StringBuilder command, IntPtr processSecurity, IntPtr threadSecurity, bool inherit, uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInfo process);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int kind);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, ref Rect lParam);

    [STAThread]
    static int Main(string[] args) {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args[0] != "--child") return OnOwnDesktop(args);
        fixtures = args[1]; games = args[2]; output = args[3]; screenshots = args[4]; group = args[5];
        // Fixed language, so the results do not depend on the computer.
        Environment.SetEnvironmentVariable("PFB_LANG", "zh");
        // Never read or write the preferences of the person who runs the tests.
        Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "local"));
        tool = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PatchFontBridge.exe"));
        CallStatic("GuiBootstrap", "EnableDpi");
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Fail("unhandled: " + e.Exception); };
        // The tool only shows the message of a failed operation; where it came from is needed here.
        AppDomain.CurrentDomain.FirstChanceException += delegate(object s, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e) {
            if (e.Exception is NullReferenceException) Console.WriteLine("note  NullReferenceException" + new System.Diagnostics.StackTrace(1));
        };
        var start = new System.Windows.Forms.Timer { Interval = 10 };
        // The checks run inside a real message loop, as the tool does, so awaits come back to this thread.
        start.Tick += delegate {
            start.Stop();
            try { RunAll(); }
            catch (Exception e) { Fail("driver: " + e); }
            Application.ExitThread();
        };
        start.Start();
        Application.Run();
        Console.WriteLine();
        Console.WriteLine(passed + " checks passed, " + failures.Count + " failed");
        return failures.Count == 0 ? 0 : 1;
    }

    /// <summary>Starts this program again on a desktop nobody sees.</summary>
    static int OnOwnDesktop(string[] args) {
        const uint AllAccess = 0x01FF;
        const uint Timeout = 18 * 60 * 1000;
        string name = "pfb-gui-" + Guid.NewGuid().ToString("N");
        IntPtr desktop = CreateDesktopW(name, IntPtr.Zero, IntPtr.Zero, 0, AllAccess, IntPtr.Zero);
        if (desktop == IntPtr.Zero) { Console.Error.WriteLine("Cannot create a desktop: " + Marshal.GetLastWin32Error()); return 3; }
        try {
            string self = Assembly.GetExecutingAssembly().Location;
            var command = new StringBuilder("\"" + self + "\" --child " + string.Join(" ", args.Select(a => "\"" + a + "\"")));
            var startup = new StartupInfo { Desktop = name };
            startup.Size = Marshal.SizeOf(typeof(StartupInfo));
            ProcessInfo process;
            if (!CreateProcessW(self, command, IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref startup, out process)) { Console.Error.WriteLine("Cannot start: " + Marshal.GetLastWin32Error()); return 3; }
            if (WaitForSingleObject(process.Process, Timeout) != 0) { TerminateProcess(process.Process, 4); Console.Error.WriteLine("Timed out"); return 4; }
            int code;
            GetExitCodeProcess(process.Process, out code);
            return code;
        }
        finally { CloseDesktop(desktop); }
    }

    static bool Runs(string name) { return group == "all" || group == name; }

    static void RunAll() {
        MakeGames();
        if (Runs("session")) SessionChecks();
        if (Runs("form")) FormChecks();
        if (Runs("install")) InstallChecks();
        if (Runs("states")) StateChecks();
        if (Runs("input")) InputChecks();
        if (Runs("looks")) LookChecks();
        if (screenshots != "-") Screenshots();
    }

    // ---- Reflection -------------------------------------------------------------------------

    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    static Type T(string name) { return tool.GetType("WinmmProxyMaker." + name, true); }

    static MemberInfo Member(Type type, string name) {
        for (Type t = type; t != null; t = t.BaseType) {
            MemberInfo member = (MemberInfo)t.GetField(name, Any) ?? t.GetProperty(name, Any);
            if (member != null) return member;
        }
        throw new MissingMemberException(type.Name, name);
    }

    static object Get(object target, string path) {
        foreach (string name in path.Split('.')) {
            MemberInfo member = Member(target.GetType(), name);
            var field = member as FieldInfo;
            target = field != null ? field.GetValue(target) : ((PropertyInfo)member).GetValue(target, null);
        }
        return target;
    }

    static void Set(object target, string name, object value) {
        MemberInfo member = Member(target.GetType(), name);
        var field = member as FieldInfo;
        if (field != null) field.SetValue(target, value); else ((PropertyInfo)member).SetValue(target, value, null);
    }

    static object Invoke(Type type, object target, string name, object[] args) {
        for (Type t = type; t != null; t = t.BaseType)
            foreach (MethodInfo method in t.GetMethods(Any).Where(m => m.Name == name && m.GetParameters().Length == args.Length)) {
                ParameterInfo[] parameters = method.GetParameters();
                bool fits = true;
                for (int i = 0; fits && i < args.Length; i++) {
                    Type wanted = parameters[i].ParameterType.IsByRef ? parameters[i].ParameterType.GetElementType() : parameters[i].ParameterType;
                    fits = args[i] == null ? !wanted.IsValueType : wanted.IsInstanceOfType(args[i]);
                }
                if (!fits) continue;
                try { return method.Invoke(target, args); }
                catch (TargetInvocationException e) { throw new Exception(name + ": " + e.InnerException, e.InnerException); }
            }
        throw new MissingMethodException(type.Name, name);
    }

    static object Call(object target, string name, params object[] args) { return Invoke(target.GetType(), target, name, args); }
    static object CallStatic(string type, string name, params object[] args) { return Invoke(T(type), null, name, args); }
    static object New(string type, params object[] args) { return Activator.CreateInstance(T(type), Any & ~BindingFlags.DeclaredOnly & ~BindingFlags.Static, null, args, null); }
    static object Value(string type, string name) { return Enum.Parse(T(type), name); }

    // ---- Results ----------------------------------------------------------------------------

    static void Fail(string text) { failures.Add(text); Console.WriteLine("FAIL  " + text); }
    static void Check(bool good, string text) { if (good) { passed++; Console.WriteLine("ok    " + text); } else Fail(text); }
    static void Same(object expected, object actual, string text) { Check(Equals(expected, actual), text + (Equals(expected, actual) ? "" : "  expected <" + expected + "> got <" + actual + ">")); }
    static readonly Stopwatch elapsed = Stopwatch.StartNew();
    static int Objects(int kind) { return GetGuiResources(Process.GetCurrentProcess().Handle, kind); }
    static void Title(string text) {
        Console.WriteLine();
        Console.WriteLine("== " + text + "  [" + (int)elapsed.Elapsed.TotalSeconds + " s, " + Objects(0) + " GDI, " + Objects(1) + " USER, " + (Environment.WorkingSet >> 20) + " MB]");
    }

    // ---- Fixtures ---------------------------------------------------------------------------

    static string gameA, gameB, gameC, gameNoHost, patchA, patchB, patchOther64, patchOther32;

    static string Copy(string source, string target) {
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        File.Copy(source, target, true);
        return target;
    }

    static string Game(string folder, string arch) { return Copy(Path.Combine(fixtures, arch, "fixture.exe"), Path.Combine(games, folder, "game.exe")); }

    /// <summary>Data after the last section makes every patch a different file that still loads.</summary>
    static string Patch(string target, string arch, string mark) {
        Copy(Path.Combine(fixtures, arch, "patch.dll"), target);
        using (var file = new FileStream(target, FileMode.Append)) file.Write(Encoding.ASCII.GetBytes(mark), 0, mark.Length);
        return target;
    }

    static void MakeGames() {
        gameA = Game("Sample Game", "x64"); patchA = Patch(Path.Combine(games, "Sample Game", "winmm.dll"), "x64", "A");
        gameB = Game("Another Game", "x86"); patchB = Patch(Path.Combine(games, "Another Game", "dll", "winmm.dll"), "x86", "B");
        gameC = Game("No Patch Game", "x64");
        // This program is a .NET one and imports no system DLL directly.
        gameNoHost = Copy(Assembly.GetExecutingAssembly().Location, Path.Combine(games, "Launcher Only", "game.exe"));
        patchOther64 = Patch(Path.Combine(games, "Downloads", "winmm.dll"), "x64", "other"); patchOther32 = Patch(Path.Combine(games, "Downloads", "patch32.dll"), "x86", "other");
    }

    static string Hash(string file) { using (var sha = SHA256.Create()) using (var s = File.OpenRead(file)) return BitConverter.ToString(sha.ComputeHash(s)); }

    static string Snapshot(string folder) {
        return string.Join("\n", Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(f => !f.Contains(@"\.WinmmProxyMaker\") && !f.EndsWith(".log")).OrderBy(f => f, StringComparer.Ordinal).Select(f => f.Substring(folder.Length) + " " + Hash(f)));
    }

    // ---- Window -----------------------------------------------------------------------------

    static Form NewForm() {
        string settings = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".WinmmProxyMaker");
        if (Directory.Exists(settings)) Directory.Delete(settings, true);
        var form = (Form)Activator.CreateInstance(T("MainForm"), true);
        form.ShowInTaskbar = false;
        form.Show();
        Pump(50);
        return form;
    }

    static void Close(Form form) { form.Close(); form.Dispose(); }

    static void Pump(int milliseconds) {
        var clock = Stopwatch.StartNew();
        do { Application.DoEvents(); Thread.Sleep(5); } while (clock.ElapsedMilliseconds < milliseconds);
    }

    static bool Until(Func<bool> done, int seconds) {
        var clock = Stopwatch.StartNew();
        while (!done()) {
            if (clock.Elapsed.TotalSeconds > seconds) return false;
            Application.DoEvents();
            Thread.Sleep(5);
        }
        Application.DoEvents();
        return true;
    }

    static object Session(Form form) { return Get(form, "session"); }
    static string Phase(Form form) { return Get(form, "session.Phase").ToString(); }
    static Control Find(Control root, string name) { return root.Controls.Find(name, true).First(); }
    static string PatchBox(Form form) { return Find(form, "patch").Text; }
    static bool Settled(Form form) { return (bool)Get(form, "session.IsSettled") && !(bool)Get(form, "Busy") && Phase(form) != "Analyzing"; }

    static void Choose(Form form, string game) {
        Find(form, "game").Text = game;
        Check(Until(() => Settled(form) || Phase(form) == "NotFound", 60), "analysis finishes: " + Path.GetFileName(Path.GetDirectoryName(game)));
    }

    /// <summary>The banner that describes the state; its title and detail are what the user reads.</summary>
    static Control StateBanner(Form form) { return (Control)Get(((IList)Get(form, "viewPanels"))[0], "banner"); }
    static string BannerTitle(Form form) { return ((Control)Get(StateBanner(form), "title")).Text; }

    // ---- Session ----------------------------------------------------------------------------

    static object Scan(string game) { return CallStatic("GameScan", "Run", game); }

    static void SessionChecks() {
        Title("GameSession: the patch belongs to the game");
        object s = New("GameSession");
        Same(false, Call(s, "ChoosePatch", patchA), "a patch without a game is refused");
        Call(s, "SelectGame", gameA);
        object scanA = Scan(gameA), scanB = Scan(gameB), scanC = Scan(gameC);
        int ticket = (int)Call(s, "BeginScan", false);
        Same(true, Call(s, "Accept", ticket, scanA), "result for A is accepted");
        Same(patchA, Get(s, "PatchPath"), "A's patch is found");
        Same("Detected", Get(s, "PatchOrigin").ToString(), "and marked as detected");
        Call(s, "SelectGame", gameB);
        Same("", Get(s, "PatchPath"), "choosing B clears A's patch at once");
        Same("NotFound", Get(s, "Phase").ToString(), "nothing is installable before B is read");
        ticket = (int)Call(s, "BeginScan", false);
        Call(s, "Accept", ticket, scanB);
        Same(patchB, Get(s, "PatchPath"), "B gets its own patch");
        Same("patch", Get(s, "Placement"), "and the placement that fits its folder");
        Call(s, "SelectGame", gameC);
        ticket = (int)Call(s, "BeginScan", false);
        Call(s, "Accept", ticket, scanC);
        Same("", Get(s, "PatchPath"), "a game without a patch stays without one");
        Same("NeedsPatch", Get(s, "Phase").ToString(), "and asks for it");
        Same(false, Get(s, "CanInstall"), "and cannot be installed");

        Title("GameSession: choices of the user");
        Call(s, "ChoosePatch", patchOther64);
        Same("User", Get(s, "PatchOrigin").ToString(), "a chosen patch is marked as chosen");
        Call(s, "SelectGame", gameA);
        Same("", Get(s, "PatchPath"), "it does not follow to another game");
        ticket = (int)Call(s, "BeginScan", false);
        Call(s, "Accept", ticket, scanA);
        Same(patchA, Get(s, "PatchPath"), "which uses its own");
        Call(s, "SelectGame", gameC);
        Same(patchOther64, Get(s, "PatchPath"), "coming back restores the choice made for this game");
        Same("User", Get(s, "PatchOrigin").ToString(), "still marked as chosen");

        Title("GameSession: a chosen patch that was installed");
        s = New("GameSession");
        object scanInstalled = Scan(gameC), scanRestored = Scan(gameC);
        Set(Get(scanInstalled, "Install"), "Installed", true);
        Set(Get(scanInstalled, "Install"), "SourcePatch", patchOther64);
        Call(s, "SelectGame", gameC);
        Call(s, "Accept", Call(s, "BeginScan", false), scanC);
        Call(s, "ChoosePatch", patchOther64);
        Call(s, "AcceptPatchCheck", Get(s, "PatchTicket"), (object)null);
        Call(s, "Accept", Call(s, "BeginScan", true), scanInstalled);
        Same("Installed", Get(s, "PatchOrigin").ToString(), "it becomes the installed source, even if its file was renamed");
        Call(s, "SelectGame", gameA);
        Call(s, "SelectGame", gameC);
        Call(s, "Accept", Call(s, "BeginScan", false), scanInstalled);
        Same("Installed|" + patchOther64 + "|", string.Join("|", Get(s, "PatchOrigin"), Get(s, "PatchPath"), Get(s, "PatchProblem")), "also after visiting another game");
        Call(s, "ChoosePatch", patchA);
        Call(s, "Accept", Call(s, "BeginScan", true), scanInstalled);
        Same("User|" + patchA, Get(s, "PatchOrigin") + "|" + Get(s, "PatchPath"), "a newer patch chosen for an update stays");
        Call(s, "ChoosePatch", patchOther64);
        Call(s, "Accept", Call(s, "BeginScan", true), scanInstalled);
        Call(s, "Accept", Call(s, "BeginScan", true), scanRestored);
        Same("User|" + patchOther64, Get(s, "PatchOrigin") + "|" + Get(s, "PatchPath"), "restoring brings the user's choice back");

        Title("GameSession: late results");
        s = New("GameSession");
        Call(s, "SelectGame", gameA);
        int late = (int)Call(s, "BeginScan", false);
        Call(s, "SelectGame", gameB);
        Same(false, Call(s, "Accept", late, scanA), "a late result for A is refused after choosing B");
        Same("", Get(s, "PatchPath"), "and leaves no trace");
        ticket = (int)Call(s, "BeginScan", false);
        Call(s, "ChoosePatch", patchOther32);
        Call(s, "Accept", ticket, scanB);
        Same(patchOther32, Get(s, "PatchPath"), "a patch chosen while analyzing is not overwritten");
        int check = (int)Get(s, "PatchTicket");
        Call(s, "ChoosePatch", patchOther64);
        Same(false, Call(s, "AcceptPatchCheck", check, (object)null), "a late check of the previous patch is refused");
        object problem = CallStatic("GameScan", "PatchProblem", patchOther64, Get(s, "Analysis"), null);
        Check(problem != null && problem.ToString().Contains("64"), "a 64-bit patch for a 32-bit game is explained: " + problem);
        Call(s, "AcceptPatchCheck", Get(s, "PatchTicket"), problem);
        Same("PatchRejected", Get(s, "Phase").ToString(), "and blocks the installation");

        Title("GameSession: request is a copy");
        Call(s, "ChoosePatch", patchOther32);
        Call(s, "AcceptPatchCheck", Get(s, "PatchTicket"), (object)null);
        object request = Call(s, "CreateRequest");
        Call(s, "ChoosePatch", patchB);
        Call(s, "SelectGame", gameA);
        Same(gameB, Get(request, "Game"), "the confirmed game stays");
        Same(patchOther32, Get(request, "Patch"), "the confirmed patch stays");

        Title("GameSession: font settings");
        s = New("GameSession");
        object mine = New("FontPreset"); Set(mine, "OverrideFont", true); Set(mine, "Face", "Arial"); Set(mine, "Height", 120);
        Call(s, "EditPreset", mine);
        Call(s, "SelectGame", gameA);
        ticket = (int)Call(s, "BeginScan", false);
        Call(s, "Accept", ticket, scanA);
        Same("Arial", Get(s, "Preset.Face"), "settings typed before choosing a game are kept");
        Same("User", Get(s, "PresetOrigin").ToString(), "and shown as the user's own");
        object theirs = New("FontPreset"); Set(theirs, "Face", "Tahoma"); Set(theirs, "OverrideFont", true);
        Set(scanB, "GamePreset", theirs);
        Set(Get(scanB, "Install"), "Installed", true);
        Call(s, "SelectGame", gameB);
        ticket = (int)Call(s, "BeginScan", false);
        Call(s, "Accept", ticket, scanB);
        Same("Tahoma", Get(s, "Preset.Face"), "an installed game shows its own settings");
        Same(true, Get(s, "HasOtherDraft"), "and offers the earlier edits");
        Call(s, "UseDraft");
        Same("Arial", Get(s, "Preset.Face"), "which can be taken back");
    }

    // ---- Form -------------------------------------------------------------------------------

    static void FormChecks() {
        Title("Window: switching games");
        Form form = NewForm();
        Same("Empty", Phase(form), "starts empty");
        Same("選擇遊戲…", Find(form, "primary").Text, "main action asks for the game");
        Choose(form, gameA);
        Same(patchA, PatchBox(form), "A: own patch in the field");
        Same("Ready", Phase(form), "A: ready");
        Find(form, "game").Text = gameB;
        Same("", PatchBox(form), "B chosen: A's patch leaves the field immediately");
        Same(false, Find(form, "primary").Enabled, "B chosen: nothing can be installed while analyzing");
        Check(Until(() => Settled(form), 60), "B analyzed");
        Same(patchB, PatchBox(form), "B: own patch in the field");
        Check(Get(form, "analysis") != null, "verify-qol.ps1 can still read the analysis field");
        Choose(form, gameC);
        Same("", PatchBox(form), "C: no patch is invented");
        Same("選擇漢化補丁…", Find(form, "primary").Text, "C: main action asks for the patch");

        Title("Window: races");
        for (int i = 0; i < 5; i++) {
            Find(form, "game").Text = gameA;
            Pump(i * 110);
            Find(form, "game").Text = gameB;
            Check(Until(() => Settled(form), 60) && PatchBox(form) == patchB && (string)Get(form, "session.GamePath") == gameB, "A then B after " + i * 110 + " ms ends with B and B's patch");
        }
        Find(form, "game").Text = gameC;
        Until(() => !((System.Windows.Forms.Timer)Get(form, "debounce")).Enabled, 10);
        Find(form, "patch").Text = patchOther64;
        Check(Until(() => Settled(form), 60), "C analyzed while the patch field changed");
        Same(patchOther64, PatchBox(form), "the typed patch survives the analysis");
        Same("Ready", Phase(form), "and is checked and accepted");
        Find(form, "patch").Text = patchOther32;
        Check(Until(() => Phase(form) == "PatchRejected", 30), "a 32-bit patch for the 64-bit game is rejected: " + BannerTitle(form));
        Find(form, "game").Text = Path.Combine(games, "nowhere", "game.exe");
        Check(Until(() => Phase(form) == "NotFound", 30), "a missing EXE is reported: " + BannerTitle(form));

        Title("Window: recent games");
        var list = (ListBox)Get(form, "recentList");
        Same(3, list.Items.Count, "three analyzed games are listed");
        list.SelectedIndex = list.Items.Cast<object>().ToList().FindIndex(i => (string)Get(i, "Path") == gameA);
        Check(Until(() => Settled(form), 60) && PatchBox(form) == patchA, "one click switches back to A with A's patch");

        Title("Window: language, theme and mini mode keep the state");
        Choose(form, gameC);
        Find(form, "patch").Text = patchOther64;
        Until(() => Phase(form) == "Ready", 30);
        Call(form, "ToggleAdvanced");
        ((RadioButton)((Array)Get(((IList)Get(form, "viewPanels"))[0], "startup")).GetValue(1)).Checked = true;
        ((TextBox)Find(form, "sample")).Text = "sample text";
        form.GetType().GetMethod("SelectPage").Invoke(form, new object[] { 1 });
        ((CheckBox)Find(form, "replaceFont")).Checked = true;
        ((NumericUpDown)Find(form, "height")).Value = 130;
        foreach (string toggle in new[] { "language", "theme", "mini", "mini", "language" }) {
            ((Button)Find(form, toggle)).PerformClick();
            Pump(100);
            Until(() => Settled(form), 60);
            Same(patchOther64 + "|Deferred|True|130|sample text|1", string.Join("|", PatchBox(form), Get(form, "session.Startup"), Get(form, "AdvancedOpen"), ((NumericUpDown)Find(form, "height")).Value, ((TextBox)Find(form, "sample")).Text, Get(form, "selectedView")), "state after switching " + toggle);
            if (toggle == "language") Same((bool)T("L").GetField("English").GetValue(null) ? "Install" : "安裝", Find(form, "tab0").Text, "the tabs are in the chosen language");
        }
        Close(form);
        form = (Form)Activator.CreateInstance(T("MainForm"), true);
        Same("zh", Get(form, "preferences.Language"), "the chosen language is saved");
        Same(3, ((IList)Get(form, "preferences.Games")).Count, "the recent games are saved");
        form.Dispose();
    }

    // ---- Installing for real ----------------------------------------------------------------

    /// <summary>Waits for the review, hands it to the action and presses a button in it.</summary>
    static void AnswerReview(Action<Form> look, string button) {
        var timer = new System.Windows.Forms.Timer { Interval = 50 };
        timer.Tick += delegate {
            Form dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Name == "ReviewDialog");
            if (dialog == null) return;
            timer.Dispose();
            try { look(dialog); }
            catch (Exception e) { Fail("review: " + e); }
            ((Button)Find(dialog, button)).PerformClick();
        };
        timer.Start();
    }

    static string AllText(Control root) {
        return string.Join("\n", Walk(root).Where(c => c.GetType().Name == "TextBlock" || c is ButtonBase).Select(c => c.Text));
    }

    static IEnumerable<Control> Walk(Control root) {
        foreach (Control child in root.Controls) {
            if (!child.Visible) continue;
            yield return child;
            foreach (Control inner in Walk(child)) yield return inner;
        }
    }

    static void InstallChecks() {
        Title("Review, install, start, restore (32-bit fixture, patch in a subfolder)");
        string root = Path.GetDirectoryName(gameB), before = Snapshot(root), patchBytes = Hash(patchB);
        Form form = NewForm();
        Choose(form, gameA);
        Choose(form, gameB);
        string review = null;
        AnswerReview(d => { review = AllText(d); Render(d, "review-install-dark-zh-native"); }, "cancel");
        ((Button)Find(form, "primary")).PerformClick();
        Check(Until(() => review != null && Settled(form), 60), "the review opens");
        Check(review.Contains(patchB) && !review.Contains(patchA), "it shows the full path of B's patch and nothing of A");
        Check(review.Contains(root), "it shows the target folder");
        foreach (string part in new[] { "version.dll", @"dll\translation_patch_", "winmm.dll", "FontHook.ini", "winmm.dll.bak", "進入點前", "Ctrl+Alt+F10" }) Check(review.Contains(part), "it lists " + part);
        Same(before, Snapshot(root), "cancelling changes nothing on disk");

        string planned = null;
        AnswerReview(d => planned = AllText(d), "confirm");
        ((Button)Find(form, "primary")).PerformClick();
        Check(Until(() => planned != null && Settled(form) && Phase(form) != "Ready", 120), "the installation finishes: " + Phase(form));
        Same("Waiting", Phase(form), "then waits for the first start");
        XElement record = XDocument.Load(Path.Combine(root, ".WinmmProxyMaker", "install.xml")).Root;
        Same(patchB, (string)record.Attribute("SourcePatch"), "B was installed from B's patch");
        string payload = Path.Combine(root, "dll", (string)record.Attribute("Payload"));
        Same(patchBytes, Hash(payload), "the installed copy has the bytes of B's patch");
        foreach (XElement f in record.Elements("File")) {
            string target = ((string)f.Attribute("Target")).Substring(root.Length + 1);
            Check(planned.Contains(target), "the review had announced " + target);
        }
        Same("Installed", Get(form, "session.PatchOrigin").ToString(), "the patch field now shows the installed source");

        ((Button)Find(form, "primary")).PerformClick();
        Check(Until(() => Phase(form) == "Loaded", 90), "starting the game from the tool updates the status by itself: " + Phase(form) + " " + Get(form, "session.Install.Reason"));

        Title("Applying font settings to the loaded game");
        form.GetType().GetMethod("SelectPage").Invoke(form, new object[] { 1 });
        ((CheckBox)Find(form, "replaceFont")).Checked = true;
        ((NumericUpDown)Find(form, "height")).Value = 110;
        ((Button)Find(form, "apply")).PerformClick();
        Check(Until(() => Settled(form) && Get(form, "Notice") != null, 60), "settings are applied");
        Check(File.ReadAllText(Path.Combine(root, "FontHook.ini")).Contains("FontHeightScale1000=1100"), "FontHook.ini has the new height");
        Same(true, Get(form, "session.Preset.OverrideFont"), "the font switch still shows what is installed");

        Title("Update and restore");
        SelectPage(form, 0);
        AnswerReview(d => planned = AllText(d), "confirm");
        ((Button)Find(form, "update")).PerformClick();
        Pump(200);
        Check(Until(() => Settled(form) && Phase(form) == "Waiting", 120), "the update finishes: " + Phase(form) + " / " + BannerTitle(form) + " / " + Describe(form));
        Check(planned.Contains("確認更新"), "its review says it is an update");
        Check(planned.Contains(@"dll\winmm.dll.bak") && File.Exists(patchB + ".bak"), "it names the backup the original gets again");
        AnswerReview(d => planned = AllText(d), "confirm");
        ((Button)Find(form, "restore")).PerformClick();
        Pump(200);
        Check(Until(() => Settled(form) && Phase(form) == "Ready", 60), "restoring finishes: " + Phase(form));
        string after = Snapshot(root);
        Same(before, after, "every file is back as it was");
        Same(patchB, PatchBox(form), "and B's patch is found again");
        Close(form);
    }

    static string Describe(Form form) {
        object notice = Get(form, "Notice");
        return "update enabled " + Find(form, "update").Enabled + ", visible " + Find(form, "update").Visible + ", can install " + Get(form, "session.CanInstall") + ", patch " + Get(form, "session.PatchOrigin") + " " + Get(form, "session.PatchProblem")
            + (notice == null ? "" : ", notice " + Get(notice, "Title") + ": " + Get(notice, "Detail"));
    }

    // ---- States -----------------------------------------------------------------------------

    static object InstallState(bool loaded, string reason, bool outdated, params string[] modified) {
        object state = New("InstallState");
        Set(state, "Installed", true); Set(state, "Loaded", loaded); Set(state, "Reason", reason); Set(state, "HostOutdated", outdated); Set(state, "Version", "1.5.0");
        foreach (string file in modified) ((IList)Get(state, "Modified")).Add(file);
        return state;
    }

    static object Record(string game, string patch, bool ran) {
        object record = New("InstallRecord");
        string root = Path.GetDirectoryName(game);
        Set(record, "Root", root); Set(record, "Host", "version.dll"); Set(record, "SourcePatch", patch); Set(record, "Payload", "translation_patch_8c1f03ab.dll"); Set(record, "ProxyLog", Path.Combine(root, "version.dll.proxy.log"));
        foreach (string[] file in new[] {
            new[] { "winmm.dll", "SimpleFontHook", "1" }, new[] { "version.dll", English ? "Proxy that loads the patch" : "載入代理，負責載入漢化", "0" },
            new[] { "translation_patch_8c1f03ab.dll", English ? "Exact copy of the localization patch" : "漢化補丁的完整副本", "0" }, new[] { "FontHook.ini", English ? "Font and hotkey settings" : "字型與快捷鍵設定", "0" } }) {
            object f = New("RecordedFile");
            Set(f, "Target", Path.Combine(root, file[0])); Set(f, "Relative", file[0]); Set(f, "Role", file[1]); Set(f, "Existed", file[2] == "1");
            if (file[2] == "1") Set(f, "VisibleBackup", Path.Combine(root, file[0] + ".bak"));
            ((IList)Get(record, "Files")).Add(f);
        }
        if (ran) Set(record, "LastRun", new DateTime(2026, 1, 15, 20, 30, 0));
        return record;
    }

    static bool English { get { return (bool)T("L").GetField("English").GetValue(null); } }

    /// <summary>Puts the window into a state without touching any file. Background checks stay off.</summary>
    static void Show(Form form, string state) {
        ((System.Windows.Forms.Timer)Get(form, "poll")).Stop();
        ((System.Windows.Forms.Timer)Get(form, "debounce")).Stop();
        Set(form, "Notice", null);
        Set(form, "BusyText", null);
        object s = Session(form);
        string game = state == "NoHost" ? gameNoHost : state == "NeedsPatch" ? gameC : gameA;
        // Leaving the game first drops what the previous state left behind.
        Call(s, "SelectGame", "");
        if (state != "Empty") Call(s, "SelectGame", game);
        if (state == "Empty") { Call(form, "RenderPages"); return; }
        if (state == "NotFound") { Call(s, "SelectGame", Path.Combine(games, "Sample Game", "gmae.exe")); Call(form, "RenderPages"); return; }
        object scan = Scan(game);
        if (state == "NoHost") foreach (string[] skip in new[] { new[] { "dxgi.dll", English ? "Windows loads this DLL from its own folder only" : "Windows 只會從自己的資料夾載入這個 DLL" }, new[] { "opengl32.dll", English ? "this version has no proxy for it" : "這個版本沒有對應的代理" } }) {
            object host = New("SkippedHost"); Set(host, "Name", skip[0]); Set(host, "Reason", skip[1]);
            ((IList)Get(scan, "Analysis.Skipped")).Add(host);
        }
        if (state == "AnalysisFailed") { Set(scan, "Analysis", null); Set(scan, "AnalysisError", English ? "Not a valid PE file" : "不是有效的 PE 檔案"); }
        string root = Path.GetDirectoryName(game);
        if (state == "Waiting" || state == "Loaded" || state == "LoadFailed" || state == "Modified" || state == "HostOutdated" || state == "LegacyInstall" || state == "Interrupted") {
            object install = state == "Loaded" ? InstallState(true, English ? "Loaded" : "漢化與 SimpleFontHook 已成功載入", false)
                : state == "LoadFailed" ? InstallState(false, English ? "The patch failed to load: a DLL it depends on is missing (error 126)" : "漢化補丁載入失敗：找不到它需要的其他 DLL（錯誤 126）", false)
                : state == "Modified" ? InstallState(false, "", false, Path.Combine(root, "version.dll"), Path.Combine(root, "winmm.dll"))
                : InstallState(false, "", state == "HostOutdated");
            Set(install, "SourcePatch", patchA);
            object record = Record(game, patchA, state == "Loaded" || state == "LoadFailed");
            Set(record, "Legacy", state == "LegacyInstall");
            Set(record, "Pending", state == "Interrupted");
            Set(scan, "Install", install); Set(scan, "Record", record);
        }
        int ticket = (int)Call(s, "BeginScan", false);
        if (state == "Analyzing") { Call(form, "RenderPages"); return; }
        Call(s, "Accept", ticket, scan);
        if (state == "PatchRejected") { Call(s, "ChoosePatch", patchOther32); Call(s, "AcceptPatchCheck", Get(s, "PatchTicket"), CallStatic("GameScan", "PatchProblem", patchOther32, Get(s, "Analysis"), null)); }
        if (state == "Busy") Set(form, "BusyText", English ? "Installing…" : "正在安裝…");
        Call(form, "RenderPages");
        if (state == "Error") Call(form, "Tell", Value("Tone", "Error"), English ? "The operation did not finish" : "操作沒有完成", English ? "A file is in use. Close the game and its launcher, then try again." : "有檔案正在使用中。請關閉遊戲和啟動器後再試一次。");
    }

    static readonly string[] AllStates = { "Empty", "NotFound", "Analyzing", "AnalysisFailed", "NoHost", "NeedsPatch", "PatchRejected", "Ready", "Waiting", "Loaded", "LoadFailed", "Modified", "HostOutdated", "LegacyInstall", "Interrupted" };

    static void StateChecks() {
        Title("Every state: phase, banner, one main action");
        Form form = NewForm();
        foreach (string state in AllStates) {
            Show(form, state);
            Same(state, Phase(form), "phase " + state + ": " + BannerTitle(form));
            Control page = (Control)((IList)Get(form, "viewPanels"))[0];
            int mains = Walk(page).Count(c => c.GetType().Name == "ActionButton" && Get(c, "Kind").ToString() == "Primary");
            Same(1, mains, state + " has one main action: " + Find(form, "primary").Text);
        }
        Show(form, "NoHost");
        Check(AllText((Control)((IList)Get(form, "viewPanels"))[0]).Contains("opengl32.dll"), "skipped hosts are listed with their reasons");
        Show(form, "Modified");
        Check(AllText((Control)((IList)Get(form, "viewPanels"))[0]).Contains("version.dll"), "modified files are listed");

        Title("Mini mode still shows errors");
        ((Button)Find(form, "mini")).PerformClick();
        Pump(200);
        Show(form, "Error");
        Control notice = (Control)Get(((IList)Get(form, "viewPanels"))[0], "notice");
        Check(notice.Visible && notice.Height > 20 && ((Control)Get(notice, "detail")).Text.Contains("正在使用中"), "the notice is on screen");
        Close(form);

        Title("Restore with modified files");
        object install = InstallState(false, "", false, Path.Combine(Path.GetDirectoryName(gameA), "version.dll"));
        object content = CallStatic("ReviewContent", "ForRestore", gameA, Record(gameA, patchA, false), install);
        Same("備份後還原", Get(content, "Confirm"), "the button says what happens");
        Check(((string)Get(content, "Warning")).Contains("1 個檔案"), "the warning counts the files");
        Same(true, Get(content, "Danger"), "Enter does not confirm it");

        Title("Restore with a lost backup");
        install = InstallState(false, "", false);
        ((IList)Get(install, "Lost")).Add(Path.Combine(Path.GetDirectoryName(gameA), "winmm.dll"));
        content = CallStatic("ReviewContent", "ForRestore", gameA, Record(gameA, patchA, false), install);
        Check(((string)Get(content, "Warning")).Contains("1 個原檔的備份"), "the warning says that a backup is gone");
        object plan = CallStatic("InstallPlan", "ForRestore", Record(gameA, patchA, false), install);
        Check(((IList)Get(plan, "Items")).Cast<object>().Any(i => Get(i, "Action").ToString() == "Keep" && (string)Get(i, "Path") == "winmm.dll"), "the list says that the file stays");
    }

    // ---- Keyboard, drag and drop, resources -------------------------------------------------

    static bool Key(Control control, Keys key) { return (bool)Call(control, "ProcessCmdKey", new Message(), key); }

    static void InputChecks() {
        Title("Hotkey field");
        Form form = NewForm();
        form.GetType().GetMethod("SelectPage").Invoke(form, new object[] { 1 });
        Control box = Find(form, "hotkey");
        Same("Ctrl+Alt+F10", box.Text, "shows the default");
        Same(false, Key(box, Keys.Tab), "Tab leaves the field");
        Same(false, Key(box, Keys.Escape), "Esc is not swallowed");
        ((Button)box).PerformClick();
        Same(true, Get(box, "Recording"), "a click starts recording");
        Key(box, Keys.Escape);
        Same(false, Get(box, "Recording"), "Esc stops it");
        Same("Ctrl+Alt+F10", box.Text, "without a change");
        ((Button)box).PerformClick();
        Same(false, Key(box, Keys.Tab), "Tab also leaves while recording");
        ((Button)box).PerformClick();
        Key(box, Keys.F12);
        Same(true, Get(box, "Recording"), "F12 is refused");
        Check(AllText((Control)((IList)Get(form, "viewPanels"))[1]).Contains("F12"), "with the reason next to the field");
        Key(box, Keys.A);
        Same(true, Get(box, "Recording"), "a single letter is refused");
        Key(box, Keys.Control | Keys.Shift | Keys.F9);
        Same("Ctrl+Shift+F9", box.Text, "a combination is recorded");
        Same(120, Get(form, "session.Preset.Vk"), "and stored");

        Title("Every input has an accessible name and can be reached with Tab");
        foreach (Control page in (IList)Get(form, "viewPanels")) {
            Show(form, "Ready");
            form.GetType().GetMethod("SelectPage").Invoke(form, new object[] { ((IList)Get(form, "viewPanels")).IndexOf(page) });
            if (!(bool)Get(form, "AdvancedOpen")) Call(form, "ToggleAdvanced");
            foreach (Control c in Walk(page).Where(c => c is TextBox || c is ComboBox || c is NumericUpDown || c is ButtonBase).Where(c => !(c.Parent is UpDownBase))) {
                if (string.IsNullOrEmpty(c.AccessibilityObject.Name)) Fail("no accessible name: " + c.GetType().Name + " " + c.Name);
                else if (!c.TabStop && !(c is RadioButton)) Fail("not reachable with Tab: " + c.Name);
                else passed++;
            }
        }

        Title("Drag and drop");
        Drop(form, true, gameB);
        Check(Until(() => Settled(form), 60) && PatchBox(form) == patchB, "dropping an EXE chooses the game and finds its patch");
        Drop(form, true, patchOther32);
        Check(Until(() => Settled(form), 60) && PatchBox(form) == patchOther32, "dropping a DLL sets the patch of this game");
        Drop(form, true, gameC, patchOther64);
        Check(Until(() => Settled(form), 60) && PatchBox(form) == patchOther64 && (string)Get(form, "session.GamePath") == gameC, "dropping both sets both");
        Drop(form, false, Path.Combine(games, "Downloads"));
        Same(gameC, Get(form, "session.GamePath"), "other files change nothing");
        Close(form);
        form = NewForm();
        Drop(form, false, patchOther64);
        Same("", PatchBox(form), "a DLL without a game is refused");

        Title("Rebuilding does not leak");
        Action rebuild = delegate { Set(form, "dpi", Get(form, "dpi")); Call(form, "Rebuild"); Application.DoEvents(); };
        for (int i = 0; i < 5; i++) rebuild();
        GC.Collect(); GC.WaitForPendingFinalizers();
        int gdi = Objects(0), user = Objects(1);
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < 30; i++) rebuild();
        Console.WriteLine("one rebuild takes " + clock.ElapsedMilliseconds / 30 + " ms");
        GC.Collect(); GC.WaitForPendingFinalizers();
        int gdiNow = Objects(0), userNow = Objects(1);
        Check(gdiNow - gdi < 30 && userNow - user < 30, "30 rebuilds: GDI objects " + gdi + " to " + gdiNow + ", window handles " + user + " to " + userNow);

        Title("The font name field uses the colours of the theme");
        foreach (bool dark in new[] { true, false }) foreach (bool replace in new[] { true, false }) {
            Configure(form, dark, false, false);
            object preset = New("FontPreset");
            Set(preset, "OverrideFont", replace); Set(preset, "Face", replace ? "Segoe UI" : "Microsoft JhengHei");
            Call(form, "EditPreset", preset);
            SelectPage(form, 1);
            Application.DoEvents();
            var face = (ComboBox)Find(form, "face");
            int input = ((Color)Get(form, "ui.Theme.Input")).ToArgb(), highlight = SystemColors.Highlight.ToArgb(), wrong = 0;
            Rectangle inside = Rectangle.Inflate(form.RectangleToClient(face.RectangleToScreen(face.ClientRectangle)), -8, -8);
            using (Bitmap picture = Draw(form)) {
                // The right half is empty: the names are short.
                for (int y = inside.Top; y < inside.Bottom; y++) for (int x = inside.Left; x < inside.Right - 40; x++) {
                    int pixel = picture.GetPixel(x, y).ToArgb();
                    if (pixel == highlight || x > inside.Left + inside.Width / 2 && pixel != input) wrong++;
                }
            }
            Render(form, "font-name-" + (dark ? "dark" : "light") + (replace ? "" : "-disabled"));
            Check(wrong == 0 && face.Enabled == replace, (dark ? "dark" : "light") + (replace ? ", editable" : ", disabled") + ": background without gaps or selection" + (wrong == 0 ? "" : ", " + wrong + " wrong pixels, " + face.SelectionLength + " characters selected, focus " + face.ContainsFocus));
        }
        Configure(form, true, false, false);

        Title("Painting at size zero");
        Control preview = Walk(form).Concat(((IList)Get(form, "viewPanels")).Cast<Control>().SelectMany(p => All(p))).First(c => c.GetType().Name == "FontPreview");
        using (var bitmap = new Bitmap(10, 10)) using (Graphics g = Graphics.FromImage(bitmap)) {
            foreach (Size size in new[] { Size.Empty, new Size(1, 1), new Size(3, 2) }) { preview.Size = size; Call(preview, "OnPaint", new PaintEventArgs(g, new Rectangle(0, 0, 10, 10))); }
        }
        Check(true, "the preview paints at 0x0, 1x1 and 3x2");
        Close(form);
    }

    static IEnumerable<Control> All(Control root) { foreach (Control c in root.Controls) { yield return c; foreach (Control inner in All(c)) yield return inner; } }

    static void Drop(Form form, bool accepted, params string[] files) {
        var e = new DragEventArgs(new DataObject(DataFormats.FileDrop, files), 0, 0, 0, DragDropEffects.Copy, DragDropEffects.None);
        Call(form, "OnDragEnter", e);
        var overlay = (Control)Get(form, "overlay");
        Same(true, overlay.Visible, "the overlay appears for " + string.Join(" + ", files.Select(Path.GetFileName)));
        Same(accepted ? DragDropEffects.Copy : DragDropEffects.None, e.Effect, "and the drop is " + (accepted ? "accepted" : "refused"));
        // Drawn on its own: DrawToBitmap paints siblings in the wrong order.
        using (var picture = new Bitmap(overlay.Width, overlay.Height)) {
            overlay.DrawToBitmap(picture, overlay.ClientRectangle);
            picture.Save(Path.Combine(output, "drop-" + (accepted ? "accepted" : "refused") + ".png"), ImageFormat.Png);
        }
        Call(form, "OnDragDrop", e);
        Same(false, overlay.Visible, "the overlay goes away");
    }

    // ---- Looks ------------------------------------------------------------------------------

    /// <summary>Also makes windows larger than the screen, which Windows otherwise prevents: the pictures must not depend on the computer.</summary>
    static void SetClientSize(Form form, int width, int height) {
        const uint NoMove = 2, NoZOrder = 4, NoActivate = 0x10, NoSendChanging = 0x400;
        SetWindowPos(form.Handle, IntPtr.Zero, 0, 0, width + form.Width - form.ClientSize.Width, height + form.Height - form.ClientSize.Height, NoMove | NoZOrder | NoActivate | NoSendChanging);
        if (form.ClientSize != new Size(width, height)) throw new InvalidOperationException("The window has " + form.ClientSize + " instead of " + new Size(width, height));
    }

    static void SetDpi(Form form, int dpi, int width, int height) {
        const int DpiChanged = 0x02E0;
        // The same message Windows sends when the window moves to a monitor with another scale.
        int w = width * dpi / 96, h = height * dpi / 96;
        var suggested = new Rect { Left = 0, Top = 0, Right = w + form.Width - form.ClientSize.Width, Bottom = h + form.Height - form.ClientSize.Height };
        SendMessage(form.Handle, DpiChanged, new IntPtr(dpi << 16 | dpi), ref suggested);
        SetClientSize(form, w, h);
        Application.DoEvents();
    }

    static void Configure(Form form, bool dark, bool english, bool highContrast) {
        Set(Get(form, "preferences"), "Dark", dark);
        T("L").GetField("English").SetValue(null, english);
        Set(form, "highContrast", highContrast);
        Set(form, "SampleText", (english ? "“Dreams and promises bloom in this city.”" : "「夢想與約定，在這座城市綻放。」") + "\r\n繁體中文 · 简体中文 · 日本語の文字\r\nABC abc 0123456789");
        Call(form, "Rebuild");
    }

    static void SelectPage(Form form, int page) { form.GetType().GetMethod("SelectPage").Invoke(form, new object[] { page }); Application.DoEvents(); }

    static Bitmap Draw(Form form) {
        using (var whole = new Bitmap(form.Width, form.Height, PixelFormat.Format32bppArgb)) {
            form.DrawToBitmap(whole, new Rectangle(Point.Empty, form.Size));
            Point origin = form.PointToScreen(Point.Empty);
            var client = new Rectangle(origin.X - form.Left, origin.Y - form.Top, form.ClientSize.Width, form.ClientSize.Height);
            // Clone would only say "out of memory".
            if (!new Rectangle(Point.Empty, whole.Size).Contains(client))
                throw new InvalidOperationException("The window " + form.Bounds + " does not contain its client area " + client + "; limits " + form.MinimumSize + " to " + form.MaximumSize + ", state " + form.WindowState + ", screen " + Screen.FromControl(form));
            return whole.Clone(client, PixelFormat.Format24bppRgb);
        }
    }

    static void Render(Form form, string name) {
        Application.DoEvents();
        using (Bitmap picture = Draw(form)) picture.Save(Path.Combine(output, name + ".png"), ImageFormat.Png);
    }

    static int measured;

    /// <summary>Measures every visible text on its own and compares it with the room it has.</summary>
    static List<string> Clipped(Form form) {
        var problems = new List<string>();
        const TextFormatFlags Plain = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        // With a device context, as for painting: without one TextRenderer adds padding whatever the flags say.
        using (var surface = new Bitmap(1, 1))
        using (Graphics dc = Graphics.FromImage(surface))
        foreach (Control c in Walk(form)) {
            string kind = c.GetType().Name;
            var parent = c.Parent;
            if (c.Text.Length > 0 && (kind == "TextBlock" || c is ButtonBase || c is ComboBox)) {
                measured++;
                int width = TextRenderer.MeasureText(dc, c.Text, c.Font, Size.Empty, Plain).Width;
                bool cut = false;
                if (kind == "TextBlock") cut = (bool)Get(c, "SingleLine") ? width > c.Width && string.IsNullOrEmpty(((ToolTip)Get(form, "ui.Tips")).GetToolTip(c))
                    : TextRenderer.MeasureText(dc, c.Text, c.Font, new Size(c.Width, int.MaxValue), Plain | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height > c.Height;
                else if (kind == "ActionButton") cut = width > c.Width - 8;
                else if (kind == "CheckOption" || kind == "RadioOption") cut = (bool)Get(c, "IsCut");
                else if (kind == "HotkeyBox") cut = width > c.Width - 16;
                else if (kind == "FlatCombo" && ((ComboBox)c).DropDownStyle == ComboBoxStyle.DropDownList) cut = width > c.Width - 40 && string.IsNullOrEmpty(((ToolTip)Get(form, "ui.Tips")).GetToolTip(c));
                if (cut) problems.Add(kind + " \"" + c.Text + "\" needs " + width + " has " + c.Size);
            }
            if (parent.GetType().Name == "Box" && c.Height > 0 && !parent.ClientRectangle.Contains(c.Bounds)) problems.Add(kind + " \"" + c.Text + "\" " + c.Bounds + " leaves its parent " + parent.ClientSize);
            if (parent.GetType().Name == "Box" && c.Height > 0)
                foreach (Control other in parent.Controls)
                    if (other != c && other.Visible && other.Height > 0 && other.Width > 0 && c.Width > 0 && other.Bounds.IntersectsWith(c.Bounds)) problems.Add(kind + " \"" + c.Text + "\" overlaps \"" + other.Text + "\"");
        }
        return problems;
    }

    static double Luminance(Color c) {
        Func<int, double> channel = v => { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); };
        return 0.2126 * channel(c.R) + 0.7152 * channel(c.G) + 0.0722 * channel(c.B);
    }

    static double Contrast(Color a, Color b) { double x = Luminance(a), y = Luminance(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

    static void LookChecks() {
        Title("Contrast (WCAG: text 4.5, input frames 3.0)");
        foreach (bool dark in new[] { true, false }) {
            object theme = CallStatic("Theme", "Create", dark, false);
            double worst = 99; string where = "";
            foreach (string text in new[] { "Text", "Muted", "Link", "Info", "Success", "Warning", "Error" })
                foreach (string back in new[] { "Window", "Surface", "Sidebar" }) {
                    double ratio = Contrast((Color)Get(theme, text), (Color)Get(theme, back));
                    if (ratio < worst) { worst = ratio; where = text + " on " + back; }
                }
            double button = Contrast((Color)Get(theme, "OnAccent"), (Color)Get(theme, "Accent")), selected = Contrast((Color)Get(theme, "Muted"), (Color)Get(theme, "Selected")), frame = Math.Min(Contrast((Color)Get(theme, "FieldBorder"), (Color)Get(theme, "Input")), Contrast((Color)Get(theme, "FieldBorder"), (Color)Get(theme, "Surface")));
            Check(worst >= 4.5 && button >= 4.5 && selected >= 4.5 && frame >= 3, (dark ? "dark" : "light") + string.Format(": worst text {0:0.0} ({1}), button {2:0.0}, selection {3:0.0}, frames {4:0.0}", worst, where, button, selected, frame));
        }

        Form form = NewForm();
        ((System.Windows.Forms.Timer)Get(form, "poll")).Stop();
        int pictures = 0;
        foreach (int dpi in new[] { 96, 144, 192 })
            foreach (bool english in new[] { false, true })
                foreach (bool dark in new[] { true, false }) {
                    Configure(form, dark, english, false);
                    SetDpi(form, dpi, 980, 800);
                    string suffix = (dark ? "dark" : "light") + "-" + (english ? "en" : "zh") + "-" + dpi;
                    var problems = new List<string>();
                    // Both themes share one layout, so the light one only shows the main states.
                    foreach (string state in dark ? AllStates.Concat(new[] { "Busy", "Error" }) : new[] { "Empty", "Ready" }) {
                        Show(form, state);
                        SelectPage(form, 0);
                        problems.AddRange(Clipped(form).Select(p => state + ": " + p));
                        if (dpi == 144 && dark || state == "Ready" || state == "Empty") { Render(form, "install-" + state.ToLowerInvariant() + "-" + suffix); pictures++; }
                    }
                    Show(form, "Ready");
                    Call(form, "ToggleAdvanced");
                    problems.AddRange(Clipped(form).Select(p => "advanced: " + p));
                    ((Control)((IList)Get(form, "viewPanels"))[0]).GetType().GetProperty("ScrollPosition").SetValue(((IList)Get(form, "viewPanels"))[0], 160 * dpi / 96, null);
                    Render(form, "install-advanced-" + suffix); pictures++;
                    Call(form, "ToggleAdvanced");
                    Show(form, "Loaded");
                    foreach (int page in new[] { 1, 2 }) {
                        SelectPage(form, page);
                        problems.AddRange(Clipped(form).Select(p => "page " + page + ": " + p));
                        Render(form, (page == 1 ? "font-" : "help-") + suffix); pictures++;
                    }
                    // The smallest window the tool allows.
                    SetClientSize(form, 624 * dpi / 96, 442 * dpi / 96);
                    foreach (int page in new[] { 0, 1, 2 }) { SelectPage(form, page); problems.AddRange(Clipped(form).Select(p => "small page " + page + ": " + p)); if (dark && dpi == 96) { Render(form, "small-" + page + "-" + suffix); pictures++; } }
                    Set(Get(form, "preferences"), "Mini", true);
                    Call(form, "Rebuild");
                    SetClientSize(form, 620 * dpi / 96, 460 * dpi / 96);
                    SelectPage(form, 0);
                    foreach (string state in new[] { "Ready", "Error", "LoadFailed" }) { Show(form, state); problems.AddRange(Clipped(form).Select(p => "mini " + state + ": " + p)); if (state != "LoadFailed") { Render(form, "mini-" + state.ToLowerInvariant() + "-" + suffix); pictures++; } }
                    Set(Get(form, "preferences"), "Mini", false);
                    Set(form, "Notice", null);
                    foreach (string problem in problems.Distinct().Take(12)) Fail(suffix + ": " + problem);
                    if (problems.Count == 0) Check(true, suffix + ": nothing is clipped, overlapping or outside");
                }

        Title("High Contrast colours");
        foreach (bool english in new[] { false, true }) {
            Configure(form, true, english, true);
            SetDpi(form, 96, 980, 800);
            Show(form, "Ready");
            SelectPage(form, 0);
            Render(form, "install-ready-highcontrast-" + (english ? "en" : "zh")); pictures++;
            SelectPage(form, 1);
            Render(form, "font-highcontrast-" + (english ? "en" : "zh")); pictures++;
        }

        Title("Reviews");
        foreach (int dpi in new[] { 96, 192 })
            foreach (bool english in new[] { false, true }) {
                Configure(form, !english, english, false);
                Show(form, "Ready");
                foreach (string kind in new[] { "install", "restore" }) using (Form dialog = Review(form, kind, !english, dpi, false)) {
                    dialog.ShowInTaskbar = false;
                    dialog.Show();
                    Application.DoEvents();
                    List<string> problems = Clipped(dialog);
                    foreach (string problem in problems.Take(5)) Fail("review " + kind + " " + dpi + ": " + problem);
                    if (problems.Count == 0) Check(true, "review " + kind + (english ? " en " : " zh ") + dpi + ": nothing is clipped");
                    Render(dialog, "review-" + kind + "-" + (english ? "light-en-" : "dark-zh-") + dpi); pictures++;
                }
            }
        T("L").GetField("English").SetValue(null, false);
        Close(form);
        Console.WriteLine(pictures + " pictures, " + measured + " texts measured");
    }

    static Form Review(Form form, string kind, bool dark, int dpi, bool neutral) {
        object content;
        if (kind == "install") {
            object request = Call(Session(form), "CreateRequest");
            content = CallStatic("ReviewContent", "ForInstall", request, CallStatic("InstallPlan", "ForInstall", request));
        } else content = CallStatic("ReviewContent", "ForRestore", gameA, Record(gameA, patchA, false), InstallState(false, "", false, Path.Combine(Path.GetDirectoryName(gameA), "version.dll")));
        if (neutral) foreach (object section in (IList)Get(content, "Sections")) {
            Set(section, "Text", Neutral((string)Get(section, "Text")));
            foreach (object file in (IList)Get(section, "Files")) Set(file, "Path", Neutral((string)Get(file, "Path")));
        }
        return (Form)New("ReviewDialog", content, dark, false, dpi);
    }

    // ---- README screenshots -----------------------------------------------------------------

    static string Neutral(string text) { return text.Replace(games, @"D:\Games"); }

    /// <summary>Shows D:\Games instead of the temporary folder. Only the texts change; no such folder is touched.</summary>
    static void Neutralize(Form form) {
        object s = Session(form);
        foreach (string field in new[] { "GameText", "GamePath", "PatchText", "PatchPath" }) Set(s, field, Neutral((string)Get(s, field)));
        foreach (object candidate in (IList)Get(s, "Patches")) Set(candidate, "Path", Neutral((string)Get(candidate, "Path")));
        object record = Get(s, "Record");
        if (record != null) foreach (string field in new[] { "Root", "SourcePatch", "ProxyLog" }) Set(record, field, Neutral((string)Get(record, field)));
        var recent = (List<string>)Get(form, "preferences.Games");
        recent.Clear();
        recent.AddRange(new[] { @"D:\Games\Sample Game\game.exe", @"D:\Games\Another Game\game.exe", @"D:\Games\Third Game\launcher.exe" });
        Call(form, "RenderPages");
    }

    static void Shot(Form form, string name) {
        Application.DoEvents();
        using (Bitmap picture = Draw(form)) picture.Save(Path.Combine(screenshots, name + ".png"), ImageFormat.Png);
        Console.WriteLine("wrote " + name + ".png");
    }

    static void Screenshots() {
        Title("README screenshots");
        Form form = NewForm();
        ((System.Windows.Forms.Timer)Get(form, "poll")).Stop();
        foreach (bool english in new[] { false, true }) {
            string suffix = english ? "-en" : "";
            foreach (bool dark in new[] { true, false }) {
                Configure(form, dark, english, false);
                SetDpi(form, 96, 980, 800);
                ((StringBuilder)Get(form, "logText")).Length = 0;
                ((StringBuilder)Get(form, "logText")).Append(english ? "20:15:04  Analyzed: game.exe, 64-bit, usable entry DLLs: 1" : "20:15:04  分析完成：game.exe，64 位元，可用入口 1 個");
                Call(form, "Rebuild");
                Show(form, "Ready");
                Neutralize(form);
                SelectPage(form, 0);
                Shot(form, "install-" + (dark ? "dark" : "light") + suffix);
                if (!dark) continue;
                object preset = New("FontPreset");
                Set(preset, "OverrideFont", true); Set(preset, "Face", english ? "Segoe UI" : "Microsoft JhengHei"); Set(preset, "Height", 105);
                Call(form, "EditPreset", preset);
                SelectPage(form, 1);
                Shot(form, "font-dark" + suffix);
                Show(form, "Loaded");
                Neutralize(form);
                SelectPage(form, 2);
                ((Control)((IList)Get(form, "viewPanels"))[2]).GetType().GetProperty("ScrollPosition").SetValue(((IList)Get(form, "viewPanels"))[2], 0, null);
                Shot(form, "help-dark" + suffix);
                Set(Get(form, "preferences"), "Mini", true);
                Call(form, "Rebuild");
                SetClientSize(form, 620, 460);
                Show(form, "Loaded");
                Neutralize(form);
                SelectPage(form, 0);
                Shot(form, "mini-dark" + suffix);
                Set(Get(form, "preferences"), "Mini", false);
                Call(form, "Rebuild");
                Show(form, "Ready");
                using (Form dialog = Review(form, "install", true, 96, true)) { dialog.ShowInTaskbar = false; dialog.Show(); Shot(dialog, "review-dark" + suffix); }
                Call(Session(form), "EditPreset", New("FontPreset"));
            }
        }
        T("L").GetField("English").SetValue(null, false);
        Close(form);
    }
}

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
using System.Text.RegularExpressions;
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
        if (Runs("plan")) PlanChecks();
        if (Runs("patches")) PatchPlanChecks();
        if (Runs("keep")) KeepChecks();
        if (Runs("fonts")) FontChecks();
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
        object theirs = New("FontPreset"); Set(theirs, "Face", "Tahoma"); Set(theirs, "OverrideFont", true); Set(theirs, "Fields", Value("FontFields", "None"));
        Set(scanB, "GamePreset", theirs);
        Set(Get(scanB, "Install"), "Installed", true);
        Call(s, "SelectGame", gameB);
        ticket = (int)Call(s, "BeginScan", false);
        Call(s, "Accept", ticket, scanB);
        Same("Tahoma", Get(s, "Preset.Face"), "an installed game shows its own settings");
        Same(true, Get(s, "HasOtherDraft"), "and offers the earlier edits");
        Call(s, "UseDraft");
        Same("Arial", Get(s, "Preset.Face"), "which can be taken back");
        Same("Face, Height", Get(s, "Preset.Fields").ToString(), "and count only where they differ");

        Title("GameSession: a refused patch is checked again");
        string changed = Path.Combine(games, "Downloads", "late.dll");
        Copy(patchOther32, changed);
        s = Opened(gameA, changed);
        Check(Get(s, "PatchProblem") != null, "a 32-bit patch is refused");
        Patch(changed, "x64", "late");
        Same(true, Call(s, "ChoosePatch", changed), "choosing the same path again starts a check");
        Same("Analyzing", Get(s, "Phase").ToString(), "and says so");
        CheckPatch(s);
        Same("Ready", Get(s, "Phase").ToString(), "the file that is there now is accepted");
        Same(false, Call(s, "ChoosePatch", changed), "an accepted one is not checked over and over");
        Copy(patchOther32, changed);
        Analyze(s, gameA);
        CheckPatch(s);
        Same("PatchRejected", Get(s, "Phase").ToString(), "analyzing again checks the chosen patch as well");
        Patch(changed, "x64", "late");
        Analyze(s, gameA);
        CheckPatch(s);
        Same("Ready", Get(s, "Phase").ToString(), "also when it was refused before");
        Call(s, "SelectGame", gameB);
        Call(s, "SelectGame", gameA);
        Analyze(s, gameA);
        Same(changed, Get(s, "PatchPath"), "and it is still the choice after visiting another game");

        Title("GameSession: DLLs of other mods");
        string modded = Game("Modded Game", "x86"), moddedPatch = Patch(Path.Combine(games, "Modded Game", "dll", "winmm.dll"), "x86", "modded");
        object scan = Scan(modded);
        IList hosts = (IList)Get(scan, "Analysis.Candidates");
        Same("Ready", Get(Opened(modded, null), "Phase").ToString(), "without other mods there is a default");
        foreach (object h in hosts) Set(h, "Foreign", true);
        s = New("GameSession");
        Call(s, "SelectGame", modded);
        Call(s, "Accept", (int)Call(s, "BeginScan", false), scan);
        Same("NeedsHost", Get(s, "Phase").ToString(), "when every entry DLL belongs to another mod, none is chosen");
        Same("", Get(s, "Host"), "the choice is empty");
        Same(false, Get(s, "CanInstall"), "and nothing can be installed");
        Call(s, "ChooseHost", Get(hosts[0], "Name"));
        Same(true, Get(s, "CanInstall"), "after an explicit choice it can");
        Call(s, "Accept", (int)Call(s, "BeginScan", true), scan);
        Same(Get(hosts[0], "Name"), Get(s, "Host"), "which another analysis keeps");
        s = Opened(modded, null);
        Call(s, "Accept", (int)Call(s, "BeginScan", true), scan);
        Same("NeedsHost", Get(s, "Phase").ToString(), "a default that another mod took over in the meantime is dropped");

        Title("Preferences: two windows");
        string settings = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".WinmmProxyMaker");
        if (Directory.Exists(settings)) Directory.Delete(settings, true);
        object one = CallStatic("Preferences", "Load"), two = CallStatic("Preferences", "Load");
        Call(one, "Remember", @"C:\one.exe"); Call(one, "Remember", @"C:\both.exe"); Call(one, "Save");
        Call(two, "Remember", @"C:\two.exe"); Call(two, "Save");
        Same(@"C:\two.exe C:\both.exe C:\one.exe", SavedGames(), "both windows' games are kept, the last one first");
        Call(one, "Forget", @"C:\both.exe"); Call(one, "Save");
        Call(two, "Save");
        Same(@"C:\two.exe C:\one.exe", SavedGames(), "a removed game does not come back from the other window");
        Call(two, "Remember", @"C:\both.exe"); Call(two, "Save");
        Call(one, "Save");
        Same(@"C:\both.exe C:\two.exe C:\one.exe", SavedGames(), "unless it is opened there again");
        Directory.Delete(settings, true);
    }

    static string SavedGames() { return string.Join(" ", ((IEnumerable)Get(CallStatic("Preferences", "Load"), "Games")).Cast<string>()); }

    /// <summary>What the window does in the background after a patch was chosen.</summary>
    static void CheckPatch(object session) {
        if ((bool)Get(session, "checkingPatch")) Call(session, "AcceptPatchCheck", Get(session, "PatchTicket"), CallStatic("GameScan", "PatchProblem", Get(session, "PatchPath"), Get(session, "Analysis"), Get(session, "Record")));
    }

    static void Analyze(object session, string game) { Call(session, "Accept", (int)Call(session, "BeginScan", false), Scan(game)); }

    /// <summary>A session as the window has it after the game, and perhaps a patch, was chosen.</summary>
    static object Opened(string game, string patch) {
        object s = New("GameSession");
        Call(s, "SelectGame", game);
        Analyze(s, game);
        if (patch != null) Call(s, "ChoosePatch", patch);
        CheckPatch(s);
        return s;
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
        object window = CallStatic("Preferences", "Load");
        Call(window, "Forget", gameB); Call(window, "Save");
        Choose(form, gameB);
        ((Button)Find(form, "theme")).PerformClick();
        Check(SavedGames().Contains(gameB), "a game that another window removed is saved again when it is opened here");
        Choose(form, gameA);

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

    // ---- The review compared with what happens ----------------------------------------------

    /// <summary>
    /// Path below the folder and hash of every file, without the tool's own folder. Run by an administrator, an installation
    /// also leaves an empty log for the proxy, which the first start of the game would otherwise create.
    /// </summary>
    static Dictionary<string, string> Files(string folder) {
        return Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".proxy.log") || new FileInfo(f).Length > 0)
            .Select(f => f.Substring(folder.Length + 1)).Where(f => !f.StartsWith(@".WinmmProxyMaker\"))
            .ToDictionary(f => f, f => Hash(Path.Combine(folder, f)), StringComparer.OrdinalIgnoreCase);
    }

    static string Items(object plan) {
        return string.Join("\n", ((IEnumerable)Get(plan, "Items")).Cast<object>().Select(i => Get(i, "Action") + " " + Get(i, "Path") + "  (" + Get(i, "Note") + ")"));
    }

    /// <summary>Runs the action and checks that the review names every file that changed, and nothing that did not happen.</summary>
    static string Truth(string title, string root, object plan, Action run) {
        if (Get(plan, "Blocker") != null) { Fail(title + ": blocked: " + Get(plan, "Blocker")); return ""; }
        Dictionary<string, string> before = Files(root);
        run();
        Dictionary<string, string> after = Files(root);
        var wrong = new List<string>();
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (object item in (IEnumerable)Get(plan, "Items")) {
            string action = Get(item, "Action").ToString(), path = (string)Get(item, "Path"), note = (string)Get(item, "Note"), was, now;
            if (path.StartsWith(".WinmmProxyMaker")) continue;
            if (Path.IsPathRooted(path)) {
                if (action != "Keep" || path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) wrong.Add("full path: " + action + " " + path);
                continue;
            }
            // A patch called winmm.dll moves away and SimpleFontHook takes its place.
            if (!named.Add(path) && action != "Move") wrong.Add("named twice: " + path);
            before.TryGetValue(path, out was);
            after.TryGetValue(path, out now);
            bool good = action == "Add" ? was == null && now != null : action == "Update" ? was != null && now != null : action == "Replace" ? was != null && now != null && was != now
                : action == "Keep" ? was != null && was == now : action == "Restore" ? now != null && was != now : action == "Missing" ? was == null && now == null : was != null && (now == null || action == "Move" && was != now);
            if (!good) wrong.Add(action + " " + path + " is not what happened (" + (was == null ? "absent" : "there") + " before, " + (now == null ? "absent" : now == was ? "the same" : "different") + " after)");
            // "is kept as X" and "renamed to X" announce one more file each.
            Match copy = Regex.Match(note, @"(?:另存為|改名為) (.+)$");
            if (!copy.Success) continue;
            string name = Path.GetFileName(copy.Groups[1].Value), target = Path.Combine(Path.GetDirectoryName(path), name);
            if (name.Contains("（編號）")) {
                string pattern = "^" + Regex.Escape(target).Replace("（編號）", "[0-9a-f]{8}") + "$";
                target = after.Keys.FirstOrDefault(k => !before.ContainsKey(k) && Regex.IsMatch(k, pattern)) ?? target;
            }
            named.Add(target);
            if (!after.ContainsKey(target)) wrong.Add("announced, but not there: " + target);
            else if (was != null && after[target] != was && action != "Update") wrong.Add("announced, but not the old file: " + target);
        }
        foreach (string path in before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase)) {
            string was, now;
            before.TryGetValue(path, out was);
            after.TryGetValue(path, out now);
            if (was != now && !named.Contains(path)) wrong.Add("not announced: " + path + " (" + (was == null ? "new" : now == null ? "gone" : "changed") + ")");
        }
        Check(wrong.Count == 0, title + ": the review is what happens" + (wrong.Count == 0 ? "" : "\n      " + string.Join("\n      ", wrong) + "\n    review:\n" + Items(plan)));
        return Items(plan);
    }

    static string InstallTruth(string title, object session) {
        object request = Call(session, "CreateRequest");
        return Truth(title, (string)Get(request, "Root"), CallStatic("InstallPlan", "ForInstall", request), () => Call(request, "Execute", (Action<string>)delegate { }));
    }

    static string RestoreTruth(string title, string game, bool force = false) {
        object scan = Scan(game);
        return Truth(title, Path.GetDirectoryName(game), CallStatic("InstallPlan", "ForRestore", Get(scan, "Record"), Get(scan, "Install")), () => CallStatic("Integration", "Restore", CallStatic("Integration", "Marker", game), (Action<string>)delegate { }, force));
    }

    static string Write(string file, string text) {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, text, new UTF8Encoding(false));
        return file;
    }

    static void PlanChecks() {
        Title("Review and reality: a patch in a subfolder, all placements");
        foreach (string placement in new[] { "patch", "dll", "translation", "root" }) {
            string game = Game("In " + placement, "x86"), root = Path.GetDirectoryName(game);
            Patch(Path.Combine(root, "dll", "winmm.dll"), "x86", placement);
            string before = Snapshot(root);
            object s = Opened(game, null);
            Call(s, "ChoosePlacement", placement);
            InstallTruth(placement + ", install", s);
            string items = InstallTruth(placement + ", update", Opened(game, null));
            Check(items.Contains(@"Keep dll\winmm.dll.bak"), "the renamed original is listed as kept");
            RestoreTruth(placement + ", restore", game);
            Same(before, Snapshot(root), "every file is back as it was");
        }

        Title("Review and reality: a patch in the game folder with fonts");
        string fontGame = Game("Fonts", "x86"), fontRoot = Path.GetDirectoryName(fontGame);
        // The name between zeros is what the font search looks for.
        string fontPatch = Patch(Path.Combine(fontRoot, "winmm.dll"), "x86", "\0story.ttf\0");
        Write(Path.Combine(fontRoot, "story.ttf"), "the patch's font");
        Write(Path.Combine(fontRoot, "漢化補丁", "story.ttf"), "a font of the game");
        Write(Path.Combine(fontRoot, "version.dll"), "a DLL of another mod");
        Write(Path.Combine(fontRoot, "version.dll.bak"), "a backup of the user");
        string fontBefore = Snapshot(fontRoot);
        object f = Opened(fontGame, null);
        Same("NeedsHost", Get(f, "Phase").ToString(), "its only entry DLL belongs to another mod");
        Call(f, "ChooseHost", "version.dll");
        Call(f, "ChoosePlacement", "translation");
        string list = InstallTruth("fonts, install", f);
        Check(list.Contains(@"Replace 漢化補丁\story.ttf"), "the font of the game is listed as replaced");
        Check(list.Contains("Replace version.dll ") && list.Contains("（編號）"), "so is the DLL of the other mod, with a numbered backup");
        f = Opened(fontGame, null);
        Same("version.dll", Get(f, "Host"), "an update keeps the entry DLL, which is the tool's own now");
        list = InstallTruth("fonts, update", f);
        Check(list.Contains(@"Update 漢化補丁\story.ttf"), "an update lists the font as updated, not as removed");
        RestoreTruth("fonts, restore", fontGame);
        Same(fontBefore, Snapshot(fontRoot), "every file is back as it was");
        File.Delete(Path.Combine(fontRoot, "story.ttf"));
        f = Opened(fontGame, null);
        Call(f, "ChooseHost", "version.dll");
        Check(((string)Get(CallStatic("InstallPlan", "ForInstall", Call(f, "CreateRequest")), "Blocker") ?? "").Contains("story.ttf"), "a missing font is reported before anything is written");

    }

    static void PatchPlanChecks() {
        Title("Review and reality: a patch called winmm.dll.bak");
        string bakGame = Game("Bak", "x86"), bakRoot = Path.GetDirectoryName(bakGame), bakPatch = Patch(Path.Combine(bakRoot, "winmm.dll.bak"), "x86", "bak");
        string bakBefore = Snapshot(bakRoot);
        string list = InstallTruth("winmm.dll.bak, install", Opened(bakGame, bakPatch));
        Check(!list.Contains(".bak.bak") && list.Contains("Remove winmm.dll.bak"), "no .bak.bak is promised");
        // An administrator's installation leaves this empty log.
        string emptyLog = Write(Path.Combine(bakRoot, "version.dll.proxy.log"), "");
        list = InstallTruth("winmm.dll.bak, update", Opened(bakGame, null));
        Check(!list.Contains(".proxy.log"), "an update does not list an empty log");
        Write(emptyLog, "");
        list = RestoreTruth("winmm.dll.bak, restore", bakGame);
        Check(!list.Contains(".proxy.log") && !File.Exists(emptyLog), "a restore does not list it either, and deletes it");
        Same(bakBefore, Snapshot(bakRoot), "every file is back as it was");

        Title("Review and reality: updating with a different patch");
        string otherGame = Game("Other", "x86"), otherRoot = Path.GetDirectoryName(otherGame), firstPatch = Patch(Path.Combine(otherRoot, "dll", "winmm.dll"), "x86", "first");
        string otherBefore = Snapshot(otherRoot), firstHash = Hash(firstPatch);
        InstallTruth("first patch", Opened(otherGame, null));
        foreach (string log in new[] { "FontHook.trace.log", "version.dll.proxy.log" }) Write(Path.Combine(otherRoot, log), "log");
        list = InstallTruth("second patch", Opened(otherGame, patchOther32));
        Check(list.Contains(@"Restore dll\winmm.dll ") && list.Contains(@"Remove dll\winmm.dll.bak"), "the first patch returns and its .bak goes");
        Same(firstHash, Hash(firstPatch), "the first patch is the original again");
        RestoreTruth("second patch, restore", otherGame);
        Same(otherBefore, Snapshot(otherRoot), "every file is back as it was");

        Title("Review and reality: a record from before 1.5");
        InstallTruth("install", Opened(otherGame, null));
        string marker = Path.Combine(otherRoot, ".WinmmProxyMaker", "install.xml");
        XDocument record = XDocument.Load(marker);
        // Those versions did not write down which logs a restore deletes.
        record.Root.Element("Logs").Remove();
        record.Save(marker);
        foreach (string log in new[] { "FontHook.trace.log", "version.dll.proxy.log" }) Write(Path.Combine(otherRoot, log), "log");
        list = RestoreTruth("restore", otherGame);
        Check(list.Contains("Remove FontHook.trace.log") && list.Contains("Remove version.dll.proxy.log"), "both logs are listed");

        Title("Review and reality: every copy of the original is gone");
        InstallTruth("install", Opened(otherGame, null));
        foreach (string copy in Directory.GetFiles(otherRoot, "*", SearchOption.AllDirectories).Where(p => Hash(p) == firstHash)) File.Delete(copy);
        list = RestoreTruth("restore", otherGame, true);
        Check(list.Contains(@"Missing dll\winmm.dll "), "the original is listed as missing, not as kept");


        Title("Review and reality: installed files are gone");
        Patch(firstPatch, "x86", "first");
        InstallTruth("install", Opened(otherGame, null));
        foreach (string pattern in new[] { "FontHook.ini", "winmm.dll.bak", "translation_patch_*.dll" }) File.Delete(Directory.GetFiles(otherRoot, pattern, SearchOption.AllDirectories).Single());
        RestoreTruth("restore", otherGame);
        Same(otherBefore, Snapshot(otherRoot), "every file is back as it was");
    }

    static void KeepChecks() {
        Title("What an update takes from the installation");
        string keptGame = Game("Kept", "x86"), keptRoot = Path.GetDirectoryName(keptGame), ini = Path.Combine(keptRoot, "FontHook.ini");
        Patch(Path.Combine(keptRoot, "dll", "winmm.dll"), "x86", "kept");
        object kept = Opened(keptGame, null);
        Set(kept, "OriginalMode", "delete");
        InstallTruth("without a .bak, install", kept);
        kept = Opened(keptGame, null);
        Same("delete", Get(kept, "OriginalMode"), "the choice to keep no .bak");
        InstallTruth("without a .bak, update", kept);
        Same(0, Directory.GetFiles(keptRoot, "*.bak", SearchOption.AllDirectories).Length, "so none appears");
        const string menu = "[FontHook]\r\nEnableFontHook=1\r\nEnableFaceNameReplace=1\r\nFontNameW=微軟正黑體\r\nFontNameA=Microsoft JhengHei\r\nEnableFontWeight=1\r\nFontWeight=500\r\nEnableFontCharSpacing=1\r\nFontCharSpacing=40\r\n"
            + "EnableCharsetReplace=1\r\nForcedCharset=129\r\nPickerHotkeyVK=119\r\nPickerHotkeyModifiers=0\r\nPickerShowOnStartup=0\r\nPickerRequireGameWindow=1\r\n";
        Write(ini, menu);
        kept = Opened(keptGame, null);
        Same("True 微軟正黑體 40 129 F8", Get(kept, "Preset.OverrideFont") + " " + Get(kept, "Preset.Face") + " " + Get(kept, "Preset.Spacing") + " " + Get(kept, "Preset.Charset") + " " + Call(Get(kept, "Preset"), "HotkeyText"), "settings saved by the menu in the game are shown");
        Same(null, Get(kept, "PresetProblem"), "and are no reason to refuse");
        InstallTruth("settings from the game, update", kept);
        Same(menu, File.ReadAllText(ini), "an update without edits leaves FontHook.ini as it was");
        kept = Opened(keptGame, null);
        Edit(kept, "Height", 120);
        InstallTruth("edited settings, update", kept);
        Same(menu + "EnableFontHeightScale=1\r\nFontHeightScale1000=1200\r\n", File.ReadAllText(ini), "an edit changes only what was edited");
        kept = Opened(keptGame, null);
        Edit(kept, "OverrideFont", false);
        InstallTruth("replacement off, update", kept);
        Check(!Regex.IsMatch(File.ReadAllText(ini), @"Enable\w+=1"), "switching the replacement off switches it off in FontHook.ini");
        kept = Opened(keptGame, null);
        Same("False F8", Get(kept, "Preset.OverrideFont") + " " + Call(Get(kept, "Preset"), "HotkeyText"), "and the window shows that, with the hotkey unchanged");
        Write(ini, File.ReadAllText(ini).Replace("EnableFontHook=0", "EnableFontHook=1").Replace("EnableFaceNameReplace=0", "EnableFaceNameReplace=1"));
        Same(true, Get(Opened(keptGame, null), "Preset.OverrideFont"), "a font chosen later in the game turns the switch on again");
        using (File.Open(ini, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) kept = Opened(keptGame, null);
        Check((bool)Get(kept, "Install.Installed") && !(bool)Get(kept, "CanInstall") && Get(kept, "PresetProblem") != null, "settings that cannot be read are not replaced by others: " + Get(kept, "PresetProblem"));
        Same("", Get(kept, "Fingerprint"), "the next look at the status reads them again");

        Title("A game folder that was moved");
        string moved = Path.Combine(games, "Moved"), movedGame = Path.Combine(moved, "game.exe");
        Directory.Move(keptRoot, moved);
        kept = Opened(movedGame, null);
        Same("patch", Get(kept, "Placement"), "the placement stays");
        Same(Path.Combine(moved, "dll", "winmm.dll"), Get(kept, "PatchPath"), "the patch is looked for in the new folder");
        InstallTruth("moved, update", kept);
        RestoreTruth("moved, restore", movedGame);
    }

    /// <summary>Changes single settings, as the controls of the font page do.</summary>
    static void Edit(object session, params object[] namesAndValues) {
        object preset = Call(Get(session, "Preset"), "With", Value("FontFields", "All"));
        for (int i = 0; i < namesAndValues.Length; i += 2) Set(preset, (string)namesAndValues[i], namesAndValues[i + 1]);
        Call(session, "EditPreset", preset);
    }

    static string Shown(object session) { return string.Join(" ", Get(session, "Preset.OverrideFont"), Get(session, "Preset.Face"), Get(session, "Preset.Height"), Call(Get(session, "Preset"), "HotkeyText"), "changes " + Get(session, "Preset.Fields")); }

    static void ReadSettings(object session, string game, bool installed) { Call(session, "SettingsRead", CallStatic("GameScan", "ReadPreset", game, installed)); }

    static void FontChecks() {
        Title("Font edits: the menu in the game chose a font meanwhile");
        string game = Game("Edits", "x86"), ini = Path.Combine(Path.GetDirectoryName(game), "FontHook.ini");
        Patch(Path.Combine(Path.GetDirectoryName(game), "dll", "winmm.dll"), "x86", "edits");
        InstallTruth("default settings, install", Opened(game, null));
        object s = Opened(game, null);
        Edit(s, "Vk", 120, "Modifiers", 2);
        string menu = File.ReadAllText(ini).Replace("EnableFontHook=0", "EnableFontHook=1") + "EnableFaceNameReplace=1\r\nFontNameW=Arial\r\nFontNameA=Arial\r\nEnableFontHeightScale=1\r\nFontHeightScale1000=1200\r\n";
        Write(ini, menu);
        ReadSettings(s, game, true);
        Same("True Arial 120 Ctrl+F9 changes Hotkey", Shown(s), "its font appears, and the edited hotkey stays");
        object request = Call(s, "CreateRequest"), plan = CallStatic("InstallPlan", "ForInstall", request);
        string review = string.Join("\n", ((IEnumerable)Get(CallStatic("ReviewContent", "ForInstall", request, plan), "Sections")).Cast<object>().Select(x => (string)Get(x, "Text")));
        Check(review.Contains("只改變：選單快捷鍵。其他設定維持遊戲目前的內容") && review.Contains("Arial") && Items(plan).Contains("只改變：選單快捷鍵"), "the review names the hotkey and says that the rest stays");
        // Once more, after the review was made.
        menu = menu.Replace("1200", "1300");
        Write(ini, menu);
        Call(request, "Execute", (Action<string>)delegate { });
        menu = menu.Replace("PickerHotkeyVK=121", "PickerHotkeyVK=120").Replace("PickerHotkeyModifiers=3", "PickerHotkeyModifiers=2");
        Same(menu, File.ReadAllText(ini), "the update writes only the hotkey, into the file as it is by then");
        s = Opened(game, null);
        Edit(s, "Height", 150);
        Edit(s, "Height", 130);
        Same("True Arial 130 Ctrl+F9 changes None", Shown(s), "a setting that was changed back does not count");
        Same("Game", Get(s, "PresetOrigin").ToString(), "nor does it look edited");

        Title("Font edits: made for another game");
        string own = "[FontHook]\r\nEnableFontHook=1\r\nEnableFaceNameReplace=1\r\nFontNameW=Tahoma\r\nPickerHotkeyVK=119\r\nPickerHotkeyModifiers=0\r\nPickerShowOnStartup=0\r\nPickerRequireGameWindow=1\r\n";
        string ownGame = Game("Own Font", "x86"), ownIni = Write(Path.Combine(Path.GetDirectoryName(ownGame), "FontHook.ini"), own);
        Patch(Path.Combine(Path.GetDirectoryName(ownGame), "dll", "winmm.dll"), "x86", "own");
        Edit(s, "Vk", 122);
        Call(s, "SelectGame", ownGame);
        Analyze(s, ownGame);
        CheckPatch(s);
        Same("True Tahoma 100 F8 changes None", Shown(s), "a game with a file of its own shows that, although it is not installed");
        Same("ExistingIni True", Get(s, "PresetOrigin") + " " + Get(s, "HasOtherDraft"), "the edit is only offered");
        Call(s, "UseDraft");
        Same("True Tahoma 100 Ctrl+F11 changes Hotkey", Shown(s), "taking the offer changes only the hotkey");
        Edit(s, "Vk", 119, "Modifiers", 0);
        InstallTruth("own font, install", s);
        Same(own, File.ReadAllText(ownIni), "installing without edits leaves the file as it was");

        Title("Font edits: while the file could not be read");
        using (File.Open(ownIni, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
            s = Opened(ownGame, null);
            Edit(s, "Height", 130);
        }
        Check(Get(s, "PresetProblem") != null, "nothing can be written before it was read");
        ReadSettings(s, ownGame, true);
        Same("True Tahoma 130 F8 changes Height", Shown(s), "then its settings appear below the edit");
        InstallTruth("edited while locked, update", s);
        Same(own + "EnableFontHeightScale=1\r\nFontHeightScale1000=1300\r\n", File.ReadAllText(ownIni), "and stay in the file");

        Title("Font edits: none, over a file that names no hotkey");
        // For some engines this is enough to replace the font.
        const string hook = "[FontHook]\r\nEnableFontHook=1\r\nFontNameW=Tahoma\r\n";
        string hookGame = Game("Hook Only", "x86"), hookIni = Write(Path.Combine(Path.GetDirectoryName(hookGame), "FontHook.ini"), hook);
        Patch(Path.Combine(Path.GetDirectoryName(hookGame), "dll", "winmm.dll"), "x86", "hook");
        InstallTruth("hook only, install", Opened(hookGame, null));
        Same(hook + "PickerShowOnStartup=0\r\nPickerRequireGameWindow=1\r\nPickerHotkeyVK=121\r\nPickerHotkeyModifiers=3\r\n", File.ReadAllText(hookIni), "only the menu settings are added");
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
        if (state == "Waiting" || state == "Loaded" || state == "LoadFailed" || state == "Modified" || state == "HostOutdated" || state == "LegacyInstall" || state == "Interrupted" || state == "FilesMissing" || state == "PatchGone") {
            object install = state == "Loaded" ? InstallState(true, English ? "Loaded" : "漢化與 SimpleFontHook 已成功載入", false)
                : state == "LoadFailed" ? InstallState(false, English ? "The patch failed to load: a DLL it depends on is missing (error 126)" : "漢化補丁載入失敗：找不到它需要的其他 DLL（錯誤 126）", false)
                : state == "Modified" ? InstallState(false, "", false, Path.Combine(root, "version.dll"), Path.Combine(root, "winmm.dll"))
                : InstallState(false, "", state == "HostOutdated");
            Set(install, "SourcePatch", patchA);
            object record = Record(game, patchA, state == "Loaded" || state == "LoadFailed");
            Set(record, "Legacy", state == "LegacyInstall");
            Set(record, "Pending", state == "Interrupted");
            if (state == "FilesMissing") foreach (string file in new[] { "version.dll", "translation_patch_8c1f03ab.dll" }) ((IList)Get(record, "Missing")).Add(file);
            if (state == "PatchGone") {
                ((IList)Get(record, "Missing")).Add("version.dll");
                Set(record, "SourceGone", true);
                foreach (string file in new[] { "translation_patch_8c1f03ab.dll", "story.ttf" }) ((IList)Get(record, "Copies")).Add(file);
            }
            Set(scan, "Install", install); Set(scan, "Record", record);
        }
        if (state == "RecordUnreadable") Set(scan, "Install", InstallState(false, English ? "Cannot check the installation: the file install.xml is in use by another program." : "無法確認安裝狀態：install.xml 正由另一個程式使用。", false));
        if (state == "NeedsHost") foreach (object host in (IList)Get(scan, "Analysis.Candidates")) Set(host, "Foreign", true);
        int ticket = (int)Call(s, "BeginScan", false);
        if (state == "Analyzing") { Call(form, "RenderPages"); return; }
        Call(s, "Accept", ticket, scan);
        if (state == "PatchRejected") { Call(s, "ChoosePatch", patchOther32); Call(s, "AcceptPatchCheck", Get(s, "PatchTicket"), CallStatic("GameScan", "PatchProblem", patchOther32, Get(s, "Analysis"), null)); }
        if (state == "Busy") Set(form, "BusyText", English ? "Installing…" : "正在安裝…");
        Call(form, "RenderPages");
        if (state == "Error") Call(form, "Tell", Value("Tone", "Error"), English ? "The operation did not finish" : "操作沒有完成", English ? "A file is in use. Close the game and its launcher, then try again." : "有檔案正在使用中。請關閉遊戲和啟動器後再試一次。");
    }

    static readonly string[] AllStates = { "Empty", "NotFound", "Analyzing", "AnalysisFailed", "NoHost", "NeedsPatch", "PatchRejected", "NeedsHost", "Ready", "Waiting", "Loaded", "LoadFailed", "Modified", "FilesMissing", "HostOutdated", "LegacyInstall", "Interrupted", "RecordUnreadable" };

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

        Title("Entry DLLs of another mod");
        Show(form, "NeedsHost");
        Check(!((IEnumerable)Get(Find(form, "host"), "Items")).Cast<object>().Any(i => i.ToString().Contains("建議")), "none is recommended");
        Set(form, "AdvancedOpen", false);
        ((Button)Find(form, "primary")).PerformClick();
        Pump(200);
        Check(Find(form, "host").Visible && ((ComboBox)Find(form, "host")).SelectedIndex < 0, "the main button opens the choice, which is empty");
        ((ComboBox)Find(form, "host")).SelectedIndex = 0;
        Same("Ready", Phase(form), "a chosen one can be installed: " + BannerTitle(form));
        Check(BannerTitle(form).Contains("取代其他 mod"), "with a warning");

        Title("Font settings while Windows has a newer DLL");
        Show(form, "HostOutdated");
        SelectPage(form, 1);
        Same(false, Find(form, "apply").Enabled, "not confirmed: settings cannot be applied");
        Set(Get(form, "session.Install"), "Loaded", true);
        Call(form, "RenderPages");
        Same(true, Find(form, "apply").Enabled, "confirmed: they can");
        Check(!AllText((Control)((IList)Get(form, "viewPanels"))[1]).Contains("才能套用"), "and nothing says that it still has to load");
        SelectPage(form, 0);
        Close(form);

        Title("An installation that lost files");
        string lostGame = Game("Lost", "x86"), lostRoot = Path.GetDirectoryName(lostGame), lostMarker = Path.Combine(lostRoot, ".WinmmProxyMaker", "install.xml");
        Patch(Path.Combine(lostRoot, "dll", "winmm.dll"), "x86", "lost");
        Call(Call(Opened(lostGame, null), "CreateRequest"), "Execute", (Action<string>)delegate { });
        form = NewForm();
        Choose(form, lostGame);
        Same("Waiting", Phase(form), "installed, not started yet");
        string gone = Directory.GetFiles(lostRoot, "translation_patch_*.dll", SearchOption.AllDirectories).Single();
        File.Delete(gone);
        Check(Until(() => Phase(form) == "FilesMissing", 60), "a DLL removed by antivirus software is noticed: " + BannerTitle(form));
        Check(AllText((Control)((IList)Get(form, "viewPanels"))[0]).Contains(gone.Substring(lostRoot.Length + 1)), "and named");
        AnswerReview(d => { }, "confirm");
        ((Button)Find(form, "primary")).PerformClick();
        Pump(200);
        Check(Until(() => Settled(form) && Phase(form) == "Waiting", 120), "an update puts it back: " + Phase(form));
        Check(File.Exists(gone), "the file is there again");
        byte[] good = File.ReadAllBytes(lostMarker);
        Write(lostMarker, "<Installation");
        Check(Until(() => Phase(form) == "RecordUnreadable", 60), "a damaged record is noticed: " + BannerTitle(form));
        Check(AllText((Control)((IList)Get(form, "viewPanels"))[0]).Contains((string)Get(form, "session.Install.Reason")), "with the reason: " + Get(form, "session.Install.Reason"));
        Check(!Find(form, "update").Visible && !Find(form, "restore").Visible && !(bool)Get(form, "session.CanInstall"), "neither updating nor restoring is offered");
        File.WriteAllBytes(lostMarker, good);
        ((Button)Find(form, "primary")).PerformClick();
        Check(Until(() => Settled(form) && Phase(form) == "Waiting", 60), "checking again finds the repaired record");
        Close(form);

        Title("An installation whose patch is gone as well");
        string farGame = Game("Far", "x86"), farRoot = Path.GetDirectoryName(farGame), downloads = Path.Combine(games, "Far Patch"), farPatch = Patch(Path.Combine(downloads, "far.dll"), "x86", "\0story.ttf\0");
        Write(Path.Combine(downloads, "story.ttf"), "the patch's font");
        Call(Call(Opened(farGame, farPatch), "CreateRequest"), "Execute", (Action<string>)delegate { });
        Directory.Delete(downloads, true);
        File.Delete(Path.Combine(farRoot, "version.dll"));
        string payload = Directory.GetFiles(farRoot, "translation_patch_*.dll", SearchOption.AllDirectories).Single(), copied = Path.Combine(downloads, Path.GetFileName(payload));
        form = NewForm();
        Choose(form, farGame);
        Same("FilesMissing", Phase(form), "the proxy is missing");
        string advice = AllText((Control)((IList)Get(form, "viewPanels"))[0]);
        Check(advice.Contains("複製到遊戲資料夾以外") && advice.Contains(Path.GetFileName(payload)) && advice.Contains("story.ttf"), "the banner says which files to copy");
        ((Button)Find(form, "primary")).PerformClick();
        Check(Until(() => Get(form, "Notice") != null, 60) && ((string)Get(form, "Notice.Detail")).Contains("複製到遊戲資料夾以外"), "so does the update that cannot start");
        Find(form, "patch").Text = payload;
        Check(Until(() => Get(form, "session.PatchProblem") != null, 60) && ((string)Get(form, "session.PatchProblem")).Contains("複製到遊戲資料夾以外"), "and the refusal of the installed copy itself");
        Copy(payload, copied);
        Copy(Path.Combine(Path.GetDirectoryName(payload), "story.ttf"), Path.Combine(downloads, "story.ttf"));
        Find(form, "patch").Text = copied;
        Check(Until(() => (bool)Get(form, "session.CanInstall"), 60), "the copy outside is accepted");
        AnswerReview(d => { }, "confirm");
        ((Button)Find(form, "primary")).PerformClick();
        Pump(200);
        Check(Until(() => Settled(form) && Phase(form) == "Waiting", 120), "and the update succeeds: " + Phase(form) + " " + Describe(form));
        Close(form);
        string farHash = Hash(copied);
        Directory.Delete(downloads, true);
        Check(RestoreTruth("patch gone, restore", farGame).Contains("會先另存一份"), "the restore review says that a copy of the patch is kept");
        // The update restored as well, while the patch was gone.
        Same(2, Directory.GetFiles(Path.Combine(farRoot, ".WinmmProxyMaker", "backups"), "patch-*.dll", SearchOption.AllDirectories).Count(p => Hash(p) == farHash), "and there it is, like the one from the update");
        form = NewForm();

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
        Same("有檔案被改過", Get(content, "WarningTitle"), "its title says that files changed");
        Same(true, Get(content, "Danger"), "Enter does not confirm it");

        Title("Restore with a lost backup");
        install = InstallState(false, "", false);
        ((IList)Get(install, "Lost")).Add(Path.Combine(Path.GetDirectoryName(gameA), "winmm.dll"));
        content = CallStatic("ReviewContent", "ForRestore", gameA, Record(gameA, patchA, false), install);
        Check(((string)Get(content, "Warning")).Contains("1 個原檔的備份"), "the warning says that a backup is gone");
        Same("有原檔的備份不見了", Get(content, "WarningTitle"), "so does its title");
        object plan = CallStatic("InstallPlan", "ForRestore", Record(gameA, patchA, false), install);
        Check(((IList)Get(plan, "Items")).Cast<object>().Any(i => Get(i, "Action").ToString() == "Keep" && (string)Get(i, "Path") == "winmm.dll"), "the list says that the file stays");
        ((IList)Get(install, "Modified")).Add(Path.Combine(Path.GetDirectoryName(gameA), "version.dll"));
        content = CallStatic("ReviewContent", "ForRestore", gameA, Record(gameA, patchA, false), install);
        Same("有檔案被改過，也有備份不見了", Get(content, "WarningTitle"), "both problems at once have a title of their own");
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
                    foreach (string state in dark ? AllStates.Concat(new[] { "PatchGone", "Busy", "Error" }) : new[] { "Empty", "Ready" }) {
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
                    Call(Session(form), "SettingsRead", Call(New("FontPreset"), "With", Value("FontFields", "None")));
                    Edit(Session(form), "OverrideFont", true, "Face", "Arial", "Height", 120, "Spacing", 5, "Bold", true, "Vk", 120);
                    Call(form, "RenderPages");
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

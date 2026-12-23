using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Xml.Linq;

namespace WinmmProxyMaker {
static class Program {
    [STAThread]
    static int Main(string[] args) {
        string language = Preferences.Load().Language;
        if (language.Length > 0 && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PFB_LANG"))) L.English = language == "en";
        return args.Length > 0 || IsConsoleProgram() ? Cli.Run(args) : RunWindow();
    }

    /// <summary>Separate, so that commands do not load Windows Forms.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int RunWindow() {
        GuiBootstrap.EnableDpi();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
        return 0;
    }

    /// <summary>Both programs are the same sources; the subsystem in the PE header tells them apart even when renamed.</summary>
    static bool IsConsoleProgram() {
        IntPtr image = Marshal.GetHINSTANCE(typeof(Program).Module);
        return Marshal.ReadInt16(image, Marshal.ReadInt32(image, 0x3c) + 24 + 68) == 3;
    }
}

static class Cli {
    const int Ok = 0, Failed = 1, BadUsage = 2;

    sealed class UsageException : Exception { public UsageException(string message) : base(message) { } }

    /// <summary>Positional arguments and options of one command.</summary>
    sealed class Arguments {
        /// <summary>Options with a value and the values they accept; none listed means any.</summary>
        static readonly Dictionary<string, string[]> withValue = new Dictionary<string, string[]> {
            { "--host", new string[0] }, { "--preset", new string[0] }, { "--lang", new[] { "zh", "en" } },
            { "--placement", new[] { "root", "dll", "patch", "translation" } }, { "--original", new[] { "bak", "delete" } },
            { "--startup", new[] { "entry", "deferred", "early" } }
        };
        static readonly string[] flags = { "--dry-run", "--force", "--json", "--early", "--help" };
        public readonly List<string> Items = new List<string>();
        readonly Dictionary<string, string> options = new Dictionary<string, string>();

        public Arguments(string[] args) {
            for (int i = 0; i < args.Length; i++) {
                string name = args[i];
                if (name == "-h" || name == "/?") name = "--help";
                if (flags.Contains(name)) options[name] = "";
                else if (withValue.ContainsKey(name)) {
                    if (++i == args.Length) throw new UsageException(L.T("選項缺少值：", "This option needs a value: ") + name);
                    if (withValue[name].Length > 0 && !withValue[name].Contains(args[i]))
                        throw new UsageException(name + L.T(" 必須是：", " must be one of: ") + string.Join(", ", withValue[name]));
                    options[name] = args[i];
                } else if (name.StartsWith("--", StringComparison.Ordinal)) throw new UsageException(L.T("未知選項：", "Unknown option: ") + name);
                else Items.Add(name);
            }
        }

        public bool Has(string name) { return options.ContainsKey(name); }

        public string Get(string name, string fallback) {
            string value;
            return options.TryGetValue(name, out value) ? value : fallback;
        }

        /// <summary>Checks the number of positional arguments after the command and rejects options it does not have.</summary>
        public void Expect(int least, int most, params string[] allowed) {
            if (Items.Count - 1 < least || Items.Count - 1 > most) throw new UsageException(L.T("參數數量不正確：", "Wrong number of arguments: ") + Items[0]);
            string extra = options.Keys.FirstOrDefault(o => o != "--lang" && !allowed.Contains(o));
            if (extra != null) throw new UsageException(Items[0] + L.T(" 不支援選項 ", " does not support ") + extra);
        }
    }

    public static int Run(string[] args) {
        UnicodeConsole.Attach();
        try {
            var a = new Arguments(args);
            string language = a.Get("--lang", null);
            if (language != null) L.English = language == "en";
            if (a.Items.Count == 0 || a.Has("--help") || a.Items[0] == "help") { Console.WriteLine(Help()); return Ok; }
            switch (a.Items[0]) {
                case "analyze": return Analyze(a);
                case "install": return Install(a);
                case "status": return Status(a);
                case "restore": return Restore(a);
                case "apply":
                    a.Expect(2, 2);
                    Integration.ApplyPreset(GamePath(a), ReadPreset(a.Items[2]), Console.WriteLine);
                    return Ok;
                case "list": return List(a);
                case "build": return Build(a);
                case "version": a.Expect(0, 0); Console.WriteLine(AppInfo.Name + " " + AppInfo.Version); return Ok;
                default: throw new UsageException(L.T("未知命令：", "Unknown command: ") + a.Items[0]);
            }
        } catch (UsageException e) {
            Console.Error.WriteLine(e.Message + "\n" + L.T("執行 help 查看用法。", "Run help for the syntax."));
            return BadUsage;
        } catch (Exception e) {
            Console.Error.WriteLine(e.Message);
            return Failed;
        }
    }

    static string Help() {
        return AppInfo.Name + " " + AppInfo.Version + "\n\n" + L.T(
@"analyze <遊戲.exe> [補丁.dll] [--json]        列出可用入口、無法使用的入口與漢化補丁候選
install <遊戲.exe> [補丁.dll] [選項]          分析、建立並安裝；已安裝時會更新
    --host <入口.dll>                         指定入口，預設用分析結果的第一個
    --placement root|dll|patch|translation    漢化補丁副本的位置
    --original bak|delete                     原 DLL 另存 .bak 或移除（都有還原備份）
    --startup entry|deferred|early            漢化補丁的載入時機
    --preset <設定.xml>                       套用字型與快捷鍵設定
    --dry-run                                 只顯示會做什麼，不變更遊戲
status <遊戲.exe> [--json]                    顯示安裝與載入狀態；已確認載入時結束碼為 0
restore <遊戲.exe|install.xml> [--force]      還原；--force 會先備份被改過的檔案再還原
apply <遊戲.exe> <設定.xml>                   對已確認載入的遊戲套用字型設定
list [--json]                                 列出用過的遊戲與狀態
build <遊戲.exe> <補丁.dll> <入口.dll> <輸出資料夾> [選項]   只建立套件（另有 --early）
install <套件資料夾>                          安裝 build 建立的套件
version、help

所有命令都可加 --lang zh|en。重新導向時輸出 UTF-8。
結束碼：0 成功，1 失敗，2 用法錯誤。",
@"analyze <game.exe> [patch.dll] [--json]       List usable hosts, unusable hosts and likely patches
install <game.exe> [patch.dll] [options]      Analyze, build and install; updates an existing installation
    --host <host.dll>                         Host DLL; the first one from the analysis by default
    --placement root|dll|patch|translation    Where the copy of the patch goes
    --original bak|delete                     Keep the original DLL as .bak or remove it (both can be restored)
    --startup entry|deferred|early            When the patch is loaded
    --preset <preset.xml>                     Font and hotkey settings
    --dry-run                                 Show what would happen without changing the game
status <game.exe> [--json]                    Show the installation; exit code 0 once it is known to load
restore <game.exe|install.xml> [--force]      Restore; --force backs up changed files first
apply <game.exe> <preset.xml>                 Apply font settings to a game that is known to load
list [--json]                                 List the games used before and their state
build <game.exe> <patch.dll> <host.dll> <output-folder> [options]   Only build a package (also --early)
install <package-folder>                      Install a package made by build
version, help

Every command accepts --lang zh|en. Redirected output is UTF-8.
Exit codes: 0 success, 1 failure, 2 wrong usage.").Replace("\r\n", "\n");
    }

    static FontPreset ReadPreset(string file) { return FontPreset.Read(XDocument.Load(new MemoryStream(FileOps.Read(file))).Root); }

    static string GamePath(Arguments a) {
        string game = Path.GetFullPath(a.Items[1]);
        if (!File.Exists(game)) throw new FileNotFoundException(L.T("找不到遊戲 EXE：", "The game EXE was not found: ") + game);
        return game;
    }

    static int Analyze(Arguments a) {
        a.Expect(1, 2, "--json");
        var analysis = Core.AnalyzeGame(GamePath(a));
        if (a.Items.Count == 3) Core.BindPatch(analysis, a.Items[2]);
        var patches = Core.FindPatches(analysis);
        if (a.Has("--json")) {
            Console.WriteLine(Json(new Dictionary<string, object> {
                { "game", analysis.Game.PathName }, { "architecture", Core.Arch(analysis.Game) }, { "sha256", analysis.GameHash },
                { "patch", analysis.Patch == null ? null : analysis.Patch.PathName },
                { "candidates", analysis.Candidates.Select(c => new Dictionary<string, object> {
                    { "name", c.Name }, { "systemPath", c.SystemPath }, { "evidence", c.Evidence }, { "delayed", c.Delayed }, { "foreign", c.Foreign } }) },
                { "skipped", analysis.Skipped.Select(s => new Dictionary<string, object> { { "name", s.Name }, { "reason", s.Reason } }) },
                { "patches", patches.Select(p => new Dictionary<string, object> { { "path", p.Path }, { "evidence", p.Evidence } }) }
            }));
            return Ok;
        }
        Console.WriteLine(Core.Arch(analysis.Game));
        foreach (var c in analysis.Candidates) Console.WriteLine(c);
        if (analysis.Candidates.Count == 0) Console.WriteLine(L.T("沒有可用的入口。", "There is no usable host."));
        if (analysis.Skipped.Count > 0) Console.WriteLine("\n" + L.T("無法使用：", "Not usable:") + "\n" + string.Join("\n", analysis.Skipped));
        if (patches.Count > 0) Console.WriteLine("\n" + L.T("可能的漢化補丁：", "Likely patches:") + "\n" + string.Join("\n", patches));
        return Ok;
    }

    static int Build(Arguments a) {
        a.Expect(4, 4, "--early", "--startup", "--placement", "--original", "--preset");
        var analysis = Core.Analyze(GamePath(a), a.Items[2]);
        Console.WriteLine(Core.Build(analysis, Host(analysis, a.Items[3]), a.Items[4], Startup(a, "entry"), Console.WriteLine,
            a.Get("--placement", "root"), a.Get("--original", "bak"), a.Has("--preset") ? ReadPreset(a.Get("--preset", null)) : null));
        return Ok;
    }

    static StartupMode Startup(Arguments a, string fallback) {
        if (a.Has("--early")) return StartupMode.Early;
        return (StartupMode)Enum.Parse(typeof(StartupMode), a.Get("--startup", fallback), true);
    }

    static Candidate Host(Analysis analysis, string name) {
        var host = analysis.Candidates.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (host != null) return host;
        var skipped = analysis.Skipped.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        throw new Exception(skipped != null ? skipped.ToString() : L.T("遊戲沒有匯入這個入口，或本工具不支援：", "The game does not import this host, or it is not supported: ") + name);
    }

    static int Install(Arguments a) {
        if (a.Items.Count == 2 && File.Exists(Path.Combine(a.Items[1], "package.xml"))) {
            a.Expect(1, 1);
            Integration.Install(a.Items[1], Console.WriteLine);
            return Ok;
        }
        a.Expect(1, 2, "--host", "--placement", "--original", "--startup", "--preset", "--dry-run");
        string game = GamePath(a);
        var analysis = Core.AnalyzeGame(game);
        // An update keeps the choices of the present installation unless told otherwise.
        var state = Integration.Inspect(game);
        string placement = a.Get("--placement", state.Placement.Length > 0 ? state.Placement : "root");
        string original = a.Get("--original", state.Original.Length > 0 ? state.Original : "bak");
        var startup = Startup(a, state.Startup.Length > 0 ? state.Startup : "entry");
        var preset = a.Has("--preset") ? ReadPreset(a.Get("--preset", null)) : null;
        string patch = a.Items.Count == 3 ? Path.GetFullPath(a.Items[2]) : state.SourcePatch.Length > 0 ? state.SourcePatch : FindPatch(analysis);
        if (patch == null) return Failed;

        Candidate host;
        if (a.Has("--host")) host = Host(analysis, a.Get("--host", null));
        else {
            host = analysis.Candidates.FirstOrDefault(c => c.Name.Equals(state.Host, StringComparison.OrdinalIgnoreCase) && !c.Foreign) ?? analysis.Candidates.FirstOrDefault();
            if (host == null) throw new Exception(L.T("沒有可用的入口。", "There is no usable host.") + "\n" + string.Join("\n", analysis.Skipped));
            if (host.Foreign) throw new Exception(L.T("唯一可用的入口已被其他 mod 使用；若要取代它，請加上 --host ", "The only usable host belongs to another mod; to replace it, add --host ") + host.Name + "\n" + host);
        }

        if (a.Has("--dry-run")) { DryRun(analysis, host, patch, startup, placement, original, preset, state); return Ok; }
        Integration.Upgrade(game, settings => {
            Core.BindPatch(analysis, patch);
            string staging = Path.Combine(Path.GetDirectoryName(game), Installation.Folder, "builds");
            Integration.Install(Core.Build(analysis, host, staging, startup, Console.WriteLine, placement, original, preset), Console.WriteLine, settings);
        }, Console.WriteLine);
        var preferences = Preferences.Load();
        preferences.Remember(game);
        preferences.Save();
        return Ok;
    }

    static string FindPatch(Analysis analysis) {
        var patches = Core.FindPatches(analysis);
        if (patches.Count == 1) return patches[0].Path;
        Console.Error.WriteLine(patches.Count == 0
            ? L.T("找不到漢化補丁，請指定補丁 DLL 的路徑。", "No patch was found; give the path of the patch DLL.")
            : L.T("找到多個可能的漢化補丁，請指定其中一個：", "There are several likely patches; name one of them:") + "\n" + string.Join("\n", patches));
        return null;
    }

    static void DryRun(Analysis analysis, Candidate host, string patch, StartupMode startup, string placement, string original, FontPreset preset, InstallState state) {
        Console.WriteLine(L.T("僅預覽，不會變更遊戲。", "Preview only; the game is not changed."));
        Console.WriteLine(L.T("入口：", "Host: ") + host);
        Console.WriteLine(L.T("載入時機：", "Startup: ") + startup.ToString().ToLowerInvariant() + L.T("；位置：", "; placement: ") + placement);
        if (state.Installed) Console.WriteLine(L.T("會先還原目前的安裝，再重新安裝。", "The present installation is restored first, then installed again."));
        if (state.Modified.Count > 0) Console.WriteLine(L.T("更新會停止，因為這些檔案被改過：", "The update would stop because these files were changed:") + "\n- " + string.Join("\n- ", state.Modified));
        if (state.Installed && !File.Exists(patch)) {
            Console.WriteLine(L.T("原漢化 DLL：", "Original patch: ") + patch);
            return; // it only returns to its place during the update
        }
        string temp = Path.Combine(Path.GetTempPath(), "pfb-preview-" + Guid.NewGuid().ToString("N"));
        try {
            Core.BindPatch(analysis, patch);
            Console.WriteLine(Integration.Preview(Core.Build(analysis, host, temp, startup, _ => { }, placement, original, preset)));
        } finally { if (Directory.Exists(temp)) FileOps.TryDeleteDirectory(temp); }
    }

    static Dictionary<string, object> Describe(string game, InstallState s) {
        return new Dictionary<string, object> {
            { "game", game }, { "installed", s.Installed }, { "loaded", s.Loaded }, { "pending", s.Pending }, { "reason", s.Reason },
            { "version", s.Version }, { "host", s.Host }, { "placement", s.Placement }, { "startup", s.Startup }, { "sourcePatch", s.SourcePatch },
            { "marker", s.Installed ? s.Marker : "" }, { "modified", s.Modified }, { "lost", s.Lost }, { "hostOutdated", s.HostOutdated }
        };
    }

    static int Status(Arguments a) {
        a.Expect(1, 1, "--json");
        string game = GamePath(a);
        var s = Integration.Inspect(game);
        if (a.Has("--json")) Console.WriteLine(Json(Describe(game, s)));
        else {
            Console.WriteLine(s.Reason);
            if (s.Installed) Console.WriteLine(L.T("版本：", "Version: ") + s.Version + L.T("；入口：", "; host: ") + s.Host);
            if (s.Modified.Count > 0) Console.WriteLine(L.T("安裝後被改過的檔案：", "Files changed after the installation:") + "\n- " + string.Join("\n- ", s.Modified));
            if (s.Lost.Count > 0) Console.WriteLine(L.T("備份遺失、無法還原的檔案：", "Files that cannot be restored because their backup is gone:") + "\n- " + string.Join("\n- ", s.Lost));
            if (s.HostOutdated) Console.WriteLine(L.T("Windows 已更新 " + s.Host + "，建議重新執行 install 更新代理。", "Windows updated " + s.Host + "; run install again to refresh the proxy."));
        }
        return s.Loaded ? Ok : Failed;
    }

    static int Restore(Arguments a) {
        a.Expect(1, 1, "--force");
        string target = Path.GetFullPath(a.Items[1]);
        Integration.Restore(target.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? target : Integration.Marker(target), Console.WriteLine, a.Has("--force"));
        return Ok;
    }

    static int List(Arguments a) {
        a.Expect(0, 0, "--json");
        var games = Preferences.Load().Games.Select(g => new KeyValuePair<string, InstallState>(g, File.Exists(g) ? Integration.Inspect(g) : new InstallState { Reason = L.T("找不到遊戲", "Game not found") })).ToList();
        if (a.Has("--json")) Console.WriteLine(Json(games.Select(g => Describe(g.Key, g.Value))));
        else if (games.Count == 0) Console.WriteLine(L.T("還沒有用過的遊戲。", "No games yet."));
        else foreach (var g in games) Console.WriteLine(g.Key + "\n    " + g.Value.Reason.Replace("\n", "\n    "));
        return Ok;
    }

    /// <summary>Non-ASCII characters are escaped, so the output is valid UTF-8 and survives any console code page.</summary>
    static string Json(object value) {
        if (value == null) return "null";
        if (value is bool) return (bool)value ? "true" : "false";
        var text = value as string;
        if (text != null) {
            var s = new StringBuilder("\"");
            foreach (char c in text) {
                if (c == '"' || c == '\\') s.Append('\\').Append(c);
                else if (c < 32 || c > 126) s.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else s.Append(c);
            }
            return s.Append('"').ToString();
        }
        var map = value as IDictionary<string, object>;
        if (map != null) return "{" + string.Join(",", map.Select(p => Json(p.Key) + ":" + Json(p.Value))) + "}";
        return "[" + string.Join(",", ((IEnumerable)value).Cast<object>().Select(Json)) + "]";
    }
}

/// <summary>Writes UTF-16 to a console, so its code page cannot drop characters, and UTF-8 to files and pipes.</summary>
sealed class UnicodeConsole : TextWriter {
    [DllImport("kernel32.dll")]
    static extern IntPtr GetStdHandle(int id);
    [DllImport("kernel32.dll")]
    static extern bool GetConsoleMode(IntPtr handle, out uint mode);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool WriteConsoleW(IntPtr handle, string text, int length, out int written, IntPtr reserved);

    readonly IntPtr handle;
    UnicodeConsole(IntPtr handle) { this.handle = handle; }

    public static void Attach() {
        Console.SetOut(Open(-11, Console.OpenStandardOutput()));
        Console.SetError(Open(-12, Console.OpenStandardError()));
    }

    static TextWriter Open(int id, Stream stream) {
        IntPtr handle = GetStdHandle(id);
        uint mode;
        if (GetConsoleMode(handle, out mode)) return new UnicodeConsole(handle);
        return new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
    }

    public override Encoding Encoding { get { return Encoding.Unicode; } }
    public override void Write(char value) { Write(value.ToString()); }
    public override void Write(char[] buffer, int index, int count) { Write(new string(buffer, index, count)); }

    public override void Write(string value) {
        // Older consoles reject writes above 64 KB.
        for (int start = 0; value != null && start < value.Length; start += 8000) {
            string part = value.Substring(start, Math.Min(8000, value.Length - start));
            int written;
            WriteConsoleW(handle, part, part.Length, out written, IntPtr.Zero);
        }
    }
}
}

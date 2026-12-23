using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace WinmmProxyMaker {
/// <summary>A system DLL the game loads by itself and that a proxy can stand in for.</summary>
sealed class Candidate {
    public string Name, SystemPath, Evidence;
    /// <summary>Only imported on demand, so the patch may load late or not at all.</summary>
    public bool Delayed;
    /// <summary>The game folder already has a DLL of this name from another mod; installing replaces it.</summary>
    public bool Foreign;
    public override string ToString() { return Name + " — " + Evidence; }
}

sealed class Analysis {
    public Pe Game, Patch;
    public string GameHash, PatchHash;
    /// <summary>Usable hosts, best first.</summary>
    public List<Candidate> Candidates = new List<Candidate>();
    public List<SkippedHost> Skipped = new List<SkippedHost>();
}

static partial class Core {
    static readonly string[] supported = { "version.dll", "dinput8.dll", "dinput.dll", "dsound.dll", "ddraw.dll", "d3d8.dll", "d3d9.dll", "d3d11.dll", "dxgi.dll", "xinput1_3.dll", "xinput1_4.dll", "wininet.dll", "winhttp.dll" };

    // Merge points for the native work stream; each becomes a single call.
    /// <summary>Becomes SupportedHosts.</summary>
    static string[] Hosts() { return supported; }

    /// <summary>Becomes pe.DelayImports().</summary>
    static Dictionary<string, List<string>> DelayImports(Pe pe) {
        var method = typeof(Pe).GetMethod("DelayImports");
        return method == null ? new Dictionary<string, List<string>>() : (Dictionary<string, List<string>>)method.Invoke(pe, null);
    }

    /// <summary>Becomes ProxyImage.Unsupported(host, systemDll): null when usable, else the reason.</summary>
    static string HostUnsupported(string host, Pe systemDll) {
        int slots;
        var exports = systemDll.Exports(out slots);
        if (Environment.GetEnvironmentVariable("PFB_PREPARE_PROXIES") == "1") return null;
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("proxy." + Arch(systemDll) + "." + host)) {
            if (stream == null) return L.T("這個版本沒有內建它的代理", "this version has no proxy for it");
            using (var memory = new MemoryStream()) {
                stream.CopyTo(memory);
                var provided = new Pe(memory.ToArray(), host).Exports(out slots);
                if (provided.Count != exports.Count || exports.Any(e => !provided.Any(p => p.Name == e.Name && p.Ordinal == e.Ordinal)))
                    return L.T("內建代理與這個 Windows 版本的匯出不符", "the built-in proxy does not match this Windows version");
            }
        }
        return null;
    }

    public static string Hash(string path) { return FileOps.Hash(path); }
    public static string Arch(Pe p) { return p.Machine == 0x14c ? "x86" : "x64"; }

    public static string SystemPath(string name, ushort machine) {
        string dir = "System32";
        if (Environment.Is64BitOperatingSystem) {
            if (machine == 0x14c) dir = "SysWOW64";
            else if (!Environment.Is64BitProcess) dir = "Sysnative";
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), dir, name);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct UnicodeString { public ushort Length, MaximumLength; public IntPtr Buffer; }
    [StructLayout(LayoutKind.Sequential)]
    struct ObjectAttributes { public int Length; public IntPtr Root, Name; public uint Attributes; public IntPtr Security, Quality; }
    [DllImport("ntdll.dll")]
    static extern int NtOpenSection(out IntPtr section, uint access, ref ObjectAttributes attributes);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// Asks for the section the loader itself would use. The registry list is not enough: Windows adds
    /// the dependencies of the listed DLLs, crypt32.dll for example.
    /// </summary>
    static bool Known(string name, ushort machine) {
        string path = (machine == 0x14c && Environment.Is64BitOperatingSystem ? @"\KnownDlls32\" : @"\KnownDlls\") + name;
        IntPtr text = Marshal.StringToHGlobalUni(path), unicode = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(UnicodeString))), section;
        try {
            Marshal.StructureToPtr(new UnicodeString { Length = (ushort)(path.Length * 2), MaximumLength = (ushort)(path.Length * 2 + 2), Buffer = text }, unicode, false);
            var attributes = new ObjectAttributes { Length = Marshal.SizeOf(typeof(ObjectAttributes)), Name = unicode, Attributes = 0x40 };
            int status = NtOpenSection(out section, 1, ref attributes);
            if (status >= 0) CloseHandle(section);
            return status >= 0 || status == unchecked((int)0xC0000022); // access denied: it exists
        } finally { Marshal.FreeHGlobal(unicode); Marshal.FreeHGlobal(text); }
    }

    public static Analysis Analyze(string game, string patch) {
        var a = AnalyzeGame(game);
        BindPatch(a, patch);
        return a;
    }

    public static void BindPatch(Analysis a, string patch) {
        a.Patch = new Pe(FileOps.Read(patch), Path.GetFullPath(patch));
        if (!a.Patch.IsDll) throw new Exception(L.T("請選擇漢化補丁的 DLL。", "Choose the patch DLL."));
        if (a.Game.Machine != a.Patch.Machine)
            throw new Exception(L.T("遊戲是 " + Arch(a.Game) + "，漢化補丁是 " + Arch(a.Patch) + "，位元數不同。", "The game is " + Arch(a.Game) + " but the patch is " + Arch(a.Patch) + "."));
        a.PatchHash = Hash(patch);
    }

    /// <summary>One supported host and how the game reaches it.</summary>
    sealed class HostUse { public string Chain; public bool Delayed; public HashSet<string> Apis = new HashSet<string>(StringComparer.Ordinal); }

    /// <summary>Follows the game's imports through the DLLs next to it.</summary>
    sealed class ImportWalk {
        readonly Analysis analysis;
        readonly string root;
        readonly HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<Action> delayed = new List<Action>();
        public readonly Dictionary<string, HostUse> Uses = new Dictionary<string, HostUse>(StringComparer.OrdinalIgnoreCase);

        public ImportWalk(Analysis a) {
            analysis = a;
            root = Path.GetDirectoryName(a.Game.PathName);
            Visit(a.Game, Path.GetFileName(a.Game.PathName), 0, false);
            // Everything imported statically is known by now, so what is found from here on loads late.
            for (int i = 0; i < delayed.Count; i++) delayed[i]();
        }

        void Visit(Pe pe, string chain, int depth, bool late) {
            if (depth > 8 || !visited.Add(pe.PathName)) return;
            try {
                foreach (var import in pe.Imports()) Follow(import.Key, import.Value, chain, depth, late);
                foreach (var import in DelayImports(pe)) {
                    var item = import;
                    delayed.Add(() => Follow(item.Key, null, chain, depth, true));
                }
            } catch (Exception e) { Skip(Path.GetFileName(pe.PathName), e); }
        }

        void Follow(string name, List<string> apis, string chain, int depth, bool late) {
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;
            if (Hosts().Contains(name, StringComparer.OrdinalIgnoreCase)) {
                HostUse use;
                if (!Uses.TryGetValue(name, out use)) Uses[name] = use = new HostUse { Chain = chain, Delayed = late };
                if (apis != null) use.Apis.UnionWith(apis);
                return;
            }
            string local = Path.Combine(root, name);
            if (name.Equals("winmm.dll", StringComparison.OrdinalIgnoreCase) || visited.Contains(local) || !File.Exists(local)) return;
            Pe pe;
            try { pe = new Pe(FileOps.Read(local), local); }
            catch (Exception e) { visited.Add(local); Skip(name, e); return; }
            if (pe.Machine == analysis.Game.Machine) Visit(pe, chain + " → " + name, depth + 1, late);
        }

        void Skip(string name, Exception e) {
            analysis.Skipped.Add(new SkippedHost { Name = name, Reason = L.T("無法解析，未檢查它匯入的 DLL：", "cannot be read, so its imports were not checked: ") + e.Message });
        }
    }

    public static Analysis AnalyzeGame(string game) {
        var a = new Analysis { Game = new Pe(FileOps.Read(game), Path.GetFullPath(game)) };
        if (a.Game.IsDll) throw new Exception(L.T("請選擇遊戲 EXE。", "Choose the game EXE."));
        a.GameHash = Hash(game);
        string root = Path.GetDirectoryName(a.Game.PathName);
        var own = OwnFiles(game);
        foreach (var pair in new ImportWalk(a).Uses) {
            string name = pair.Key.ToLowerInvariant(), system = SystemPath(name, a.Game.Machine), local = Path.Combine(root, name);
            string reason = WhyNot(name, system, a.Game.Machine, pair.Value.Apis);
            if (reason != null) { a.Skipped.Add(new SkippedHost { Name = name, Reason = reason }); continue; }
            var c = new Candidate { Name = name, SystemPath = system, Evidence = pair.Value.Chain, Delayed = pair.Value.Delayed };
            c.Foreign = File.Exists(local) && !own.Contains(local) && !IsProxy(FileOps.Read(local));
            if (c.Delayed) c.Evidence += L.T("（延遲載入：遊戲用到它時才會載入漢化）", " (delay-loaded: the patch loads only when the game first uses it)");
            if (c.Foreign) c.Evidence += L.T("；遊戲資料夾已有這個 DLL" + Describe(local) + "，安裝後會取代它，原本的 mod 將不會載入",
                                             "; the game folder already has this DLL" + Describe(local) + ". Installing replaces it, and that mod will no longer load");
            a.Candidates.Add(c);
        }
        a.Candidates = a.Candidates.OrderBy(c => c.Foreign ? 2 : c.Delayed ? 1 : 0).ThenBy(c => Array.IndexOf(Hosts(), c.Name)).ToList();
        return a;
    }

    static string WhyNot(string name, string system, ushort machine, IEnumerable<string> apis) {
        if (Known(name, machine)) return L.T("屬於 Windows 的 KnownDLLs，系統一律載入原版", "one of the Windows KnownDLLs, always loaded from the system");
        if (!File.Exists(system)) return L.T("這台電腦沒有對應的系統 DLL", "this computer has no such system DLL");
        try {
            var pe = new Pe(FileOps.Read(system), system);
            if (pe.Machine != machine) return L.T("系統 DLL 的位元數不符", "the system DLL has a different architecture");
            string reason = HostUnsupported(name, pe);
            if (reason != null) return reason;
            int slots;
            var exports = new HashSet<string>(pe.Exports(out slots).SelectMany(e => new[] { "#" + e.Ordinal, e.Name }), StringComparer.Ordinal);
            string missing = string.Join(", ", apis.Where(api => !exports.Contains(api)));
            return missing.Length == 0 ? null : L.T("系統 DLL 缺少遊戲需要的函式：", "the system DLL lacks functions the game needs: ") + missing;
        } catch (Exception e) { return L.T("無法使用這個系統 DLL：", "this system DLL cannot be used: ") + e.Message; }
    }

    static string Describe(string file) {
        try {
            var info = FileVersionInfo.GetVersionInfo(file);
            string text = string.IsNullOrWhiteSpace(info.ProductName) ? info.FileDescription : info.ProductName;
            return string.IsNullOrWhiteSpace(text) ? "" : " (" + text.Trim() + ")";
        } catch (IOException) { return ""; }
    }

    /// <summary>Files of the present installation that are still ours. Empty when there is none or its record is unusable.</summary>
    static HashSet<string> OwnFiles(string game) {
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string marker = Installation.MarkerFor(game);
        if (!File.Exists(marker)) return own;
        try {
            foreach (var f in Installation.Load(marker).Files) {
                if (!f.Retired && File.Exists(f.Target) && Hash(f.Target) == f.InstalledHash) own.Add(f.Target);
                if (f.Visible != null) own.Add(f.Visible);
            }
        } catch (Exception) { } // Inspect reports a damaged record
        return own;
    }

    static bool Contains(byte[] file, string text) {
        string bytes = Encoding.GetEncoding(28591).GetString(file);
        return bytes.IndexOf(text, StringComparison.Ordinal) >= 0
            || bytes.IndexOf(Encoding.GetEncoding(28591).GetString(Encoding.Unicode.GetBytes(text)), StringComparison.Ordinal) >= 0;
    }

    /// <summary>One of our proxies from any version, recognized by the fields it writes to its log.</summary>
    static bool IsProxy(byte[] file) { return Contains(file, " load_error=") && Contains(file, " font_error="); }

    static readonly string[] fontHookHashes = {
        "2007a498181e1c6f7d36600e5dbb5dcedfa01b9583b129b9136e56924d219684", "9e46b7532d8d029755cf702928b562f14d5afa403e1286b8ad49561cee5f8191", // upstream 2.6
        "454cfcb97a6da41a23fd566e0e3453cb90ce5ce01d293c3a316a186223fa17b7",
        "0dcfc690ddfdb97a8a8142411a703229cc3b673a07636edc7fd6bb2d08c24f19", "a60119826862f8e19ce20e97ac02fd4ee2c70e630facc8348f6beb77eb752dad" // bundled with 1.3.1 and 1.4
    };

    /// <summary>True when the file is SimpleFontHook itself rather than a localization patch.</summary>
    public static bool IsFontHook(string file) {
        byte[] bytes = FileOps.Read(file);
        string hash = FileOps.Hash(bytes);
        if (fontHookHashes.Contains(hash) || FileOps.Hash(Integration.FontBinary("x86")) == hash || FileOps.Hash(Integration.FontBinary("x64")) == hash) return true;
        if (Contains(bytes, "FontHook.ini") && (Contains(bytes, "PickerShowOnStartup") || Contains(bytes, "EnableFaceNameReplace"))) return true;
        // UPX hides those strings but keeps the exports and one import per DLL. SimpleFontHook forwards every
        // export to this fixed path and draws its own font picker, which needs all of these DLLs together.
        if (!Contains(bytes, @"C:\Windows\System32\winmm.timeGetTime")) return false;
        try {
            var imports = new Pe(bytes, file).Imports();
            return new[] { "dwmapi.dll", "msimg32.dll", "comctl32.dll", "shlwapi.dll", "gdi32.dll" }.All(imports.ContainsKey);
        } catch (InvalidDataException) { return false; }
    }

    /// <summary>Likely localization patches near the game, best guess first.</summary>
    public static List<PatchCandidate> FindPatches(Analysis a) {
        string root = Path.GetDirectoryName(a.Game.PathName);
        var own = OwnFiles(a.Game.PathName);
        var found = new List<FoundPatch>();
        foreach (string file in PatchFiles(root).Where(f => !own.Contains(f))) {
            try {
                byte[] bytes = FileOps.Read(file);
                var pe = new Pe(bytes, file);
                if (!pe.IsDll || pe.Machine != a.Game.Machine || IsProxy(bytes) || IsFontHook(file)) continue;
                string company = FileVersionInfo.GetVersionInfo(file).CompanyName;
                if (company != null && company.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)) continue;
                var patch = new FoundPatch { Path = file, Relative = file.Substring(root.TrimEnd('\\').Length + 1), Hash = FileOps.Hash(bytes) };
                patch.Evidence = Rank(patch.Relative, out patch.Rank);
                if (ImportsFontHook(pe)) {
                    patch.Rank += 10;
                    patch.Evidence += L.T("；已被其他工具改成同時載入 SimpleFontHook.dll，建議改用未修改的原檔", "; another tool changed it to load SimpleFontHook.dll as well, prefer the unmodified file");
                }
                found.Add(patch);
            } catch (InvalidDataException) { } catch (IOException) { }
        }
        // OrderBy is stable, so within a rank the nearest folder stays first; of identical files the best one is offered.
        return found.OrderBy(p => p.Rank).GroupBy(p => p.Hash).Select(same => new PatchCandidate {
            Path = same.First().Path,
            Evidence = same.First().Evidence + string.Concat(same.Skip(1).Select(p => L.T("；與「" + p.Relative + "」內容相同", "; identical to " + p.Relative)))
        }).ToList();
    }

    sealed class FoundPatch { public string Path, Relative, Hash, Evidence; public int Rank; }

    static string Rank(string relative, out int rank) {
        string folder = Path.GetDirectoryName(relative);
        bool current = Path.GetFileName(relative).Equals("winmm.dll", StringComparison.OrdinalIgnoreCase);
        if (!current) {
            rank = 3;
            return L.T("winmm.dll 的備份或改名檔", "a backup or renamed copy of winmm.dll");
        }
        if (folder.Length == 0) {
            rank = 0;
            return L.T("遊戲資料夾目前使用的 winmm.dll，不是 SimpleFontHook", "the winmm.dll the game uses now; it is not SimpleFontHook");
        }
        bool named = new[] { "漢化", "汉化", "中文", "補丁", "补丁", "patch", "chinese", "translation", "chs", "cht" }.Any(w => folder.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
        rank = named ? 1 : 2;
        return named ? L.T("補丁資料夾「" + folder + "」中的 winmm.dll", "winmm.dll in the patch folder \"" + folder + "\"")
                     : L.T("子資料夾「" + folder + "」中的 winmm.dll", "winmm.dll in the subfolder \"" + folder + "\"");
    }

    static bool ImportsFontHook(Pe pe) {
        try { return pe.Imports().ContainsKey("SimpleFontHook.dll"); }
        catch (InvalidDataException) { return false; } // protected patches hide their imports
    }

    /// <summary>winmm*.dll and its backups, nearest folders first, at most three levels down and in 1000 folders.</summary>
    static IEnumerable<string> PatchFiles(string root) {
        var folders = new Queue<KeyValuePair<string, int>>();
        folders.Enqueue(new KeyValuePair<string, int>(root, 0));
        int files = 0;
        for (int visited = 0; folders.Count > 0 && visited < 1000; visited++) {
            var folder = folders.Dequeue();
            FileInfo[] found;
            DirectoryInfo[] children;
            try {
                var directory = new DirectoryInfo(folder.Key);
                found = directory.GetFiles("winmm*");
                children = folder.Value < 3 ? directory.GetDirectories() : new DirectoryInfo[0];
            } catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
            foreach (var file in found.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)) {
                if (file.Length < 1024 || file.Length > 64 << 20 || file.Name.IndexOf(".wpm-", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (++files > 100) yield break;
                yield return file.FullName;
            }
            foreach (var child in children) {
                bool ours = child.Name.Equals(Installation.Folder, StringComparison.OrdinalIgnoreCase) || child.Name.Equals(Installation.LegacyBackups, StringComparison.OrdinalIgnoreCase);
                if (!ours && (child.Attributes & FileAttributes.ReparsePoint) == 0) folders.Enqueue(new KeyValuePair<string, int>(child.FullName, folder.Value + 1));
            }
        }
    }
}
}

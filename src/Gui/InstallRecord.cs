using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace WinmmProxyMaker {
/// <summary>One file listed in install.xml.</summary>
sealed class RecordedFile {
    /// <summary>VisibleBackup is empty when there is none, or none any more.</summary>
    public string Target = "", Relative = "", Role = "", VisibleBackup = "", OriginalHash = "", InstalledHash = "", BackupFile = "";
    /// <summary>Not on disk when the record was read.</summary>
    public bool Gone;
    /// <summary>There was a file here before the installation.</summary>
    public bool Existed;
    /// <summary>The original patch, taken out of the way by the installation.</summary>
    public bool Retired;
}

/// <summary>The parts of an installation the interface explains to the user. Read-only; Integration owns the file.</summary>
sealed class InstallRecord {
    public const string TranslationFolder = "漢化補丁";
    public string Root = "", Host = "", Folder = "", Payload = "", SourcePatch = "", Proxy = "", ProxyLog = "";
    /// <summary>From a version whose proxy does not report whether loading worked.</summary>
    public bool Legacy;
    /// <summary>The installation was interrupted and has to be restored.</summary>
    public bool Pending;
    public StartupMode? Startup;
    public DateTime InstalledAt;
    /// <summary>When the proxy last wrote its log since the installation, or null.</summary>
    public DateTime? LastRun;
    public readonly List<RecordedFile> Files = new List<RecordedFile>();
    /// <summary>Logs the installation created, relative to the game folder; restoring deletes them.</summary>
    public readonly List<string> Logs = new List<string>();
    /// <summary>Installed files that are gone, relative to the game folder. Antivirus software removes them like that.</summary>
    public readonly List<string> Missing = new List<string>();

    /// <summary>The patch is not where it was installed from, and restoring does not bring it back.</summary>
    public bool SourceGone;
    /// <summary>The installed copy of the patch when it is the last one, relative to the game folder; restoring keeps a copy of it. Otherwise empty.</summary>
    public string LastCopy = "";
    /// <summary>When the patch is gone: its installed copy and the fonts it needs, relative to the game folder. Empty when that copy is missing or changed as well.</summary>
    public readonly List<string> Copies = new List<string>();

    /// <summary>How to go on without the patch file an update needs, or null when it is there.</summary>
    public string SourceAdvice {
        get {
            if (!SourceGone) return null;
            string gone = L.T("安裝時用的漢化補丁已經不在了（" + SourcePatch + "）。", "The patch used for this installation is gone (" + SourcePatch + "). ");
            if (Copies.Count == 0) return gone + L.T("遊戲資料夾裡的副本也不能用。請從防毒軟體的隔離區取回，或重新取得漢化補丁，再選擇它。", "Its copy in the game folder cannot be used either. Get it back from the quarantine of your antivirus software, or get the patch again, and choose it.");
            string files = string.Join(L.T("、", ", "), Copies);
            return gone + L.T("更新前，請先把遊戲資料夾裡的 " + files + " 複製到遊戲資料夾以外，再把漢化補丁 DLL 改選為複製出來的 " + Path.GetFileName(Copies[0]) + "。",
                "Before an update, copy " + files + " from the game folder to a folder outside it. Then choose the copied " + Path.GetFileName(Copies[0]) + " as the patch DLL.");
        }
    }

    /// <summary>The placement option that produces the same folder again.</summary>
    public string Placement {
        get {
            if (Folder.Length == 0) return "root";
            if (Folder == TranslationFolder) return "translation";
            string source = SourcePatch.Length == 0 ? "" : Path.GetDirectoryName(SourcePatch);
            return string.Equals(source, Path.Combine(Root, Folder), StringComparison.OrdinalIgnoreCase) ? "patch" : "dll";
        }
    }

    public bool Owns(string path) {
        return Files.Any(f => !f.Retired && string.Equals(f.Target, path, StringComparison.OrdinalIgnoreCase) || string.Equals(f.VisibleBackup, path, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Null when the game has no installation record or it cannot be read; Integration.Inspect gives the reason.</summary>
    public static InstallRecord Read(string game) {
        string marker = Integration.Marker(game);
        if (!File.Exists(marker)) return null;
        try { return From(Installation.Load(marker)); }
        catch (Exception) { return null; }
    }

    static InstallRecord From(Installation r) {
        string proxy = r.Text("PrimaryProxy");
        var record = new InstallRecord {
            Root = r.Root, Pending = r.Pending, Host = Path.GetFileName(proxy),
            Folder = r.Xml.Attribute("Folder") != null ? r.Text("Folder") : proxy.Length == 0 ? "" : Path.GetDirectoryName(proxy),
            Payload = r.Text("Payload"), SourcePatch = r.SourcePatch, Proxy = proxy, ProxyLog = proxy.Length == 0 ? "" : Path.Combine(r.Root, proxy) + ".proxy.log",
            Legacy = proxy.Length == 0 || r.Text("Payload").Length == 0 || r.InstalledAt == null, InstalledAt = r.InstalledAt ?? DateTime.MinValue
        };
        StartupMode startup;
        if (Enum.TryParse(r.Text("Startup"), true, out startup)) record.Startup = startup;
        foreach (InstalledFile f in r.Files) {
            var file = new RecordedFile {
                Target = f.Target, Relative = Relative(f.Target, r.Root), Existed = f.Existed, Retired = f.Retired, Gone = !File.Exists(f.Target), VisibleBackup = f.Visible != null && File.Exists(f.Visible) ? f.Visible : "",
                OriginalHash = f.OriginalHash ?? "", InstalledHash = f.InstalledHash ?? "", BackupFile = f.BackupFile
            };
            file.Role = RoleOf(file, record);
            record.Files.Add(file);
            // Without FontHook.ini the game still starts, with default settings.
            if (!f.Retired && file.Gone && !file.Relative.Equals("FontHook.ini", StringComparison.OrdinalIgnoreCase)) record.Missing.Add(file.Relative);
        }
        record.Logs.AddRange(r.Logs.Select(log => Relative(log, r.Root)));
        record.LastRun = ReadLastRun(record);
        record.SourceGone = record.SourcePatch.Length > 0 && !File.Exists(record.SourcePatch) && !record.Files.Any(f => f.Existed && Same(f.Target, record.SourcePatch));
        record.LastCopy = Relative(Integration.LastCopyOfPatch(r) ?? "", r.Root);
        RecordedFile copy = record.Files.FirstOrDefault(f => Same(f.Relative, record.LastCopy));
        if (copy != null && Core.Hash(copy.Target) == copy.InstalledHash) {
            record.Copies.Add(copy.Relative);
            record.Copies.AddRange(record.Files.Where(f => !f.Gone && !f.Existed && IsFont(f.Target)).Select(f => f.Relative));
        }
        return record;
    }

    static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

    static bool IsFont(string file) { return Regex.IsMatch(file, @"\.(ttf|otf|ttc)$", RegexOptions.IgnoreCase); }

    public static string Relative(string path, string root) {
        string prefix = root.TrimEnd('\\') + "\\";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path.Substring(prefix.Length) : path;
    }

    static string RoleOf(RecordedFile file, InstallRecord record) {
        string name = Path.GetFileName(file.Target);
        if (file.Retired) return L.T("原漢化 DLL，已移開；還原時會放回", "The original patch DLL, moved away; restoring puts it back");
        if (name.Equals("FontHook.ini", StringComparison.OrdinalIgnoreCase)) return L.T("字型與快捷鍵設定", "Font and hotkey settings");
        if (name.Equals("winmm.dll", StringComparison.OrdinalIgnoreCase) && file.Relative.Equals(name, StringComparison.OrdinalIgnoreCase)) return "SimpleFontHook";
        if (name.StartsWith("translation_patch_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("wpm_payload_", StringComparison.OrdinalIgnoreCase))
            return L.T("漢化補丁的完整副本", "Exact copy of the localization patch");
        if (IsFont(name)) return L.T("漢化補丁使用的字型檔", "Font file used by the patch");
        // Before 1.5 a subfolder held the proxy itself, and a second one led to it.
        if (record.Proxy.IndexOf('\\') > 0 && file.Relative.Equals(record.Host, StringComparison.OrdinalIgnoreCase))
            return L.T("入口橋接，轉到「" + record.Folder + "」裡的代理", "Entry bridge to the proxy in “" + record.Folder + "”");
        return L.T("載入代理，負責載入漢化", "Proxy that loads the patch");
    }

    static DateTime? ReadLastRun(InstallRecord record) {
        if (record.ProxyLog.Length == 0 || !File.Exists(record.ProxyLog)) return null;
        DateTime written = File.GetLastWriteTimeUtc(record.ProxyLog);
        if (written < record.InstalledAt.ToUniversalTime()) return null;
        return written.ToLocalTime();
    }

    /// <summary>The hotkey SimpleFontHook really registered in the last run, or null.</summary>
    public static string RegisteredHotkey(string game) {
        try {
            string trace = Path.Combine(Path.GetDirectoryName(game), "FontHook.trace.log");
            if (!File.Exists(trace)) return null;
            string line = Tail(trace).LastOrDefault(l => l.Contains("Registered configured hotkey") || l.Contains("Registered toggle hotkey"));
            if (line == null) return null;
            Match configured = Regex.Match(line, @"vk=(\d{1,3}) modifiers=(\d{1,2})");
            if (configured.Success) return new FontPreset { Vk = int.Parse(configured.Groups[1].Value), Modifiers = int.Parse(configured.Groups[2].Value) }.HotkeyText();
            Match fallback = Regex.Match(line, @"Registered toggle hotkey (.+)$");
            return fallback.Success ? fallback.Groups[1].Value.Trim() : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>The last lines of a log the game may still be writing to.</summary>
    static string[] Tail(string file) {
        const int Limit = 64 * 1024;
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
            if (stream.Length > Limit) stream.Seek(-Limit, SeekOrigin.End);
            using (var reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd().Replace("\r", "").Split('\n');
        }
    }

    /// <summary>Changes whenever a file that decides the status or the settings on screen changes, so unchanged files are not read again.</summary>
    public static string Fingerprint(string game, InstallRecord record) {
        var text = new StringBuilder();
        string root = Path.GetDirectoryName(game);
        Stamp(text, Integration.Marker(game));
        Stamp(text, Path.Combine(root, "FontHook.trace.log"));
        Stamp(text, Path.Combine(root, "FontHook.ini"));
        if (record != null) {
            Stamp(text, record.ProxyLog);
            Stamp(text, record.SourcePatch);
            foreach (RecordedFile file in record.Files) Stamp(text, file.Target);
        }
        return text.ToString();
    }

    static void Stamp(StringBuilder text, string path) {
        if (path.Length == 0) return;
        var info = new FileInfo(path);
        text.Append(path).Append('|').Append(info.Exists ? info.Length + "|" + info.LastWriteTimeUtc.Ticks : "-").Append('\n');
    }
}
}

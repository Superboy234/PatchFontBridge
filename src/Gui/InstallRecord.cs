using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace WinmmProxyMaker {
/// <summary>One file listed in install.xml.</summary>
sealed class RecordedFile {
    public string Target = "", Relative = "", Role = "", VisibleBackup = "";
    /// <summary>There was a file here before the installation.</summary>
    public bool Existed;
    /// <summary>The original patch, taken out of the way by the installation.</summary>
    public bool Retired;
}

/// <summary>The parts of an installation the interface explains to the user. Read-only; Integration owns the file.</summary>
sealed class InstallRecord {
    public const string TranslationFolder = "漢化補丁";
    public string Marker = "", Root = "", Host = "", Folder = "", Payload = "", SourcePatch = "", Proxy = "", ProxyLog = "";
    public bool Legacy;
    /// <summary>The installation was interrupted and has to be restored.</summary>
    public bool Pending;
    public FontPreset Preset;
    public StartupMode? Startup;
    public DateTime InstalledAt;
    /// <summary>When the proxy last wrote its log since the installation, or null.</summary>
    public DateTime? LastRun;
    public readonly List<RecordedFile> Files = new List<RecordedFile>();
    /// <summary>Logs the installation created, relative to the game folder; restoring deletes them.</summary>
    public readonly List<string> Logs = new List<string>();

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

    /// <summary>Null when the game has no readable installation record.</summary>
    public static InstallRecord Read(string game) {
        try {
            string marker = Integration.Marker(game);
            return File.Exists(marker) ? Parse(marker, Path.GetDirectoryName(Path.GetFullPath(game))) : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (XmlException) { return null; }
        catch (FormatException) { return null; }
        catch (ArgumentException) { return null; }
    }

    static InstallRecord Parse(string marker, string root) {
        XElement x = XDocument.Load(marker).Root;
        string proxy = (string)x.Attribute("PrimaryProxy") ?? "";
        var record = new InstallRecord {
            Marker = marker, Root = root, Legacy = (string)x.Attribute("Format") != "2", Pending = (string)x.Attribute("State") == "pending",
            Host = Path.GetFileName(proxy), Folder = (string)x.Attribute("Folder") ?? Path.GetDirectoryName(proxy.Length == 0 ? "x" : proxy) ?? "",
            Payload = (string)x.Attribute("Payload") ?? "", SourcePatch = (string)x.Attribute("SourcePatch") ?? "",
            Proxy = proxy, ProxyLog = proxy.Length == 0 ? "" : Path.Combine(root, proxy) + ".proxy.log"
        };
        StartupMode startup;
        if (Enum.TryParse((string)x.Attribute("Startup") ?? "", true, out startup)) record.Startup = startup;
        if (x.Element("FontPreset") != null) try { record.Preset = FontPreset.Read(x.Element("FontPreset")); } catch (Exception) { record.Preset = null; }
        string installed = (string)x.Attribute("InstalledAt");
        if (installed != null) record.InstalledAt = DateTime.Parse(installed, null, System.Globalization.DateTimeStyles.RoundtripKind);
        foreach (XElement f in x.Elements("File")) record.Files.Add(ParseFile(f, record));
        if (x.Element("Logs") != null) foreach (XElement log in x.Element("Logs").Elements("Log")) record.Logs.Add(Relative((string)log.Attribute("Path") ?? "", root));
        record.LastRun = ReadLastRun(record);
        return record;
    }

    static RecordedFile ParseFile(XElement f, InstallRecord record) {
        string target = (string)f.Attribute("Target") ?? Path.Combine(record.Root, (string)f.Attribute("Name") ?? "");
        var file = new RecordedFile {
            Target = target, Existed = (bool?)f.Attribute("Existed") ?? false, Retired = (bool?)f.Attribute("Retired") ?? false,
            VisibleBackup = (string)f.Attribute("VisibleBackup") ?? "",
            Relative = Relative(target, record.Root)
        };
        file.Role = RoleOf(file, record);
        return file;
    }

    static string Relative(string path, string root) {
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
        if (Regex.IsMatch(name, @"\.(ttf|otf|ttc)$", RegexOptions.IgnoreCase)) return L.T("漢化補丁使用的字型檔", "Font file used by the patch");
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

    /// <summary>Changes whenever a file that decides the status changes, so unchanged files are not hashed again.</summary>
    public static string Fingerprint(string game, InstallRecord record) {
        var text = new StringBuilder();
        string root = Path.GetDirectoryName(game);
        Stamp(text, Integration.Marker(game));
        Stamp(text, Path.Combine(root, "FontHook.trace.log"));
        if (record != null) {
            Stamp(text, record.ProxyLog);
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

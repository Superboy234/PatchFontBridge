using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace WinmmProxyMaker {
/// <summary>One file the installation wrote, replaced or moved out of the way.</summary>
sealed class InstalledFile {
    public XElement Xml;
    /// <summary>Validated full paths. Visible is the optional .bak next to the original.</summary>
    public string Target, BackupFile, Visible;
    public bool Existed, Retired, ReadOnly;
    public string InstalledHash { get { return (string)Xml.Attribute("InstalledHash"); } }
    public string OriginalHash { get { return (string)Xml.Attribute("OriginalHash"); } }

    public bool IsOriginal(string hash) { return Existed && hash == OriginalHash; }
    public bool IsInstalled(string hash) { return !Retired && hash == InstalledHash; }
}

/// <summary>
/// install.xml. Its location decides which folder may be changed, so a moved game folder still restores
/// and a tampered record cannot point elsewhere.
/// </summary>
sealed class Installation {
    public const string Folder = ".WinmmProxyMaker", RootMarker = "WinmmProxyMaker-install.xml", LegacyBackups = "WinmmProxyMaker-backups";

    public XElement Xml;
    public string Marker, Root, Game, SourcePatch, Backup;
    public List<InstalledFile> Files = new List<InstalledFile>();
    /// <summary>Logs the proxies and SimpleFontHook create; the ones that existed before are not listed.</summary>
    public List<string> Logs = new List<string>();
    public List<string> CreatedDirectories = new List<string>();

    public bool Pending { get { return Text("State") == "pending"; } }
    public string Text(string attribute) { return (string)Xml.Attribute(attribute) ?? ""; }

    public DateTime? InstalledAt {
        get {
            DateTime value;
            return DateTime.TryParse(Text("InstalledAt"), null, System.Globalization.DateTimeStyles.RoundtripKind, out value) ? value : (DateTime?)null;
        }
    }

    public IEnumerable<string> Directories {
        get { return Files.Select(f => Path.GetDirectoryName(f.Target)).Concat(new[] { Root, Path.GetDirectoryName(Marker) }); }
    }

    public static string MarkerFor(string game) {
        string root = Path.GetDirectoryName(Path.GetFullPath(game)), old = Path.Combine(root, RootMarker);
        return File.Exists(old) ? old : Path.Combine(root, Folder, "install.xml");
    }

    public static Installation Load(string marker) {
        marker = Path.GetFullPath(marker);
        if (!File.Exists(marker)) throw new FileNotFoundException(L.T("沒有可還原的安裝紀錄：", "There is no installation record: ") + marker);
        XElement xml;
        try { xml = XDocument.Load(new MemoryStream(FileOps.Read(marker))).Root; }
        catch (XmlException e) {
            throw new InvalidDataException(L.T("安裝紀錄已損毀：", "The installation record is damaged: ") + marker + "\n"
                + L.T("原始檔案仍保留在同一資料夾的 backups 內。", "The original files are still in the backups folder next to it.") + "\n" + e.Message, e);
        }
        var r = new Installation { Xml = xml, Marker = marker, Root = RootOf(marker) };
        if (xml.Attribute("Format") == null) LegacyInstall.Convert(xml);
        if (r.Text("Format") != "2")
            throw new InvalidDataException(L.T("這份安裝紀錄由較新的版本建立，請使用新版工具。", "This record was written by a newer version; use that version."));
        r.Read();
        return r;
    }

    static string RootOf(string marker) {
        string folder = Path.GetDirectoryName(marker), name = Path.GetFileName(marker);
        if (name.Equals(RootMarker, StringComparison.OrdinalIgnoreCase)) return folder;
        if (name.Equals("install.xml", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(folder).Equals(Folder, StringComparison.OrdinalIgnoreCase))
            return Path.GetDirectoryName(folder);
        throw new InvalidDataException(L.T("這不是安裝紀錄的位置：", "This is not where an installation record lives: ") + marker);
    }

    void Read() {
        string recordedGame = PathGuard.Normalize(Text("Game")), recordedRoot = Path.GetDirectoryName(recordedGame);
        Func<string, string> here = path => {
            string full = PathGuard.Normalize(path);
            return PathGuard.IsUnder(recordedRoot, full) ? Path.Combine(Root, full.Substring(recordedRoot.TrimEnd('\\').Length + 1)) : full;
        };
        Game = Path.Combine(Root, Path.GetFileName(recordedGame));
        SourcePatch = Text("SourcePatch").Length == 0 ? "" : here(Text("SourcePatch"));
        Backup = PathGuard.Inside(Root, here(Text("Backup")));
        if (!PathGuard.IsUnder(Path.Combine(Root, Folder, "backups"), Backup) && !PathGuard.IsUnder(Path.Combine(Root, LegacyBackups), Backup))
            throw new InvalidDataException(L.T("備份路徑無效：", "Invalid backup path: ") + Backup);

        foreach (var x in Xml.Elements("File")) {
            var f = new InstalledFile {
                Xml = x, Target = here((string)x.Attribute("Target")),
                Existed = (bool)x.Attribute("Existed"), Retired = (bool?)x.Attribute("Retired") ?? false, ReadOnly = (bool?)x.Attribute("ReadOnly") ?? false
            };
            // The only file that may be written outside the game folder is the patch the user picked there.
            bool outsideSource = f.Retired && f.Existed && SourcePatch.Length > 0 && PathGuard.Same(f.Target, SourcePatch);
            if (!outsideSource) PathGuard.Inside(Root, f.Target);
            f.BackupFile = PathGuard.Child(Backup, (string)x.Attribute("BackupFile"));
            string visible = (string)x.Attribute("VisibleBackup");
            if (visible != null) {
                f.Visible = here(visible);
                if (!f.Visible.StartsWith(f.Target + ".", StringComparison.OrdinalIgnoreCase) || !f.Visible.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)
                    || Path.GetDirectoryName(f.Visible) != Path.GetDirectoryName(f.Target))
                    throw new InvalidDataException(L.T("備份檔名無效：", "Invalid backup name: ") + visible);
            }
            Files.Add(f);
        }
        foreach (var x in Xml.Elements("CreatedDirectory")) CreatedDirectories.Add(PathGuard.Inside(Root, here((string)x.Attribute("Path"))));
        if (Xml.Element("Logs") != null) {
            foreach (var x in Xml.Element("Logs").Elements("Log")) {
                string log = PathGuard.Inside(Root, here((string)x.Attribute("Path")));
                if (log.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) Logs.Add(log);
            }
        } else if (InstalledAt != null) {
            // Records before 1.5 do not list logs; ones created after the installation are ours.
            Logs.AddRange(LogsFor(Root, Files.Where(f => !f.Retired).Select(f => f.Target))
                .Where(log => File.Exists(log) && File.GetCreationTimeUtc(log) >= InstalledAt.Value.AddSeconds(-2)));
        }
    }

    /// <summary>Hosts are DLLs, except winspool.drv.</summary>
    public static bool IsLibrary(string path) {
        return path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".drv", StringComparison.OrdinalIgnoreCase);
    }

    public static IEnumerable<string> LogsFor(string root, IEnumerable<string> targets) {
        return targets.Where(IsLibrary).Select(t => t + ".proxy.log")
            .Concat(new[] { Path.Combine(root, "FontHook.trace.log") });
    }

    public void Save() {
        var stream = new MemoryStream();
        new XDocument(Xml).Save(stream);
        FileOps.Write(Marker, stream.ToArray());
    }
}
}

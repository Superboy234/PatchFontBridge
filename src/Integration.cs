using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WinmmProxyMaker {
/// <summary>Restoring would overwrite files that changed after the installation. Restore with force to back them up and continue.</summary>
sealed class ModifiedFilesException : Exception {
    public readonly List<string> Files;
    public ModifiedFilesException(List<string> files) : base(
        L.T("以下檔案在安裝後被其他程式或使用者改過，已停止以免覆蓋：", "These files were changed after the installation; stopped so they are not overwritten:")
        + "\n- " + string.Join("\n- ", files) + "\n"
        + L.T("若確定要還原，請使用強制還原（命令列：restore <遊戲> --force）；上述檔案會先備份。",
              "To restore anyway, use a forced restore (command line: restore <game> --force); the files above are backed up first.")) {
        Files = files;
    }
}

static class Integration {
    sealed class Snapshot { public byte[] Bytes; public DateTime Written; }

    static readonly Regex stagingName = new Regex(@"^proxy-.+-\d{8}-\d{6}-[0-9a-f]{6}$", RegexOptions.IgnoreCase);
    static readonly Regex payloadName = new Regex(@"^(translation_patch|wpm_payload)_[0-9a-f]{8}\.dll$", RegexOptions.IgnoreCase);
    static readonly Regex backupName = new Regex(@"^\d{8}-\d{6}-[0-9a-f]{8}$", RegexOptions.IgnoreCase);

    public static string Marker(string game) { return Installation.MarkerFor(game); }

    public static byte[] FontBinary(string arch) {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("sfh." + arch)) {
            if (stream == null) throw new Exception(L.T("套件缺少 SimpleFontHook：", "SimpleFontHook is missing from this build: ") + arch);
            using (var memory = new MemoryStream()) {
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }
    }

    /// <summary>FontHook.ini with the startup picker off, as UTF-8. Unknown content is kept byte for byte.</summary>
    public static byte[] Configure(byte[] ini) {
        var text = new IniText(ini);
        text.Set("PickerShowOnStartup", "0");
        text.Set("PickerRequireGameWindow", "1");
        return text.Bytes();
    }

    static XElement ReadPackage(string package) {
        var m = XDocument.Load(new MemoryStream(FileOps.Read(Path.Combine(package, "package.xml")))).Root;
        if ((string)m.Attribute("Format") != "2")
            throw new Exception(L.T("這個套件由舊版工具建立，請重新建立。", "This package was made by an old version; build it again."));
        return m;
    }

    public static string Preview(string package) {
        var m = ReadPackage(package);
        string root = Path.GetDirectoryName((string)m.Attribute("Game")), folder = (string)m.Attribute("Folder");
        var lines = new List<string> { L.T("安裝位置：", "Install to: ") + root, "" };
        foreach (var f in m.Elements("File")) lines.Add("+ " + (string)f.Attribute("Path"));
        lines.Add("+ FontHook.ini");
        lines.Add("");
        lines.Add(L.T("原漢化 DLL：", "Original patch: ") + (string)m.Attribute("SourcePatch"));
        lines.Add((string)m.Attribute("OriginalMode") == "delete"
            ? L.T("移除原 DLL（仍保留還原備份）", "Remove the original DLL (a restore backup is kept)")
            : L.T("原 DLL 與被取代的 DLL 另存為 .bak", "Keep the original and replaced DLLs as .bak"));
        if (!string.IsNullOrEmpty(folder))
            lines.Add(L.T("漢化補丁放在「" + folder + "」，入口 DLL 放在遊戲資料夾。", "The patch goes into \"" + folder + "\", the host DLL into the game folder."));
        if (m.Element("FontPreset") != null) {
            var preset = FontPreset.Read(m.Element("FontPreset"));
            lines.Add(L.T("字型：", "Font: ") + preset.Face + L.T("；快捷鍵：", "; hotkey: ") + preset.HotkeyText());
        }
        return string.Join(Environment.NewLine, lines);
    }

    /// <param name="settings">During an update, the FontHook.ini of the installation it replaces.</param>
    public static void Install(string package, Action<string> log, byte[] settings = null) {
        package = Path.GetFullPath(package);
        var m = ReadPackage(package);
        string game = PathGuard.Normalize((string)m.Attribute("Game")), root = Path.GetDirectoryName(game);
        string source = PathGuard.Normalize((string)m.Attribute("SourcePatch")), host = (string)m.Attribute("Host");
        ProcessCheck.EnsureStopped(game);
        if (FileOps.Hash(game) != (string)m.Attribute("GameHash")) throw new Exception(L.T("遊戲 EXE 已變更，請重新分析。", "The game EXE has changed; analyze it again."));
        if (!File.Exists(source) || FileOps.Hash(source) != (string)m.Attribute("SourcePatchHash"))
            throw new Exception(L.T("原漢化 DLL 已變更或不存在，請重新分析：", "The original patch DLL changed or is gone; analyze again: ") + source);
        string marker = Marker(game);
        if (File.Exists(marker))
            throw new Exception(L.T("這個遊戲已有安裝紀錄，請使用更新，或先還原再安裝。", "This game already has an installation; update it, or restore it first."));

        var data = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in m.Elements("File")) {
            string name = (string)f.Attribute("Path");
            byte[] bytes = FileOps.Read(PathGuard.Child(package, name));
            if (FileOps.Hash(bytes) != (string)f.Attribute("Hash")) throw new Exception(L.T("套件內的檔案已變更：", "A file in the package has changed: ") + name);
            data.Add(PathGuard.Child(root, name), bytes);
        }
        string ini = PathGuard.Inside(root, Path.Combine(root, "FontHook.ini"));
        byte[] previous = settings ?? (File.Exists(ini) ? FileOps.Read(ini) : null);
        data[ini] = m.Element("FontPreset") == null ? Configure(previous) : FontPreset.Read(m.Element("FontPreset")).Apply(previous);

        // The proxies go last: until they exist the game cannot start a half-copied installation.
        var targets = data.Keys.OrderBy(t => !Path.GetFileName(t).Equals(host, StringComparison.OrdinalIgnoreCase) ? 0 : PathGuard.Same(Path.GetDirectoryName(t), root) ? 2 : 1).ToList();
        bool retire = !data.ContainsKey(source) && PathGuard.IsUnder(root, source);
        if (retire) targets.Add(source);
        FileOps.CleanTemps(targets.Select(Path.GetDirectoryName).Concat(new[] { Path.GetDirectoryName(marker) }));

        string backup = PathGuard.Inside(root, Path.Combine(root, Installation.Folder, "backups", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8)));
        Directory.CreateDirectory(backup);
        var xml = new XElement("Installation", new XAttribute("Format", "2"), new XAttribute("Game", game), new XAttribute("SourcePatch", source),
            new XAttribute("Backup", backup), new XAttribute("State", "pending"), new XAttribute("Version", AppInfo.Version),
            new XAttribute("PrimaryProxy", (string)m.Attribute("PrimaryProxy") ?? host), new XAttribute("Payload", (string)m.Attribute("Payload")),
            new XAttribute("InstalledAt", DateTime.UtcNow.ToString("o")));
        foreach (string name in new[] { "Host", "SystemHash", "Architecture", "Placement", "Folder", "Startup", "OriginalMode" })
            if (m.Attribute(name) != null) xml.Add(new XAttribute(name, (string)m.Attribute(name)));
        if (m.Element("FontPreset") != null) xml.Add(m.Element("FontPreset"));

        bool keepVisible = (string)m.Attribute("OriginalMode") == "bak";
        for (int i = 0; i < targets.Count; i++) {
            byte[] added;
            data.TryGetValue(targets[i], out added);
            xml.Add(BackUp(targets[i], added, backup, i + ".bin", keepVisible));
        }
        foreach (string directory in MissingDirectories(root, data.Keys)) xml.Add(new XElement("CreatedDirectory", new XAttribute("Path", directory)));
        xml.Add(new XElement("Logs", Installation.LogsFor(root, data.Keys).Where(l => !File.Exists(l)).Select(l => new XElement("Log", new XAttribute("Path", l)))));

        var record = new Installation { Xml = xml, Marker = marker };
        record.Save();
        try {
            foreach (var f in xml.Elements("File").Where(f => f.Attribute("VisibleBackup") != null))
                FileOps.Write((string)f.Attribute("VisibleBackup"), FileOps.Read(Path.Combine(backup, (string)f.Attribute("BackupFile"))));
            foreach (string target in targets.Where(data.ContainsKey)) FileOps.Write(target, data[target]);
            if (retire) FileOps.Delete(source);
            xml.SetAttributeValue("State", "complete");
            record.Save();
        } catch (Exception e) {
            try { Restore(marker, log); }
            catch (Exception rollback) {
                throw new Exception(e.Message + "\n" + L.T("自動還原沒有完成，請關閉遊戲後再按一次還原：", "The automatic rollback did not finish. Close the game and restore again: ") + rollback.Message, e);
            }
            throw;
        }
        log(L.T("安裝完成：漢化代理與 SimpleFontHook ", "Installed the patch proxy and SimpleFontHook ") + (string)m.Attribute("Architecture") + "\n" + L.T("備份：", "Backup: ") + backup);
        PrepareLog(ProxyLog(root, record));
        CleanUp(root, package, backup);
    }

    static XElement BackUp(string target, byte[] added, string backup, string name, bool keepVisible) {
        bool exists = File.Exists(target);
        var f = new XElement("File", new XAttribute("Target", target), new XAttribute("BackupFile", name), new XAttribute("Existed", exists), new XAttribute("Retired", added == null));
        string addedHash = added == null ? null : FileOps.Hash(added);
        if (added != null) f.Add(new XAttribute("InstalledHash", addedHash));
        if (!exists) return f;
        byte[] old = FileOps.Read(target);
        string oldHash = FileOps.Hash(old);
        FileOps.Write(Path.Combine(backup, name), old);
        f.Add(new XAttribute("OriginalHash", oldHash));
        if (FileOps.IsReadOnly(target)) f.Add(new XAttribute("ReadOnly", true));
        if (keepVisible && Installation.IsLibrary(target) && oldHash != addedHash) {
            string visible = target + ".bak";
            if (File.Exists(visible)) visible = target + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".bak";
            f.Add(new XAttribute("VisibleBackup", visible));
        }
        return f;
    }

    /// <summary>Folders the installation has to create, innermost first.</summary>
    static IEnumerable<string> MissingDirectories(string root, IEnumerable<string> targets) {
        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string target in targets)
            for (string d = Path.GetDirectoryName(target); PathGuard.IsUnder(root, d) && !Directory.Exists(d); d = Path.GetDirectoryName(d)) missing.Add(d);
        return missing.OrderByDescending(d => d.Length);
    }

    /// <summary>Removes the used staging package, and only what no installation can still need. Never fails an installation.</summary>
    static void CleanUp(string root, string package, string activeBackup) {
        try {
            string folder = Path.Combine(root, Installation.Folder), builds = Path.Combine(folder, "builds");
            if (PathGuard.IsUnder(builds, package)) FileOps.TryDeleteDirectory(package);
            if (Directory.Exists(builds)) {
                foreach (var stale in new DirectoryInfo(builds).GetDirectories().Where(d => stagingName.IsMatch(d.Name) && d.CreationTimeUtc < DateTime.UtcNow.AddDays(-1)))
                    FileOps.TryDeleteDirectory(stale.FullName);
                if (!Directory.EnumerateFileSystemEntries(builds).Any()) Directory.Delete(builds);
            }
            // installation.xml means that backup was restored completely; anything the user changed stays.
            var finished = new DirectoryInfo(Path.Combine(folder, "backups")).GetDirectories()
                .Where(d => backupName.IsMatch(d.Name) && !PathGuard.Same(d.FullName, activeBackup) && File.Exists(Path.Combine(d.FullName, "installation.xml")))
                .Where(d => !new[] { "user-font-settings-*", "modified-*", "patch-*" }.Any(kept => d.EnumerateFileSystemInfos(kept).Any()))
                .OrderByDescending(d => d.Name, StringComparer.Ordinal).Skip(3);
            foreach (var old in finished.Where(d => d.CreationTimeUtc < DateTime.UtcNow.AddDays(-30)).ToList()) FileOps.TryDeleteDirectory(old.FullName);
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static bool IsSettings(Installation r, InstalledFile f) { return PathGuard.Same(f.Target, Path.Combine(r.Root, "FontHook.ini")); }

    /// <summary>Everything a restore would overwrite although it is neither ours nor the original. FontHook.ini is meant to change.</summary>
    static List<string> ModifiedFiles(Installation r) {
        var modified = new List<string>();
        foreach (var f in r.Files) {
            if (File.Exists(f.Target) && !IsSettings(r, f)) {
                string hash = FileOps.Hash(f.Target);
                if (!f.IsOriginal(hash) && !f.IsInstalled(hash)) modified.Add(f.Target);
            }
            if (f.Visible != null && File.Exists(f.Visible) && FileOps.Hash(f.Visible) != f.OriginalHash) modified.Add(f.Visible);
        }
        return modified;
    }

    static bool NeedsOriginal(InstalledFile f) { return f.Existed && !(File.Exists(f.Target) && f.IsOriginal(FileOps.Hash(f.Target))); }

    /// <summary>The original bytes: from the backup, the visible .bak, or an installed copy of the same file. Null when all are gone.</summary>
    static byte[] OriginalBytes(Installation r, InstalledFile f) {
        var copies = new[] { f.BackupFile, f.Visible }.Concat(r.Files.Where(o => !o.Retired && o.InstalledHash == f.OriginalHash).Select(o => o.Target));
        foreach (string copy in copies) {
            if (copy == null || !File.Exists(copy)) continue;
            byte[] bytes = FileOps.Read(copy);
            if (FileOps.Hash(bytes) == f.OriginalHash) return bytes;
        }
        return null;
    }

    /// <summary>The installed copy of the patch if it is the last one, because the file it was made from is gone and does not come back. Otherwise null.</summary>
    public static string LastCopyOfPatch(Installation r) {
        if (r.SourcePatch.Length == 0 || File.Exists(r.SourcePatch) || r.Files.Any(f => f.Existed && PathGuard.Same(f.Target, r.SourcePatch))) return null;
        return r.Files.Where(f => !f.Retired && !f.Existed && payloadName.IsMatch(Path.GetFileName(f.Target))).Select(f => f.Target).FirstOrDefault(File.Exists);
    }

    /// <summary>Puts the original files back. Safe to repeat after an interruption: files already restored are left alone.</summary>
    public static void Restore(string marker, Action<string> log, bool force = false) {
        var r = Installation.Load(marker);
        ProcessCheck.EnsureStopped(r.Game);
        FileOps.CleanTemps(r.Directories);

        var modified = ModifiedFiles(r);
        if (modified.Count > 0 && !force) throw new ModifiedFilesException(modified);
        var originals = new Dictionary<InstalledFile, byte[]>();
        var lost = new List<string>();
        foreach (var f in r.Files.Where(NeedsOriginal)) {
            byte[] bytes = OriginalBytes(r, f);
            if (bytes == null) lost.Add(f.Target); else originals.Add(f, bytes);
        }
        if (lost.Count > 0) {
            string text = L.T("原始檔案的備份遺失或已變更，無法還原：", "The backup of these original files is missing or changed, so they cannot be restored:") + "\n- " + string.Join("\n- ", lost);
            if (!force) throw new Exception(text + "\n" + L.T("強制還原會保留這些檔案目前的內容，並還原其餘檔案。", "A forced restore leaves these files as they are and restores the rest."));
            log(text);
        }

        string stamp = DateTime.Now.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
        if (modified.Count > 0) {
            string saved = Path.Combine(r.Backup, "modified-" + stamp);
            foreach (string path in modified)
                FileOps.Write(Path.Combine(saved, PathGuard.IsUnder(r.Root, path) ? path.Substring(r.Root.TrimEnd('\\').Length + 1) : Path.GetFileName(path)), FileOps.Read(path));
            log(L.T("已備份 " + modified.Count + " 個被改過的檔案：", "Backed up " + modified.Count + " changed file(s): ") + saved);
        }
        var settings = r.Files.FirstOrDefault(f => IsSettings(r, f));
        if (settings != null && File.Exists(settings.Target)) {
            byte[] current = FileOps.Read(settings.Target);
            if (!settings.IsOriginal(FileOps.Hash(current)) && !settings.IsInstalled(FileOps.Hash(current))) {
                string saved = Path.Combine(r.Backup, "user-font-settings-" + stamp + ".ini");
                FileOps.Write(saved, current);
                log(L.T("使用期間的字型設定已另行備份：", "Font settings changed while in use were saved to: ") + saved);
            }
        }

        string patch = LastCopyOfPatch(r);
        if (patch != null) {
            string saved = Path.Combine(r.Backup, "patch-" + stamp + ".dll");
            FileOps.Write(saved, FileOps.Read(patch));
            log(L.T("原漢化 DLL 已不在原處，因此留下一份副本：", "The original patch DLL is gone from its place, so a copy was kept: ") + saved);
        }

        foreach (var pair in originals) FileOps.Write(pair.Key.Target, pair.Value);
        foreach (var f in r.Files) {
            if (f.ReadOnly && File.Exists(f.Target)) File.SetAttributes(f.Target, File.GetAttributes(f.Target) | FileAttributes.ReadOnly);
            if (!f.Existed && File.Exists(f.Target)) FileOps.Delete(f.Target);
            if (f.Visible != null && File.Exists(f.Visible) && !lost.Contains(f.Target)) FileOps.Delete(f.Visible);
        }
        foreach (string path in r.Logs) FileOps.TryDelete(path);
        foreach (string directory in r.CreatedDirectories.OrderByDescending(d => d.Length))
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) FileOps.Retry(directory, () => Directory.Delete(directory));
        FileOps.Write(Path.Combine(r.Backup, "installation.xml"), FileOps.Read(marker));
        FileOps.Delete(marker);
        log(L.T("還原完成：原 DLL 與字型設定已恢復。", "Restored: the original DLLs and font settings are back."));
    }

    /// <summary>Restores the present installation, runs the new one, and brings the old one back if that fails.</summary>
    /// <param name="createAndInstall">Gets the FontHook.ini in use, or null, and passes it to <see cref="Install"/>.</param>
    public static void Upgrade(string game, Action<byte[]> createAndInstall, Action<string> log) {
        string marker = Marker(game);
        if (!File.Exists(marker)) { createAndInstall(null); return; }
        var old = Installation.Load(marker);
        ProcessCheck.EnsureStopped(game);
        byte[] markerBytes = FileOps.Read(marker);
        var snapshots = new Dictionary<string, Snapshot>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in old.Files.Select(f => f.Target).Concat(old.Files.Where(f => f.Visible != null).Select(f => f.Visible)).Concat(old.Logs))
            snapshots[path] = File.Exists(path) ? new Snapshot { Bytes = FileOps.Read(path), Written = File.GetLastWriteTimeUtc(path) } : null;

        try {
            var settings = old.Files.FirstOrDefault(f => IsSettings(old, f));
            Snapshot inUse = settings == null ? null : snapshots[settings.Target];
            Restore(marker, log);
            createAndInstall(inUse == null ? null : inUse.Bytes);
        } catch (ModifiedFilesException) { throw; }
        catch (Exception error) {
            // An interrupted installation is not worth going back to; the restored originals are.
            if (old.Pending) throw;
            try {
                string current = Marker(game);
                if (File.Exists(current) && !FileOps.Read(current).SequenceEqual(markerBytes)) Restore(current, log);
                Reinstate(old, snapshots, markerBytes);
                log(L.T("更新沒有完成，已回到更新前的安裝。", "The update did not finish; the previous installation is back."));
            } catch (Exception rollback) {
                throw new Exception(error.Message + "\n" + L.T("回到更新前的安裝也沒有完成：", "Going back to the previous installation also failed: ") + rollback.Message, error);
            }
            throw;
        }
    }

    static void Reinstate(Installation old, Dictionary<string, Snapshot> snapshots, byte[] markerBytes) {
        // Marked pending first, so an interruption in here can still be restored.
        old.Xml.SetAttributeValue("State", "pending");
        old.Save();
        foreach (var pair in snapshots) {
            if (pair.Value == null) {
                if (File.Exists(pair.Key)) FileOps.Delete(pair.Key);
            } else {
                FileOps.Write(pair.Key, pair.Value.Bytes);
                File.SetLastWriteTimeUtc(pair.Key, pair.Value.Written);
            }
        }
        FileOps.Write(old.Marker, markerBytes);
    }

    static void SaveSettings(Installation r, byte[] ini) {
        var f = r.Files.FirstOrDefault(x => IsSettings(r, x));
        if (f == null) throw new Exception(L.T("安裝紀錄缺少字型設定。", "The installation record has no font settings entry."));
        byte[] old = File.Exists(f.Target) ? FileOps.Read(f.Target) : null;
        FileOps.Write(f.Target, ini);
        f.Xml.SetAttributeValue("InstalledHash", FileOps.Hash(ini));
        try { r.Save(); }
        catch {
            if (old != null) FileOps.Write(f.Target, old); else FileOps.Delete(f.Target);
            throw;
        }
    }

    public static void ApplyPreset(string game, FontPreset preset, Action<string> log) {
        string reason;
        if (!Loaded(game, out reason)) throw new Exception(reason);
        var r = Installation.Load(Marker(game));
        string ini = Path.Combine(r.Root, "FontHook.ini");
        r.Xml.Elements("FontPreset").Remove();
        r.Xml.Add(preset.Xml());
        SaveSettings(r, preset.Apply(File.Exists(ini) ? FileOps.Read(ini) : null));
        log(L.T("設定已套用：", "Settings applied: ") + Path.GetFileName(game) + L.T("；下次啟動遊戲生效（", "; they take effect the next time the game starts (") + preset.HotkeyText() + L.T("）。", ")."));
    }

    public static bool Loaded(string game, out string reason) {
        var state = Inspect(game);
        reason = state.Reason;
        return state.Loaded;
    }

    /// <summary>Everything the GUI and CLI show about one game's installation. Reads only; never throws for a damaged installation.</summary>
    public static InstallState Inspect(string game) {
        var s = new InstallState { Marker = Marker(game), Reason = L.T("尚未安裝", "Not installed") };
        s.Installed = File.Exists(s.Marker);
        if (!s.Installed) return s;
        try {
            var r = Installation.Load(s.Marker);
            s.Version = r.Text("Version");
            s.SourcePatch = r.SourcePatch;
            s.Pending = r.Pending;
            s.Host = r.Text("Host").Length > 0 ? r.Text("Host") : Path.GetFileName(r.Text("PrimaryProxy"));
            s.Placement = r.Text("Placement").Length > 0 ? r.Text("Placement") : PlacementOf(r);
            s.Startup = r.Text("Startup");
            s.Original = r.Text("OriginalMode");
            s.Modified = ModifiedFiles(r);
            s.Lost = r.Files.Where(f => NeedsOriginal(f) && OriginalBytes(r, f) == null).Select(f => f.Target).ToList();
            string system = s.Host.Length > 0 && r.Text("SystemHash").Length > 0 ? Core.SystemPath(s.Host, r.Text("Architecture") == "x64" ? (ushort)0x8664 : (ushort)0x14c) : null;
            s.HostOutdated = system != null && File.Exists(system) && FileOps.Hash(system) != r.Text("SystemHash");
            s.Loaded = CheckLoaded(r, out s.Reason);
        } catch (Exception e) { s.Reason = L.T("無法確認安裝狀態：", "Cannot check the installation: ") + e.Message; }
        return s;
    }

    /// <summary>Records before 1.5 name only the folder of the main proxy.</summary>
    static string PlacementOf(Installation r) {
        string proxy = r.Text("PrimaryProxy"), folder = proxy.Length == 0 ? "" : Path.GetDirectoryName(proxy);
        if (folder.Length == 0) return "root";
        return folder == "dll" ? "dll" : folder == "漢化補丁" ? "translation" : "patch";
    }

    static string ProxyLog(string root, Installation r) { return PathGuard.Child(root, r.Text("PrimaryProxy")) + ".proxy.log"; }

    /// <summary>
    /// An administrator can install into folders where a game started normally may not create files, such as Program Files.
    /// The proxy could then never report a result. So the empty log is put there, writable for everyone who uses the computer.
    /// </summary>
    static void PrepareLog(string log) {
        try {
            using (var user = WindowsIdentity.GetCurrent())
                if (File.Exists(log) || !new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator)) return;
            FileOps.Write(log, new byte[0]);
            FileSecurity access = File.GetAccessControl(log);
            access.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.Modify, AccessControlType.Allow));
            File.SetAccessControl(log, access);
            // Older than the installation: the game has not run yet.
            File.SetLastWriteTimeUtc(log, DateTime.UtcNow.AddDays(-1));
        } catch (SystemException) { }   // Only the report depends on it, and not every file system has permissions.
    }

    static bool CheckLoaded(Installation r, out string reason) {
        if (r.Pending) {
            reason = L.T("上次安裝中斷，請按還原，或重新安裝以更新。", "The last installation was interrupted; restore it or install again.");
            return false;
        }
        if (r.Text("PrimaryProxy").Length == 0 || r.Text("Payload").Length == 0 || r.InstalledAt == null) {
            reason = L.T("這是舊版安裝，不會記錄載入結果；請更新整合以確認載入狀態。", "This older installation does not log load results; update it to check them.");
            return false;
        }
        var broken = r.Files.Where(f => !f.Retired && Installation.IsLibrary(f.Target)
            && (!File.Exists(f.Target) || FileOps.Hash(f.Target) != f.InstalledHash)).Select(f => Path.GetFileName(f.Target)).Distinct().ToList();
        if (broken.Count > 0) {
            reason = L.T("安裝的 DLL 遺失或已變更：", "Installed DLLs are missing or changed: ") + string.Join(", ", broken);
            return false;
        }
        string log = ProxyLog(r.Root, r);
        if (!File.Exists(log) || File.GetLastWriteTimeUtc(log) < r.InstalledAt.Value) {
            reason = L.T("等待啟動遊戲以確認載入", "Start the game once to confirm that it loads");
            return false;
        }
        return ReadLoadResult(Encoding.UTF8.GetString(FileOps.Read(log)), r.Text("Payload"), out reason);
    }

    /// <summary>Judges the last result or crash in the log; fields it does not know are ignored.</summary>
    static bool ReadLoadResult(string log, string payload, out string reason) {
        Match result = null, crash = null;
        foreach (string line in log.Split('\n')) {
            var match = Regex.Match(line, @"\sload_error=(\d+)\s+font_error=(\d+)(?:\s|$)");
            if (match.Success && line.Contains("payload=" + payload + " ")) { result = match; crash = null; }
            match = Regex.Match(line, @"\sfatal=\w+(?:\s+export=(\S+))?");
            if (match.Success) crash = match;
        }
        if (crash != null) {
            reason = L.T("代理無法呼叫系統 DLL，遊戲已停止；請更新整合或改用其他入口：", "The proxy could not reach the system DLL and the game was stopped; update the installation or choose another host: ") + crash.Value.Trim();
            return false;
        }
        if (result == null) {
            reason = L.T("載入紀錄沒有這次安裝的結果，請再啟動一次遊戲。", "The load log has no result for this installation; start the game once more.");
            return false;
        }
        uint patch, font;
        // An unreadable number is still an error.
        if (!uint.TryParse(result.Groups[1].Value, out patch)) patch = uint.MaxValue;
        if (!uint.TryParse(result.Groups[2].Value, out font)) font = uint.MaxValue;
        var problems = new List<string>();
        if (patch != 0) problems.Add(L.T("漢化補丁載入失敗：", "The patch failed to load: ") + ErrorText(patch));
        if (font != 0) problems.Add(L.T("SimpleFontHook 載入失敗：", "SimpleFontHook failed to load: ") + ErrorText(font));
        reason = problems.Count == 0 ? L.T("漢化與 SimpleFontHook 已成功載入", "The patch and SimpleFontHook loaded successfully") : string.Join("\n", problems);
        return problems.Count == 0;
    }

    static string ErrorText(uint code) {
        string text;
        switch (code) {
            case 2: case 3: text = L.T("找不到檔案，可能被防毒軟體隔離", "file not found; antivirus software may have quarantined it"); break;
            case 5: text = L.T("存取被拒，可能被防毒軟體封鎖或沒有讀取權限", "access denied; antivirus software or file permissions may block it"); break;
            case 126: text = L.T("找不到它需要的其他 DLL，常見原因是缺少 Visual C++ 可轉散發套件或補丁附帶的檔案", "a DLL it depends on is missing, often the Visual C++ Redistributable or a file shipped with the patch"); break;
            case 127: text = L.T("相依 DLL 的版本不符，缺少需要的函式", "a DLL it depends on is the wrong version and lacks a required function"); break;
            case 193: text = L.T("檔案損壞或 32／64 位元不符", "the file is damaged or of the wrong 32/64-bit kind"); break;
            case 206: text = L.T("遊戲路徑太長，請移到較短的路徑", "the game path is too long; move it to a shorter one"); break;
            case 225: text = L.T("被防毒軟體判定為威脅而封鎖", "blocked by antivirus software as a threat"); break;
            case 577: case 1260: case 4551: text = L.T("被 Windows 安全性原則封鎖（例如智慧型應用程式控制）", "blocked by a Windows security policy such as Smart App Control"); break;
            case 998: text = L.T("初始化時存取了無效的記憶體，可能與遊戲版本不符", "it accessed invalid memory while starting; it may not match the game version"); break;
            case 1114: text = L.T("DLL 初始化失敗，可能與遊戲版本不符，或與其他補丁衝突", "the DLL refused to initialize; it may not match the game version or conflicts with another patch"); break;
            default: text = code > int.MaxValue ? L.T("未知錯誤", "unknown error") : new Win32Exception((int)code).Message; break;
        }
        return text + L.T("（錯誤 ", " (error ") + code + L.T("）", ")");
    }
}
}

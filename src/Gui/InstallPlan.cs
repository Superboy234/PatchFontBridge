using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace WinmmProxyMaker {
/// <summary>What happens to one file.</summary>
enum FileAction { Add, Replace, Update, Move, Remove, Restore, Keep, Missing }

sealed class PlanItem {
    public FileAction Action;
    public string Path = "", Note = "";
}

/// <summary>One confirmed set of choices. Nothing in here follows the window afterwards.</summary>
sealed class InstallRequest {
    public string Game, Patch, Host, HostEvidence, Placement, OriginalMode;
    public PatchOrigin PatchOrigin;
    public StartupMode Startup;
    /// <summary>Its fields are what the installation writes; all others stay as they are in the game's FontHook.ini.</summary>
    public FontPreset Preset;
    public InstallRecord Record;
    /// <summary>Files the update could not put back first, because their backup is gone.</summary>
    public List<string> Lost = new List<string>();

    public bool IsUpdate { get { return Record != null; } }
    public string Root { get { return Path.GetDirectoryName(Game); } }

    /// <summary>The folder below the game folder that receives the patch copy and its fonts, or "".</summary>
    public string Folder {
        get {
            if (Placement == "translation") return InstallRecord.TranslationFolder;
            if (Placement == "dll") return "dll";
            if (Placement != "patch") return "";
            string folder = Path.GetDirectoryName(Patch), prefix = Root.TrimEnd('\\') + "\\";
            return folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? folder.Substring(prefix.Length) : "";
        }
    }

    /// <summary>Builds and installs. Reads the game again, so a file changed since the review is noticed.</summary>
    public void Execute(Action<string> log) {
        string staging = Path.Combine(Root, ".WinmmProxyMaker", "builds");
        Integration.Upgrade(Game, () => {
            Analysis analysis = Core.AnalyzeGame(Game);
            Core.BindPatch(analysis, Patch);
            Candidate host = analysis.Candidates.FirstOrDefault(c => c.Name == Host);
            if (host == null) throw new Exception(L.T("遊戲已變更，不再能使用 " + Host + "。請重新分析。", "The game changed and can no longer use " + Host + ". Analyze it again."));
            string package = Core.Build(analysis, host, staging, Startup, log, Placement, OriginalMode, Preset);
            Integration.Install(package, log);
        }, log);
    }
}

/// <summary>The game folder as the new installation finds it: an update puts the original files back first.</summary>
sealed class RestoredFolder {
    readonly Dictionary<string, string> restored = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public RestoredFolder(InstallRecord record) {
        if (record == null) return;
        foreach (RecordedFile f in record.Files) {
            restored[f.Target] = f.Existed ? f.OriginalHash : null;
            if (f.VisibleBackup.Length > 0) restored[f.VisibleBackup] = null;
        }
    }

    /// <summary>The hash of a file, or null when there is none.</summary>
    public string Hash(string path) {
        string hash;
        return restored.TryGetValue(path, out hash) ? hash : File.Exists(path) ? Core.Hash(path) : null;
    }
}

/// <summary>Lists every file an installation or a restore touches, before anything is written.</summary>
sealed class InstallPlan {
    /// <summary>A file of the new installation. Hash is empty when its content is only known later.</summary>
    sealed class NewFile { public string Target, Role, Hash; }

    public readonly List<PlanItem> Items = new List<PlanItem>();
    /// <summary>A reason the installation would fail, found while planning, or null.</summary>
    public string Blocker;
    public string OriginalNote = "";

    void Add(FileAction action, string path, string note) { Items.Add(new PlanItem { Action = action, Path = path, Note = note }); }

    static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

    // Mirrors Core.Build (which files a package holds) and Integration.Install (what happens to existing files).
    public static InstallPlan ForInstall(InstallRequest r) {
        var plan = new InstallPlan();
        if (r.Lost.Count > 0) {
            plan.Blocker = L.T("更新會先還原，但這些原檔的備份不見了。請先按「還原」，確認後再重新安裝：", "An update restores first, but the backup of these original files is gone. Choose Restore, confirm it, and install again:") + "\n" + string.Join("\n", r.Lost);
            return plan;
        }
        try { plan.List(r); }
        catch (Exception e) { plan.Blocker = Problems.Explain(e); }
        return plan;
    }

    void List(InstallRequest r) {
        var folder = new RestoredFolder(r.Record);
        string patch = folder.Hash(r.Patch);
        if (patch == null) throw MissingPatch(r);
        List<NewFile> files = NewFiles(r, folder, patch);
        var backups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (NewFile f in files) AddNew(r, folder, f, backups);
        DescribeOriginal(r, folder, files.FirstOrDefault(f => Same(Path.Combine(r.Root, f.Target), r.Patch)), patch, backups);
        if (r.IsUpdate) AddLeftovers(r, files.Select(f => Path.Combine(r.Root, f.Target)).ToList(), backups);
        Add(r.IsUpdate ? FileAction.Update : FileAction.Add, @".WinmmProxyMaker\", L.T("安裝紀錄，以及還原用的備份", "Installation record and the backups used for restoring"));
    }

    static Exception MissingPatch(InstallRequest r) {
        string advice = r.IsUpdate && Same(r.Patch, r.Record.SourcePatch) ? r.Record.SourceAdvice : null;
        return new FileNotFoundException(advice ?? L.T("找不到漢化補丁：", "The localization patch was not found: ") + r.Patch);
    }

    static List<NewFile> NewFiles(InstallRequest r, RestoredFolder folder, string patch) {
        var game = new Pe(r.Game);
        string bits = GameScan.Bits(game);
        var files = new List<NewFile> {
            new NewFile { Target = "winmm.dll", Hash = FileOps.Hash(Integration.FontBinary(Core.Arch(game))), Role = "SimpleFontHook" + L.T("（" + bits + "）", " (" + bits + ")") },
            new NewFile { Target = r.Host, Hash = "", Role = L.T("載入代理。載入漢化，其他呼叫轉送給 Windows 的 " + r.Host, "Proxy. Loads the patch and forwards every other call to the Windows " + r.Host) },
            new NewFile { Target = Path.Combine(r.Folder, "translation_patch_" + patch.Substring(0, 8) + ".dll"), Hash = patch, Role = L.T("漢化補丁的完整副本", "Exact copy of the localization patch") }
        };
        foreach (string name in Core.FontNames(PatchBytes(r, patch))) {
            string font = folder.Hash(Path.Combine(Path.GetDirectoryName(r.Patch), name)) ?? folder.Hash(Path.Combine(r.Root, name));
            if (font == null) throw Core.MissingFont(name);
            files.Add(new NewFile { Target = Path.Combine(r.Folder, name), Hash = font, Role = L.T("漢化補丁使用的字型檔", "Font file used by the patch") });
        }
        FontFields fields = r.Preset.Fields;
        files.Add(new NewFile { Target = "FontHook.ini", Hash = "", Role = fields == FontFields.All ? L.T("字型與快捷鍵設定；啟動時不顯示選單", "Font and hotkey settings; the menu stays hidden at startup")
            : fields != FontFields.None ? L.T("字型與快捷鍵設定，只改變：" + FontPreset.NamesOf(fields), "Font and hotkey settings; this changes: " + FontPreset.NamesOf(fields))
            : L.T("字型與快捷鍵設定維持目前的內容；啟動時不顯示選單", "The font and hotkey settings stay as they are now; the menu stays hidden at startup") });
        return files;
    }

    /// <summary>The patch itself, or during an update the copy or the backup of it, because the original was moved away.</summary>
    static byte[] PatchBytes(InstallRequest r, string hash) {
        IEnumerable<string> places = new[] { r.Patch };
        if (r.IsUpdate)
            places = places.Concat(r.Record.Files.Where(f => !f.Retired && f.InstalledHash == hash).Select(f => f.Target))
                .Concat(r.Record.Files.Where(f => f.Existed && f.OriginalHash == hash).Select(f => f.BackupFile));
        string place = places.FirstOrDefault(p => File.Exists(p) && Core.Hash(p) == hash);
        if (place == null) throw MissingPatch(r);
        return FileOps.Read(place);
    }

    /// <summary>The backup Integration.Install leaves next to a file it replaces or removes, or null.</summary>
    static string VisibleBackup(InstallRequest r, RestoredFolder folder, string file) {
        if (r.OriginalMode != "bak" || !Installation.IsLibrary(file)) return null;
        return folder.Hash(file + ".bak") == null ? file + ".bak" : file + L.T(".（編號）.bak", ".(number).bak");
    }

    void AddNew(InstallRequest r, RestoredFolder folder, NewFile f, HashSet<string> backups) {
        string full = Path.Combine(r.Root, f.Target), old = folder.Hash(full), note = f.Role;
        bool settings = f.Target == "FontHook.ini", exists = File.Exists(full);
        bool ours = r.IsUpdate && r.Record.Files.Any(o => !o.Retired && Same(o.Target, full));
        string backup = old == null || old == f.Hash ? null : VisibleBackup(r, folder, full);
        if (backup != null) backups.Add(backup);
        FileAction action = !exists ? FileAction.Add : ours || settings ? FileAction.Update : old == f.Hash ? FileAction.Keep : FileAction.Replace;
        if (action == FileAction.Keep) note += L.T("；已經有內容相同的檔案", "; an identical file is already there");
        // The patch's own backup is described with the original.
        else if (backup != null && !File.Exists(backup) && !Same(full, r.Patch)) note += L.T("。原檔另存為 " + Path.GetFileName(backup), ". The original is kept as " + Path.GetFileName(backup));
        else if (action == FileAction.Replace && backup == null) note += L.T("。會取代同名的檔案，還原時再放回", ". Replaces the file of the same name; restoring puts that one back");
        Add(action, f.Target, note);
    }

    /// <param name="replacedBy">The new file that takes the place of the patch, or null.</param>
    void DescribeOriginal(InstallRequest r, RestoredFolder folder, NewFile replacedBy, string hash, HashSet<string> backups) {
        string shown = InstallRecord.Relative(r.Patch, r.Root);
        if (Same(shown, r.Patch)) {
            OriginalNote = L.T("原檔不在遊戲資料夾內，會留在原處，不做任何變更。", "The original is outside the game folder. It stays where it is and is not changed.");
            Add(FileAction.Keep, shown, L.T("原漢化 DLL", "Original patch DLL"));
            return;
        }
        if (replacedBy != null && replacedBy.Hash == hash) {
            OriginalNote = L.T("原檔本來就在安裝的位置，內容不變。", "The original already is where the copy goes, so it does not change.");
            return;
        }
        string backup = VisibleBackup(r, folder, r.Patch);
        if (backup == null) {
            OriginalNote = L.T("從原本的位置移除，只在 .WinmmProxyMaker 保留還原用的備份。", "Removed from its place. Only the backup in .WinmmProxyMaker remains, for restoring.");
            if (replacedBy == null && File.Exists(r.Patch)) Add(FileAction.Remove, shown, L.T("原漢化 DLL，還原時會放回", "Original patch DLL; restoring puts it back"));
            return;
        }
        backups.Add(backup);
        string name = Path.GetFileName(backup), target = InstallRecord.Relative(backup, r.Root);
        // Nothing else can be there: a backup of the user's own would have led to a number.
        if (File.Exists(backup)) {
            OriginalNote = L.T("已經改名為 " + name + "，維持不變。", "Already renamed to " + name + "; it stays like that.");
            Add(FileAction.Keep, target, L.T("原漢化 DLL", "Original patch DLL"));
        } else {
            OriginalNote = L.T("改名為 " + name + "，留在原本的資料夾。", "Renamed to " + name + " in its own folder.");
            Add(FileAction.Move, shown, L.T("原漢化 DLL，改名為 " + target, "Original patch DLL, renamed to " + target));
        }
    }

    /// <summary>What the restore that starts an update changes and the new installation does not touch again.</summary>
    void AddLeftovers(InstallRequest r, List<string> targets, HashSet<string> backups) {
        foreach (RecordedFile old in r.Record.Files) {
            bool exists = File.Exists(old.Target);
            if (!targets.Any(t => Same(t, old.Target)) && !Same(old.Target, r.Patch)) {
                if (!old.Existed) { if (exists) Add(FileAction.Remove, old.Relative, L.T("上一版安裝的檔案，新版不再使用", "Installed by the previous version and no longer used")); }
                else if (!exists || Core.Hash(old.Target) != old.OriginalHash)
                    Add(FileAction.Restore, old.Relative, old.Retired ? L.T("上一個漢化補丁的原檔，放回原處", "The original of the previous patch returns to its place") : L.T("放回安裝前的檔案，新版不再取代它", "The file from before the installation returns; the new version does not replace it"));
            }
            if (old.VisibleBackup.Length > 0 && File.Exists(old.VisibleBackup) && !backups.Contains(old.VisibleBackup))
                Add(FileAction.Remove, InstallRecord.Relative(old.VisibleBackup, r.Root), L.T("上一次安裝留下的備份，不再需要", "Backup left by the previous installation, no longer needed"));
        }
        AddLogs(r.Record, L.T("執行記錄，下次啟動遊戲會重新產生", "Log file; the next start of the game writes a new one"));
    }

    /// <summary>The logs a restore deletes. An installation by an administrator prepares an empty one; nothing is lost with that.</summary>
    void AddLogs(InstallRecord record, string note) {
        foreach (string log in record.Logs) {
            var file = new FileInfo(Path.Combine(record.Root, log));
            if (file.Exists && file.Length > 0) Add(FileAction.Remove, log, note);
        }
    }

    public static InstallPlan ForRestore(InstallRecord record, InstallState state) {
        var plan = new InstallPlan();
        foreach (RecordedFile file in record.Files) {
            if (state.Lost.Any(l => Same(l, file.Target))) {
                if (File.Exists(file.Target)) plan.Add(FileAction.Keep, file.Relative, L.T("備份遺失，保留目前的檔案", "Its backup is gone, so the present file stays"));
                else plan.Add(FileAction.Missing, file.Relative, L.T("備份遺失，檔案也不在了；還原後仍然不會有這個檔案", "Its backup is gone and so is the file; it will still be missing after restoring"));
                continue;
            }
            // Removed already, for example by antivirus software.
            if (file.Gone && !file.Existed) continue;
            bool modified = state.Modified.Any(m => Same(m, file.Target));
            string note = modified ? L.T("安裝後被改過，會先備份", "Changed after the installation; backed up first")
                : record.SourceGone && Same(file.Relative, record.Payload) ? L.T("漢化補丁的副本。原本的檔案已經不在了，所以會先另存一份到 .WinmmProxyMaker\\backups", "Copy of the patch. The original file is gone, so a copy is saved in .WinmmProxyMaker\\backups first")
                : file.Existed ? L.T("放回安裝前的檔案", "The file from before the installation returns") : file.Role;
            plan.Add(file.Existed ? FileAction.Restore : FileAction.Remove, file.Relative, note);
            if (file.VisibleBackup.Length > 0) plan.Add(FileAction.Remove, InstallRecord.Relative(file.VisibleBackup, record.Root), L.T("原檔已放回，不再需要這份備份", "No longer needed once the original is back"));
        }
        plan.AddLogs(record, L.T("執行記錄", "Log file"));
        return plan;
    }
}

/// <summary>Turns exceptions into something the user can act on.</summary>
static class Problems {
    const int SharingViolation = unchecked((int)0x80070020), LockViolation = unchecked((int)0x80070021), DiskFull = unchecked((int)0x80070070);

    public static string Explain(Exception e) {
        if (e is UnauthorizedAccessException)
            return L.T("沒有寫入遊戲資料夾的權限。請以系統管理員身分重新開啟這個工具，再試一次。", "No permission to write to the game folder. Reopen this tool as administrator and try again.") + "\n" + e.Message;
        if (e.HResult == SharingViolation || e.HResult == LockViolation)
            return L.T("有檔案正在使用中。請關閉遊戲和啟動器後再試一次。", "A file is in use. Close the game and its launcher, then try again.") + "\n" + e.Message;
        if (e.HResult == DiskFull) return L.T("磁碟空間不足。", "The disk is full.") + "\n" + e.Message;
        return e.Message;
    }
}
}

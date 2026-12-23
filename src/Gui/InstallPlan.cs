using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;

namespace WinmmProxyMaker {
/// <summary>What happens to one file.</summary>
enum FileAction { Add, Replace, Update, Move, Remove, Restore, Keep }

sealed class PlanItem {
    public FileAction Action;
    public string Path = "", Note = "";
}

/// <summary>One confirmed set of choices. Nothing in here follows the window afterwards.</summary>
sealed class InstallRequest {
    public string Game, Patch, Host, Placement, OriginalMode, InstalledVersion;
    public PatchOrigin PatchOrigin;
    public StartupMode Startup;
    public FontPreset Preset;
    public InstallRecord Record;

    public bool IsUpdate { get { return Record != null; } }
    public string Root { get { return Path.GetDirectoryName(Game); } }

    /// <summary>The folder below the game folder that receives the proxy and the patch copy, or "".</summary>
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

/// <summary>Lists every file an installation or a restore touches, before anything is written.</summary>
sealed class InstallPlan {
    public readonly List<PlanItem> Items = new List<PlanItem>();
    /// <summary>A reason the installation would fail, found while planning, or null.</summary>
    public string Blocker;
    public string OriginalNote = "";

    void Add(FileAction action, string path, string note) { Items.Add(new PlanItem { Action = action, Path = path, Note = note }); }

    // Mirrors Core.Build (which files a package holds) and Integration.Install (what happens to existing files).
    public static InstallPlan ForInstall(InstallRequest r) {
        var plan = new InstallPlan();
        string folder = r.Folder, bits = "";
        try { bits = GameScan.Bits(new Pe(r.Game)); }
        catch (Exception e) { plan.Blocker = e.Message; }

        var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        targets["winmm.dll"] = "SimpleFontHook" + L.T("（" + bits + "）", " (" + bits + ")");
        if (folder.Length > 0) targets[r.Host] = L.T("入口橋接。遊戲只在自己的資料夾找 DLL，由它轉到「" + folder + "」裡的代理", "Entry bridge. The game only looks for DLLs in its own folder, so this file leads to the proxy in “" + folder + "”");
        targets[Path.Combine(folder, r.Host)] = L.T("載入代理。載入漢化，其他呼叫轉送給 Windows 的 " + r.Host, "Proxy. Loads the patch and forwards every other call to the Windows " + r.Host);
        targets[Path.Combine(folder, plan.PayloadName(r))] = L.T("漢化補丁的完整副本", "Exact copy of the localization patch");
        foreach (string font in plan.PatchFonts(r)) {
            string target = Path.Combine(folder, font);
            if (!File.Exists(Path.Combine(r.Root, target))) targets[target] = L.T("漢化補丁使用的字型檔", "Font file used by the patch");
        }
        targets["FontHook.ini"] = L.T("字型與快捷鍵設定；啟動時不顯示選單", "Font and hotkey settings; the menu stays hidden at startup");

        bool keepBackups = r.OriginalMode == "bak";
        foreach (var target in targets) {
            string full = Path.Combine(r.Root, target.Key);
            bool ours = r.IsUpdate && r.Record.Owns(full), exists = File.Exists(full), isPatch = Same(full, r.Patch);
            bool backup = !ours && exists && keepBackups && full.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !isPatch;
            string note = target.Value + (backup ? L.T("。原檔另存為 " + BackupName(full), ". The existing file is kept as " + BackupName(full)) : "");
            plan.Add(ours || (exists && target.Key == "FontHook.ini") ? FileAction.Update : exists ? FileAction.Replace : FileAction.Add, target.Key, note);
        }
        if (r.IsUpdate) plan.AddLeftovers(r, targets.Keys);
        plan.DescribeOriginal(r, targets.Keys.Any(t => Same(Path.Combine(r.Root, t), r.Patch)), keepBackups);
        plan.Add(r.IsUpdate ? FileAction.Update : FileAction.Add, @".WinmmProxyMaker\", L.T("安裝紀錄，以及還原用的備份", "Installation record and the backups used for restoring"));
        return plan;
    }

    static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

    static string BackupName(string file) {
        string name = Path.GetFileName(file);
        return File.Exists(file + ".bak") ? name + L.T(".<編號>.bak", ".<number>.bak") : name + ".bak";
    }

    string PayloadName(InstallRequest r) {
        if (r.IsUpdate && r.PatchOrigin == PatchOrigin.Installed && r.Record.Payload.Length > 0) return r.Record.Payload;
        try { return "translation_patch_" + Core.Hash(r.Patch).Substring(0, 8) + ".dll"; }
        catch (Exception e) { Blocker = e.Message; return "translation_patch_….dll"; }
    }

    IEnumerable<string> PatchFonts(InstallRequest r) {
        if (!File.Exists(r.Patch)) return new string[0];
        // Core keeps this scan private; without it the review still works but leaves out the patch's fonts.
        MethodInfo scan = typeof(Core).GetMethod("FontResources", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(string), typeof(string) }, null);
        if (scan == null) return new string[0];
        try { return ((Dictionary<string, string>)scan.Invoke(null, new object[] { r.Patch, r.Root })).Keys.ToArray(); }
        catch (TargetInvocationException e) { Blocker = e.InnerException.Message; return new string[0]; }
    }

    void AddLeftovers(InstallRequest r, IEnumerable<string> targets) {
        foreach (RecordedFile old in r.Record.Files) {
            if (old.Retired || targets.Any(t => Same(Path.Combine(r.Root, t), old.Target))) continue;
            Add(old.Existed ? FileAction.Restore : FileAction.Remove, old.Relative, L.T("上一版安裝的檔案，新版不再使用", "Installed by the previous version and no longer used"));
        }
    }

    void DescribeOriginal(InstallRequest r, bool overwritten, bool keepBackups) {
        bool inside = r.Patch.StartsWith(r.Root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        string shown = inside ? r.Patch.Substring(r.Root.TrimEnd('\\').Length + 1) : r.Patch;
        if (!inside) {
            OriginalNote = L.T("原檔不在遊戲資料夾內，會留在原處，不做任何變更。", "The original is outside the game folder. It stays where it is and is not changed.");
            Add(FileAction.Keep, shown, L.T("原漢化 DLL", "Original patch DLL"));
            return;
        }
        string backup = BackupName(r.Patch), target = Path.Combine(Path.GetDirectoryName(shown), backup);
        if (keepBackups) {
            OriginalNote = L.T("改名為 " + backup + "，留在原本的資料夾。", "Renamed to " + backup + " in its own folder.");
            Add(FileAction.Move, shown, L.T("原漢化 DLL，改名為 " + target, "Original patch DLL, renamed to " + target));
        } else {
            OriginalNote = L.T("從原本的位置移除，只在 .WinmmProxyMaker 保留還原用的備份。", "Removed from its place. Only the backup in .WinmmProxyMaker remains, for restoring.");
            if (!overwritten) Add(FileAction.Remove, shown, L.T("原漢化 DLL，還原時會放回", "Original patch DLL; restoring puts it back"));
        }
    }

    public static InstallPlan ForRestore(InstallRecord record, InstallState state) {
        var plan = new InstallPlan();
        foreach (RecordedFile file in record.Files) {
            bool modified = state.Modified.Any(m => Same(m, file.Target));
            string note = modified ? L.T("安裝後被改過，會先備份", "Changed after the installation; backed up first") : file.Existed ? L.T("放回安裝前的檔案", "The file from before the installation returns") : file.Role;
            plan.Add(file.Existed ? FileAction.Restore : FileAction.Remove, file.Relative, note);
            if (file.VisibleBackup.Length > 0) plan.Add(FileAction.Remove, Path.GetFileName(file.VisibleBackup), L.T("原檔已放回，不再需要這份備份", "No longer needed once the original is back"));
        }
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

    /// <summary>What a load_error or font_error number in the proxy log means.</summary>
    public static string LoadError(int code) {
        const int FileNotFound = 2, AccessDenied = 5, ModuleNotFound = 126, DllInitFailed = 1114, BadImage = 193;
        switch (code) {
            case FileNotFound:
            case ModuleNotFound: return L.T("找不到這個 DLL，或缺少它需要的其他 DLL（錯誤 " + code + "）", "the DLL or another DLL it needs is missing (error " + code + ")");
            case AccessDenied: return L.T("存取被拒，可能被防毒軟體擋下（錯誤 5）", "access denied, possibly blocked by antivirus software (error 5)");
            case BadImage: return L.T("位元數不符或檔案損壞（錯誤 193）", "wrong architecture or damaged file (error 193)");
            case DllInitFailed: return L.T("DLL 自己的初始化失敗（錯誤 1114）", "the DLL's own initialization failed (error 1114)");
            default: return L.T("錯誤 " + code + "：", "error " + code + ": ") + new Win32Exception(code).Message;
        }
    }
}
}

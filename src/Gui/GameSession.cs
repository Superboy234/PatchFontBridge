using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace WinmmProxyMaker {
/// <summary>Where the patch path came from. A path never outlives the game it belongs to.</summary>
enum PatchOrigin { None, Detected, Installed, User }

/// <summary>Where the font settings on screen came from.</summary>
enum PresetOrigin { Default, User, Game, ExistingIni }

enum GamePhase {
    Empty, NotFound, Analyzing, AnalysisFailed, NoHost, NeedsPatch, PatchRejected, NeedsHost, Ready,
    Waiting, Loaded, LoadFailed, Modified, FilesMissing, HostOutdated, LegacyInstall, Interrupted, RecordUnreadable
}

/// <summary>Everything read from disk about one game. Run on a worker thread.</summary>
sealed class GameScan {
    public string Game = "";
    public bool Found;
    public Analysis Analysis;
    public string AnalysisError, SettingsProblem;
    public List<PatchCandidate> Patches = new List<PatchCandidate>();
    public InstallState Install = new InstallState();
    public InstallRecord Record;
    public FontPreset GamePreset;
    public string Hotkey, Fingerprint = "";

    public static GameScan Run(string game) {
        var scan = new GameScan { Game = game, Found = File.Exists(game) };
        if (!scan.Found) return scan;
        try { scan.Analysis = Core.AnalyzeGame(game); }
        catch (Exception e) { scan.AnalysisError = e.Message; }
        scan.Record = InstallRecord.Read(game);
        scan.Install = Inspect(game);
        scan.Fingerprint = InstallRecord.Fingerprint(game, scan.Record);
        scan.Hotkey = InstallRecord.RegisteredHotkey(game);
        try { scan.GamePreset = ReadPreset(game, scan.Install.Installed); }
        catch (IOException e) { scan.SettingsProblem = e.Message; }
        catch (UnauthorizedAccessException e) { scan.SettingsProblem = e.Message; }
        // Makes the next look at the status read the file again.
        if (scan.SettingsProblem != null) scan.Fingerprint = "";
        if (scan.Analysis != null)
            try {
                scan.Patches = Core.FindPatches(scan.Analysis)
                    .Where(p => PatchProblem(p.Path, scan.Analysis, scan.Record) == null).ToList();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        return scan;
    }

    public static InstallState Inspect(string game) {
        try { return Integration.Inspect(game); }
        catch (Exception e) {
            string marker = Integration.Marker(game);
            return new InstallState { Marker = marker, Installed = File.Exists(marker), Reason = e.Message };
        }
    }

    /// <summary>The settings in the game's FontHook.ini, or null when there is no such file. Those that count are written even when nobody edits them.</summary>
    public static FontPreset ReadPreset(string game, bool installed) {
        string file = Path.Combine(Path.GetDirectoryName(game), "FontHook.ini");
        if (!File.Exists(file)) return null;
        var ini = new IniText(FileOps.Read(file));
        FontPreset preset = FontPreset.Parse(ini).With(FontFields.None);
        // A file from before the installation usually names no hotkey; then the installation adds the one of this tool.
        return installed || ini.Get("PickerHotkeyVK") != null ? preset : new FontPreset().With(FontFields.Hotkey).Over(preset);
    }

    /// <summary>Why this file cannot be the patch for the game, or null.</summary>
    public static string PatchProblem(string patch, Analysis analysis, InstallRecord record) {
        if (!File.Exists(patch)) return L.T("找不到這個檔案。", "This file does not exist.");
        if (record != null && record.Owns(patch))
            return L.T("這是本工具安裝或備份的檔案，更新時會被換掉。", "This file was installed or backed up by this tool and is replaced during an update.") + L.T("", " ")
                + (record.SourceAdvice ?? L.T("請選擇漢化補丁原本的 DLL。", "Choose the patch's own DLL."));
        try {
            if (Core.IsFontHook(patch)) return L.T("這是 SimpleFontHook 本身，不是漢化補丁。", "This is SimpleFontHook itself, not a localization patch.");
            var file = new Pe(patch);
            if (!file.IsDll) return L.T("這不是 DLL 檔案。", "This is not a DLL.");
            if (analysis != null && file.Machine != analysis.Game.Machine)
                return L.T("位元數不同：遊戲是 " + Bits(analysis.Game) + "，這個 DLL 是 " + Bits(file) + "。", "Architecture mismatch: the game is " + Bits(analysis.Game) + ", this DLL is " + Bits(file) + ".");
            return null;
        }
        catch (Exception e) { return L.T("無法讀取這個 DLL：", "This DLL cannot be read: ") + e.Message; }
    }

    public static string Bits(Pe file) { return Core.Arch(file) == "x86" ? L.T("32 位元", "32-bit") : L.T("64 位元", "64-bit"); }
}

/// <summary>
/// The game being worked on and every choice made for it. Knows nothing about windows.
/// Choosing another game drops all per-game choices, and results of older background work are refused by ticket.
/// </summary>
sealed class GameSession {
    readonly Dictionary<string, string> chosenPatches = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    /// <summary>What the game's FontHook.ini says, or null when it has none.</summary>
    FontPreset settings;
    /// <summary>What the user changed for this game and is not in its file yet.</summary>
    FontPreset edit = new FontPreset().With(FontFields.None);
    /// <summary>The settings on screen after the last edit in any game. A game without a file starts with them; for others the edited ones are only offered.</summary>
    FontPreset draft;
    bool scanning, quietScan, found, checkingPatch, placementChosen, hostChosen;
    string settingsProblem;
    int gameRevision, patchRevision;

    public string GameText = "", GamePath = "", PatchText = "", PatchPath = "";
    public PatchOrigin PatchOrigin;
    public string PatchEvidence = "", PatchProblem;
    public List<PatchCandidate> Patches = new List<PatchCandidate>();
    public Analysis Analysis;
    public string AnalysisError;
    public InstallState Install = new InstallState();
    public InstallRecord Record;
    /// <summary>The hotkey registered in the last run, or null.</summary>
    public string RegisteredHotkey;
    /// <summary>State of the files behind Install; unchanged files need no new check.</summary>
    public string Fingerprint = "";
    public string Host = "", Placement = "root", OriginalMode = "bak";
    public StartupMode Startup = StartupMode.Entry;
    public FontPreset Preset = new FontPreset();

    public int Revision { get { return gameRevision; } }
    /// <summary>The game exists and no result is outstanding.</summary>
    public bool IsSettled { get { return found && !scanning; } }
    public string Root { get { return GamePath.Length == 0 ? "" : Path.GetDirectoryName(GamePath); } }

    static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

    /// <summary>A full path, or "" when the text is not one.</summary>
    public static string Normalize(string text) {
        text = (text ?? "").Trim().Trim('"').Trim();
        try { return text.Length > 0 && Path.IsPathRooted(text) ? Path.GetFullPath(text) : ""; }
        catch (ArgumentException) { return ""; }
        catch (NotSupportedException) { return ""; }
        catch (PathTooLongException) { return ""; }
    }

    // ---- Game -------------------------------------------------------------------------------

    /// <summary>Switches to another game. Returns false when the text still means the same game.</summary>
    public bool SelectGame(string text) {
        string path = Normalize(text);
        bool same = path.Length > 0 && Same(path, GamePath);
        GameText = text ?? "";
        if (same) return false;
        gameRevision++;
        GamePath = path;
        found = scanning = false;
        ForgetGame();
        string chosen;
        if (path.Length > 0 && chosenPatches.TryGetValue(path, out chosen)) SetPatch(chosen, PatchOrigin.User, "");
        else SetPatch("", PatchOrigin.None, "");
        return true;
    }

    void ForgetGame() {
        Analysis = null;
        AnalysisError = null;
        Install = new InstallState();
        Record = null;
        RegisteredHotkey = null;
        Fingerprint = "";
        Patches = new List<PatchCandidate>();
        Host = "";
        Placement = "root";
        OriginalMode = "bak";
        Startup = StartupMode.Entry;
        placementChosen = hostChosen = false;
        edit = new FontPreset().With(FontFields.None);
        SettingsRead(null);
    }

    /// <summary>Starts reading the game; pass the ticket back with the result.</summary>
    /// <param name="quiet">Keep showing the current state until the result arrives.</param>
    public int BeginScan(bool quiet) {
        scanning = !quiet;
        quietScan = quiet;
        return ++gameRevision;
    }

    /// <summary>Takes the result over unless the user has moved on. Choices already made for this game stay.</summary>
    public bool Accept(int ticket, GameScan scan) {
        if (ticket != gameRevision || !Same(scan.Game, GamePath)) return false;
        scanning = false;
        found = scan.Found;
        Analysis = scan.Analysis;
        AnalysisError = scan.AnalysisError;
        Patches = scan.Patches;
        UpdateInstall(scan.Install, scan.Record, scan.Hotkey, scan.Fingerprint);

        if (SelectedHost == null || SelectedHost.Foreign && !hostChosen) {
            // A DLL of another mod is never chosen for the user.
            List<Candidate> free = Hosts.Where(h => !h.Foreign).ToList();
            Candidate installed = Record == null ? null : free.FirstOrDefault(h => Same(h.Name, Record.Host));
            Host = installed != null ? installed.Name : free.Count > 0 ? free[0].Name : "";
        }
        // Once installed, the user's own choice is the installed patch; its original may have been renamed since.
        if (PatchOrigin != PatchOrigin.User || IsInstalledPatch(PatchPath)) AdoptPatch();
        // The file may be there, or be another one, by now.
        else if (PatchPath.Length > 0 && (!quietScan || PatchProblem != null)) CheckPatchAgain();
        ChoosePlacementFor(PatchPath);
        if (scan.SettingsProblem == null) SettingsRead(scan.GamePreset);
        else settingsProblem = scan.SettingsProblem;
        return true;
    }

    public void UpdateInstall(InstallState state, InstallRecord record, string hotkey, string fingerprint) {
        if (Record == null && record != null) {
            if (record.Startup != null) Startup = record.Startup.Value;
            if (state.Original.Length > 0) OriginalMode = state.Original;
        }
        Install = state;
        Record = record;
        RegisteredHotkey = hotkey;
        Fingerprint = fingerprint;
    }

    public List<Candidate> Hosts { get { return Analysis == null ? new List<Candidate>() : Analysis.Candidates; } }

    public void ChooseHost(string host) {
        Host = host;
        hostChosen = true;
    }

    public Candidate SelectedHost { get { return Hosts.FirstOrDefault(h => h.Name == Host); } }

    // ---- Patch ------------------------------------------------------------------------------

    /// <summary>What to do when an update would need the patch of this installation and it is gone, or null.</summary>
    public string PatchAdvice { get { return Record != null && IsInstalledPatch(PatchPath) ? Record.SourceAdvice : null; } }

    bool IsInstalledPatch(string path) { return path.Length > 0 && Install.Installed && Same(path, Install.SourcePatch); }

    void AdoptPatch() {
        string chosen;
        if (chosenPatches.TryGetValue(GamePath, out chosen) && !IsInstalledPatch(chosen)) SetPatch(chosen, PatchOrigin.User, "");
        else if (Install.Installed && Install.SourcePatch.Length > 0) SetPatch(Install.SourcePatch, PatchOrigin.Installed, "");
        else if (Patches.Count > 0) SetPatch(Patches[0].Path, PatchOrigin.Detected, Patches[0].Evidence);
        else SetPatch("", PatchOrigin.None, "");
    }

    void SetPatch(string path, PatchOrigin origin, string evidence) {
        patchRevision++;
        PatchText = PatchPath = path;
        PatchOrigin = origin;
        PatchEvidence = evidence ?? "";
        PatchProblem = null;
        checkingPatch = origin == PatchOrigin.User && path.Length > 0;
    }

    /// <summary>The user picked or typed a patch for this game. Without a game there is nothing it could belong to.</summary>
    public bool ChoosePatch(string text) {
        if (GamePath.Length == 0) return false;
        string path = Normalize(text);
        if (path.Length > 0 && Same(path, PatchPath)) {
            PatchText = text;
            if (PatchProblem == null) return false;
            CheckPatchAgain();
            return true;
        }
        bool empty = (text ?? "").Trim().Length == 0;
        SetPatch(path, empty ? PatchOrigin.None : PatchOrigin.User, "");
        PatchText = text ?? "";
        if (path.Length > 0) chosenPatches[GamePath] = path;
        else {
            chosenPatches.Remove(GamePath);
            if (!empty) PatchProblem = L.T("請輸入完整路徑。", "Enter a full path.");
        }
        ChoosePlacementFor(path);
        return true;
    }

    void CheckPatchAgain() {
        patchRevision++;
        checkingPatch = true;
    }

    /// <summary>Patches found near the game, except the one in use.</summary>
    public List<PatchCandidate> OtherPatches { get { return Patches.Where(p => !Same(p.Path, PatchPath)).ToList(); } }

    /// <summary>The path of a patch that still has to be checked, or null.</summary>
    public string PatchToCheck { get { return checkingPatch && PatchPath.Length > 0 && !scanning && found ? PatchPath : null; } }
    public int PatchTicket { get { return patchRevision; } }

    public bool AcceptPatchCheck(int ticket, string problem) {
        if (ticket != patchRevision) return false;
        checkingPatch = false;
        PatchProblem = problem;
        // A refused file is not worth coming back to; the next visit searches again.
        if (problem != null) chosenPatches.Remove(GamePath);
        else chosenPatches[GamePath] = PatchPath;
        return true;
    }

    // ---- Placement --------------------------------------------------------------------------

    /// <summary>The placements that work for the current patch, best first.</summary>
    public List<string> Placements {
        get {
            var options = new List<string> { "root" };
            if (IsBelowRoot(PatchPath)) options.Add("patch");
            options.Add("translation");
            if (Record != null && Record.Placement == "dll") options.Add("dll");
            return options;
        }
    }

    bool IsBelowRoot(string patch) {
        if (patch.Length == 0 || GamePath.Length == 0) return false;
        string folder = Path.GetDirectoryName(patch);
        return folder != null && folder.StartsWith(Root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    void ChoosePlacementFor(string patch) {
        if (placementChosen && Placements.Contains(Placement)) return;
        placementChosen = false;
        Placement = Record != null && Placements.Contains(Record.Placement) ? Record.Placement : IsBelowRoot(patch) ? "patch" : "root";
    }

    public void ChoosePlacement(string placement) {
        Placement = placement;
        placementChosen = true;
    }

    // ---- Font settings ----------------------------------------------------------------------

    /// <summary>Takes over what the game's file says now, also when its menu changed it. Edits that are not written yet stay on top.</summary>
    /// <param name="fromGame">Null when the game has no such file.</param>
    public void SettingsRead(FontPreset fromGame) {
        settingsProblem = null;
        settings = fromGame;
        ShowSettings();
    }

    void ShowSettings() {
        // Changed back, or changed in the game to the same value.
        if (settings != null) edit.Fields &= edit.Difference(settings);
        Preset = edit.Over(settings ?? (draft ?? new FontPreset()).With(FontFields.All));
    }

    public PresetOrigin PresetOrigin {
        get {
            if (edit.Fields != FontFields.None || settings == null && draft != null) return PresetOrigin.User;
            return settings == null ? PresetOrigin.Default : Install.Installed ? PresetOrigin.Game : PresetOrigin.ExistingIni;
        }
    }

    /// <summary>The user changed the settings on screen to these.</summary>
    public void EditPreset(FontPreset preset) {
        FontFields changed = preset.Difference(Preset);
        if (changed == FontFields.None) return;
        edit = preset.With(edit.Fields | changed);
        // Without a file the draft of another game is on screen as well, so it goes on.
        if (settings == null) draft = preset.With(edit.Fields | (draft == null ? FontFields.None : draft.Fields));
        ShowSettings();
        if (settings != null) draft = edit.Fields == FontFields.None ? null : Preset.With(edit.Fields);
    }

    /// <summary>The game has a file of its own, so edits made for another game are only offered.</summary>
    public bool HasOtherDraft { get { return settings != null && draft != null && draft.Over(Preset).Difference(Preset) != FontFields.None; } }

    public void UseDraft() {
        if (draft == null) return;
        edit = draft.Over(edit);
        ShowSettings();
    }

    /// <summary>The settings on screen are now the ones in the game's file.</summary>
    public void PresetWritten() {
        edit = new FontPreset().With(FontFields.None);
        SettingsRead(Preset.With(FontFields.None));
    }

    public string PresetProblem {
        get {
            // Otherwise the settings shown instead of them would replace the ones in the file.
            if (settingsProblem != null) return L.T("暫時讀不到遊戲的 FontHook.ini，讀到之後才能繼續：", "The game's FontHook.ini cannot be read right now; this has to work before you can go on: ") + settingsProblem;
            try { Preset.Validate(); }
            catch (Exception e) { return e.Message; }
            return null;
        }
    }

    // ---- State ------------------------------------------------------------------------------

    public GamePhase Phase {
        get {
            if (GameText.Trim().Length == 0) return GamePhase.Empty;
            if (scanning) return GamePhase.Analyzing;
            if (!found) return GamePhase.NotFound;
            if (Install.Installed) return InstalledPhase;
            if (Analysis == null) return GamePhase.AnalysisFailed;
            if (Hosts.Count == 0) return GamePhase.NoHost;
            if (PatchProblem != null && !checkingPatch) return GamePhase.PatchRejected;
            if (PatchPath.Length == 0) return GamePhase.NeedsPatch;
            if (checkingPatch) return GamePhase.Analyzing;
            return SelectedHost == null ? GamePhase.NeedsHost : GamePhase.Ready;
        }
    }

    GamePhase InstalledPhase {
        get {
            if (Record == null) return GamePhase.RecordUnreadable;
            if (Record.Pending) return GamePhase.Interrupted;
            if (Record.Legacy) return GamePhase.LegacyInstall;
            if (Install.Modified.Count > 0) return GamePhase.Modified;
            if (Record.Missing.Count > 0) return GamePhase.FilesMissing;
            if (Install.HostOutdated) return GamePhase.HostOutdated;
            if (Install.Loaded) return GamePhase.Loaded;
            return Record.LastRun != null ? GamePhase.LoadFailed : GamePhase.Waiting;
        }
    }

    /// <summary>A new installation or an update could start right now.</summary>
    public bool CanInstall {
        get {
            if (scanning || !found || checkingPatch || PatchProblem != null || PatchPath.Length == 0 || SelectedHost == null || PresetProblem != null) return false;
            return !Install.Installed || !NeedsRestore && Phase != GamePhase.RecordUnreadable;
        }
    }

    /// <summary>The present installation cannot be updated; restoring is the only way on.</summary>
    public bool NeedsRestore { get { return Phase == GamePhase.LegacyInstall || Phase == GamePhase.Interrupted || Phase == GamePhase.Modified; } }

    /// <summary>A copy of every choice, so later edits cannot change what the user is asked to confirm.</summary>
    public InstallRequest CreateRequest() {
        if (!CanInstall) throw new InvalidOperationException(L.T("還不能安裝。", "Not ready to install."));
        return new InstallRequest {
            Game = GamePath, Patch = PatchPath, PatchOrigin = PatchOrigin, Host = Host, HostEvidence = SelectedHost.Evidence, Placement = Placement, OriginalMode = OriginalMode,
            Startup = Startup, Preset = Preset.With(Preset.Fields), Record = Record, Lost = Install.Lost.ToList()
        };
    }
}
}

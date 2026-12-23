using System;
using System.Collections.Generic;

namespace WinmmProxyMaker {
/// <summary>When the proxy loads the localization patch.</summary>
enum StartupMode {
    /// <summary>Before the game's entry point, on the main thread, outside the loader lock (default).</summary>
    Entry,
    /// <summary>On a worker thread once process initialization has finished (1.4 default).</summary>
    Deferred,
    /// <summary>Inside DllMain, under the loader lock (1.4 "early" compatibility mode).</summary>
    Early
}

/// <summary>A host DLL the game imports but that cannot be used, with the reason shown to the user.</summary>
sealed class SkippedHost {
    public string Name, Reason;
    public override string ToString() { return Name + " — " + Reason; }
}

/// <summary>A DLL near the game that looks like the localization patch.</summary>
sealed class PatchCandidate {
    public string Path, Evidence;
    public override string ToString() { return Path + " — " + Evidence; }
}

/// <summary>Snapshot of one game's installation, for the GUI and the CLI status command.</summary>
sealed class InstallState {
    public bool Installed, Loaded;
    /// <summary>Human-readable status in the current UI language.</summary>
    public string Reason = "";
    public string Version = "", SourcePatch = "", Marker = "";
    /// <summary>Installed files whose bytes no longer match the install record (full paths). A restore needs force when this is not empty.</summary>
    public List<string> Modified = new List<string>();
    /// <summary>Replaced files whose backup is gone (full paths). A restore needs force and leaves these as they are now.</summary>
    public List<string> Lost = new List<string>();
    /// <summary>The installed proxy was generated for a different build of the system DLL.</summary>
    public bool HostOutdated;
    /// <summary>The installation was interrupted; it has to be restored or installed again.</summary>
    public bool Pending;
    /// <summary>What this installation used, as the CLI names them; empty when unknown (records before 1.5).</summary>
    public string Host = "", Placement = "", Startup = "", Original = "";
}
}
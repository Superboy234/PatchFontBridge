using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WinmmProxyMaker {
static partial class Core {
    /// <summary>
    /// System DLLs that can carry the proxy, in order of preference: small function-only DLLs first,
    /// graphics and cryptography last. Each one passed tests/native/verify-native.ps1 on x86 and x64
    /// (d3d8.dll exists only as x86). winmm.dll is never listed because SimpleFontHook uses it.
    /// </summary>
    public static readonly string[] SupportedHosts = {
        "version.dll", "msacm32.dll", "msimg32.dll", "avrt.dll", "wsock32.dll", "hid.dll", "userenv.dll",
        "powrprof.dll", "wtsapi32.dll", "mpr.dll", "secur32.dll", "dwmapi.dll", "uxtheme.dll", "iphlpapi.dll",
        "winspool.drv", "dbghelp.dll", "msvfw32.dll", "oledlg.dll", "usp10.dll",
        "xinput9_1_0.dll", "xinput1_3.dll", "xinput1_4.dll", "dinput8.dll", "dinput.dll", "dsound.dll",
        "winhttp.dll", "wininet.dll", "mfreadwrite.dll", "mfplat.dll", "dwrite.dll", "dxva2.dll", "ddraw.dll",
        "d3d8.dll", "d3d9.dll", "d3d10.dll", "d3d10_1.dll", "d3d11.dll", "dxgi.dll", "glu32.dll",
        "opengl32.dll", "bcrypt.dll", "crypt32.dll"
    };

    /// <summary>Creates an installation package and returns its folder.</summary>
    public static string Build(Analysis a, Candidate c, string output, StartupMode startup, Action<string> log,
            string placement = "root", string originalMode = "bak", FontPreset preset = null) {
        if (placement != "root" && placement != "dll" && placement != "patch" && placement != "translation")
            throw new Exception(L.T("放置位置必須是 root、dll、patch 或 translation", "The placement must be root, dll, patch or translation"));
        if (originalMode != "bak" && originalMode != "delete")
            throw new Exception(L.T("原檔處理必須是 bak 或 delete", "The original file mode must be bak or delete"));
        if (Hash(a.Game.PathName) != a.GameHash || Hash(a.Patch.PathName) != a.PatchHash)
            throw new Exception(L.T("輸入檔案已變更，請重新分析", "The input files have changed. Analyze the game again."));
        if (IsFontHook(a.Patch.PathName))
            throw new Exception(L.T("你選取的是 SimpleFontHook 本身，請改選漢化 DLL", "The selected file is SimpleFontHook itself. Select the localization DLL instead."));

        string root = Path.GetDirectoryName(a.Game.PathName);
        output = Path.GetFullPath(output);
        if (string.Equals(output.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            throw new Exception(L.T("請選擇遊戲目錄以外的輸出資料夾，建立完成後再按安裝", "Choose an output folder other than the game folder, then install the finished package."));

        var system = new Pe(c.SystemPath);
        string reason = ProxyImage.Unsupported(c.Name, system);
        if (reason != null) throw new Exception(c.Name + L.T("：", ": ") + reason);

        string arch = Arch(a.Game);
        string payload = "translation_patch_" + a.PatchHash.Substring(0, 8) + ".dll";
        string folder = PayloadFolder(placement, root, a.Patch.PathName);
        byte[] proxy = ProxyImage.Create(ProxyImage.Template(a.Game.Machine), system, c.Name, Path.Combine(folder, payload), startup);
        byte[] font = Integration.FontBinary(arch);
        if (new Pe(font, "winmm.dll").Machine != a.Game.Machine)
            throw new Exception(L.T("內建 SimpleFontHook 位元數錯誤", "The bundled SimpleFontHook has the wrong architecture"));

        string dest = Path.Combine(output, "proxy-" + Path.GetFileNameWithoutExtension(c.Name) + "-"
            + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(dest);
        try {
            Directory.CreateDirectory(Path.Combine(dest, folder));
            string payloadPath = Path.Combine(folder, payload);
            File.WriteAllBytes(Path.Combine(dest, "winmm.dll"), font);
            File.WriteAllBytes(Path.Combine(dest, c.Name), proxy);
            File.Copy(a.Patch.PathName, Path.Combine(dest, payloadPath));
            log(L.T("已產生代理：", "Proxy generated: ") + arch + " " + c.Name);

            int slots;
            int exports = system.Exports(out slots).Count;
            var manifest = new XElement("Package",
                new XAttribute("Format", "2"),
                new XAttribute("Game", a.Game.PathName),
                new XAttribute("GameHash", a.GameHash),
                new XAttribute("Architecture", arch),
                new XAttribute("Host", c.Name),
                new XAttribute("Payload", payload),
                new XAttribute("Startup", startup.ToString().ToLowerInvariant()),
                new XAttribute("SystemHash", Hash(c.SystemPath)),
                new XAttribute("Exports", exports),
                new XAttribute("Placement", placement),
                new XAttribute("Folder", folder),
                new XAttribute("Version", AppInfo.Version),
                new XAttribute("PrimaryProxy", c.Name),
                new XAttribute("OriginalMode", originalMode),
                new XAttribute("SourcePatch", a.Patch.PathName),
                new XAttribute("SourcePatchHash", a.PatchHash));

            var files = new List<string> { "winmm.dll", c.Name, payloadPath };
            foreach (var resource in FontResources(a.Patch.PathName, root)) {
                string relative = Path.Combine(folder, resource.Key);
                File.Copy(resource.Value, Path.Combine(dest, relative), true);
                files.Add(relative);
                manifest.Add(new XElement("Resource",
                    new XAttribute("Name", resource.Key), new XAttribute("Source", resource.Value), new XAttribute("Path", relative)));
                log(L.T("保留補丁字型資源：", "Patch font kept: ") + relative);
            }
            foreach (string name in files)
                manifest.Add(new XElement("File", new XAttribute("Path", name), new XAttribute("Hash", Hash(Path.Combine(dest, name)))));
            if (preset != null) manifest.Add(preset.Xml());
            new XDocument(manifest).Save(Path.Combine(dest, "package.xml"));
        } catch {
            try { Directory.Delete(dest, true); } catch (IOException) {} catch (UnauthorizedAccessException) {}
            throw;
        }
        log(L.T("完成：", "Package created: ") + dest);
        return dest;
    }

    /// <summary>Folder for the patch copy, relative to the game folder ("" for the game folder itself).</summary>
    static string PayloadFolder(string placement, string root, string patch) {
        if (placement == "dll") return "dll";
        if (placement == "translation") return "漢化補丁";
        if (placement == "root") return "";
        string folder = Path.GetDirectoryName(patch), prefix = root.TrimEnd('\\') + "\\";
        if (string.Equals(folder.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return "";
        if (!folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new Exception(L.T("原漢化 DLL 不在遊戲目錄內，請選擇遊戲根目錄", "The localization DLL is outside the game folder. Choose the game folder as the location."));
        return folder.Substring(prefix.Length);
    }

    /// <summary>Names of font files embedded in the patch.</summary>
    public static IEnumerable<string> FontNames(byte[] bytes) {
        // UTF-16 names can start at an odd offset, so that encoding is scanned at both alignments.
        string[] texts = {
            Encoding.ASCII.GetString(bytes),
            Encoding.Unicode.GetString(bytes),
            Encoding.Unicode.GetString(bytes, Math.Min(1, bytes.Length), Math.Max(0, bytes.Length - 1))
        };
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string text in texts)
            foreach (Match m in Regex.Matches(text, @"(?i)(?<=\x00)[a-z0-9][a-z0-9_. -]{0,90}\.(?:ttf|otf|ttc)(?=\x00)"))
                found.Add(m.Value);
        return found;
    }

    public static Exception MissingFont(string name) {
        return new Exception(L.T("補丁引用的字型資源不存在：" + name + "；請先將原補丁需要的字型放回遊戲目錄",
            "The patch uses a font file that is missing: " + name + ". Put the patch's fonts back into the game folder first."));
    }

    /// <summary>The fonts the patch names, with the place each one was found.</summary>
    public static Dictionary<string, string> FontResources(string patch, string gameRoot) {
        var resources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in FontNames(File.ReadAllBytes(patch))) {
            string[] places = { Path.Combine(Path.GetDirectoryName(patch), name), Path.Combine(gameRoot, name) };
            string source = places.FirstOrDefault(File.Exists);
            if (source == null) throw MissingFont(name);
            resources[name] = source;
        }
        return resources;
    }
}
}

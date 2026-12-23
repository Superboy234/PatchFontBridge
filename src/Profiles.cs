using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace WinmmProxyMaker {
/// <summary>
/// FontHook.ini as SimpleFontHook sees it: UTF-8, sections ignored, last duplicate wins. UTF-16 is converted;
/// lines in an unknown ANSI code page cannot be decoded reliably, so they are carried over byte for byte.
/// </summary>
sealed class IniText {
    // Latin-1 maps every byte to one character and back, so a string can hold undecoded lines.
    static readonly Encoding bytesAsText = Encoding.GetEncoding(28591);
    readonly List<string> lines;
    readonly string newline;

    public IniText(byte[] ini) {
        string text = ini == null ? "[FontHook]\r\nEnableFontHook=1\r\n" : bytesAsText.GetString(ToUtf8(ini));
        newline = text.Contains("\n") && !text.Contains("\r\n") ? "\n" : "\r\n";
        lines = Regex.Split(text, "\r\n|\n|\r").ToList();
        while (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
    }

    static byte[] ToUtf8(byte[] b) {
        if (b.Length >= 3 && b[0] == 0xef && b[1] == 0xbb && b[2] == 0xbf) return b.Skip(3).ToArray();
        Encoding wide = null;
        int skip = 0;
        if (b.Length >= 2 && b[0] == 0xff && b[1] == 0xfe) { wide = Encoding.Unicode; skip = 2; }
        else if (b.Length >= 2 && b[0] == 0xfe && b[1] == 0xff) { wide = Encoding.BigEndianUnicode; skip = 2; }
        else if (b.Length >= 4 && b[0] != 0 && b[1] == 0 && b[2] != 0 && b[3] == 0) wide = Encoding.Unicode;
        else if (b.Length >= 4 && b[0] == 0 && b[1] != 0 && b[2] == 0 && b[3] != 0) wide = Encoding.BigEndianUnicode;
        return wide == null ? b : Encoding.UTF8.GetBytes(wide.GetString(b, skip, b.Length - skip));
    }

    static string KeyOf(string line) {
        string text = line.Trim();
        int equals = text.IndexOf('=');
        return equals <= 0 || text[0] == ';' || text[0] == '#' || text[0] == '[' ? null : text.Substring(0, equals).Trim();
    }

    /// <summary>The value, or null when it is absent or not valid UTF-8.</summary>
    public string Get(string key) {
        string line = lines.LastOrDefault(l => key.Equals(KeyOf(l), StringComparison.OrdinalIgnoreCase));
        if (line == null) return null;
        try { return new UTF8Encoding(false, true).GetString(bytesAsText.GetBytes(line.Substring(line.IndexOf('=') + 1))).Trim(); }
        catch (DecoderFallbackException) { return null; }
    }

    public void Set(string key, string value) {
        string line = bytesAsText.GetString(Encoding.UTF8.GetBytes(key + "=" + value));
        bool found = false;
        for (int i = 0; i < lines.Count; i++) {
            if (!key.Equals(KeyOf(lines[i]), StringComparison.OrdinalIgnoreCase)) continue;
            lines[i] = line;
            found = true;
        }
        if (!found) lines.Insert(EndOfSection(), line);
    }

    int EndOfSection() {
        int end = lines.FindIndex(l => l.Trim().Equals("[FontHook]", StringComparison.OrdinalIgnoreCase)) + 1;
        if (end == 0) {
            if (lines.Count > 0) lines.Add("");
            lines.Add("[FontHook]");
            return lines.Count;
        }
        for (int i = end; i < lines.Count && !lines[i].TrimStart().StartsWith("[", StringComparison.Ordinal); i++)
            if (lines[i].Trim().Length > 0) end = i + 1;
        return end;
    }

    public byte[] Bytes() { return bytesAsText.GetBytes(string.Join(newline, lines) + newline); }
}

sealed class FontPreset {
    public string Face = "Microsoft YaHei";
    public int Height = 100, Width = 100, Spacing = 0, Charset = -1, Vk = 121, Modifiers = 3;
    public bool Bold = false, OverrideFont = false;

    public void Validate() {
        if (Face.Length > 31 || Face.Contains("\n") || Face.Contains("\r"))
            throw new Exception(L.T("字型名稱最多 31 個字元。", "A font name has at most 31 characters."));
        if (Height < 50 || Height > 200 || Width < 50 || Width > 200 || Spacing < -10 || Spacing > 30 || Vk < 1 || Vk > 255 || (Modifiers & ~15) != 0)
            throw new Exception(L.T("字型或快捷鍵設定超出支援範圍。", "A font or hotkey setting is out of range."));
        if (Charset != -1 && Charset != 1 && Charset != 128 && Charset != 134 && Charset != 136)
            throw new Exception(L.T("不支援的字集設定。", "Unsupported character set."));
    }

    public XElement Xml() {
        Validate();
        return new XElement("FontPreset", new XAttribute("OverrideFont", OverrideFont), new XAttribute("Face", Face), new XAttribute("Height", Height),
            new XAttribute("Width", Width), new XAttribute("Spacing", Spacing), new XAttribute("Charset", Charset), new XAttribute("Bold", Bold),
            new XAttribute("Vk", Vk), new XAttribute("Modifiers", Modifiers));
    }

    public static FontPreset Read(XElement x) {
        var p = new FontPreset();
        if (x == null) return p;
        try {
            p.OverrideFont = (bool?)x.Attribute("OverrideFont") ?? p.OverrideFont;
            p.Face = (string)x.Attribute("Face") ?? p.Face;
            p.Height = (int?)x.Attribute("Height") ?? p.Height;
            p.Width = (int?)x.Attribute("Width") ?? p.Width;
            p.Spacing = (int?)x.Attribute("Spacing") ?? p.Spacing;
            p.Charset = (int?)x.Attribute("Charset") ?? p.Charset;
            p.Bold = (bool?)x.Attribute("Bold") ?? p.Bold;
            p.Vk = (int?)x.Attribute("Vk") ?? p.Vk;
            p.Modifiers = (int?)x.Attribute("Modifiers") ?? p.Modifiers;
        } catch (FormatException e) { throw new Exception(L.T("字型設定檔內容無效：", "The preset file is invalid: ") + e.Message, e); }
        p.Validate();
        return p;
    }

    public static FontPreset FromIni(string file) {
        var p = new FontPreset();
        if (!File.Exists(file)) return p;
        var ini = new IniText(FileOps.Read(file));
        Func<string, int, int> number = (key, fallback) => { int value; return int.TryParse(ini.Get(key), out value) ? value : fallback; };
        p.Face = ini.Get("FontNameW") ?? p.Face;
        if (number("EnableFontHeightScale", 0) != 0) p.Height = number("FontHeightScale1000", 1000) / 10;
        if (number("EnableFontWidthScale", 0) != 0) p.Width = number("FontWidthScale1000", 1000) / 10;
        if (number("EnableFontCharSpacing", 0) != 0) p.Spacing = number("FontCharSpacing", 0);
        if (number("EnableCharsetReplace", 0) != 0) p.Charset = number("ForcedCharset", -1);
        p.Bold = number("EnableFontWeight", 0) != 0 && number("FontWeight", 400) >= 600;
        p.Vk = number("PickerHotkeyVK", p.Vk);
        p.Modifiers = number("PickerHotkeyModifiers", p.Modifiers);
        try { p.Validate(); } catch (Exception) { return new FontPreset(); }
        return p;
    }

    public byte[] Apply(byte[] previous) {
        Validate();
        var ini = new IniText(Integration.Configure(previous));
        ini.Set("PickerHotkeyVK", Vk.ToString());
        ini.Set("PickerHotkeyModifiers", Modifiers.ToString());
        if (!OverrideFont) return ini.Bytes();
        ini.Set("EnableFontHook", "1");
        ini.Set("EnableFaceNameReplace", Face.Length == 0 ? "0" : "1");
        ini.Set("FontNameW", Face);
        ini.Set("FontNameA", Face);
        ini.Set("EnableFontHeightScale", Height == 100 ? "0" : "1");
        ini.Set("FontHeightScale1000", (Height * 10).ToString());
        ini.Set("EnableFontWidthScale", Width == 100 ? "0" : "1");
        ini.Set("FontWidthScale1000", (Width * 10).ToString());
        ini.Set("EnableFontCharSpacing", Spacing == 0 ? "0" : "1");
        ini.Set("FontCharSpacing", Spacing.ToString());
        ini.Set("EnableFontWeight", Bold ? "1" : "0");
        ini.Set("FontWeight", Bold ? "700" : "400");
        ini.Set("EnableCharsetReplace", Charset < 0 ? "0" : "1");
        if (Charset >= 0) ini.Set("ForcedCharset", Charset.ToString());
        return ini.Bytes();
    }

    public string HotkeyText() {
        return ((Modifiers & 2) != 0 ? "Ctrl+" : "") + ((Modifiers & 1) != 0 ? "Alt+" : "") + ((Modifiers & 4) != 0 ? "Shift+" : "")
            + ((Modifiers & 8) != 0 ? "Win+" : "") + (System.Windows.Forms.Keys)Vk;
    }
}

/// <summary>Kept next to the program, or in the user profile when that folder is read-only.</summary>
sealed class Preferences {
    const int MaxGames = 50;
    public bool Dark = true, Mini = false, Maximized = false;
    /// <summary>"zh", "en", or empty to follow Windows.</summary>
    public string Language = "";
    /// <summary>Position in screen pixels, size in 96 DPI pixels; empty when never saved.</summary>
    public Rectangle Window;
    /// <summary>Most recent first; use <see cref="Remember"/> to add.</summary>
    public List<string> Games = new List<string>();

    static IEnumerable<string> Locations() {
        yield return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".WinmmProxyMaker", "preferences.xml");
        string local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrEmpty(local)) local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Path.Combine(local, "PatchFontBridge", "preferences.xml");
    }

    public static Preferences Load() {
        // The most recently written one: the other is left from when the folder was, or was not, writable.
        foreach (string file in Locations().Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc)) {
            try {
                var x = XDocument.Load(new MemoryStream(File.ReadAllBytes(file))).Root;
                var p = new Preferences {
                    Dark = (bool?)x.Attribute("Dark") ?? true, Mini = (bool?)x.Attribute("Mini") ?? false, Maximized = (bool?)x.Attribute("Maximized") ?? false,
                    Language = (string)x.Attribute("Language") ?? "",
                    Window = new Rectangle((int?)x.Attribute("WindowX") ?? 0, (int?)x.Attribute("WindowY") ?? 0, (int?)x.Attribute("WindowWidth") ?? 0, (int?)x.Attribute("WindowHeight") ?? 0)
                };
                p.Games = Trimmed(x.Elements("Game").Select(e => e.Value));
                return p;
            } catch (XmlException) { } catch (FormatException) { } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return new Preferences();
    }

    static List<string> Trimmed(IEnumerable<string> games) { return games.Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxGames).ToList(); }

    public void Remember(string game) { Games = Trimmed(new[] { Path.GetFullPath(game) }.Concat(Games)); }

    /// <summary>False when neither location is writable.</summary>
    public bool Save() {
        var document = new XDocument(new XElement("Preferences", new XAttribute("Dark", Dark), new XAttribute("Mini", Mini), new XAttribute("Maximized", Maximized),
            new XAttribute("Language", Language), new XAttribute("WindowX", Window.X), new XAttribute("WindowY", Window.Y),
            new XAttribute("WindowWidth", Window.Width), new XAttribute("WindowHeight", Window.Height), Trimmed(Games).Select(g => new XElement("Game", g))));
        foreach (string file in Locations()) {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                document.Save(file);
                return true;
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return false;
    }
}
}

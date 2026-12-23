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
/// FontHook.ini as SimpleFontHook sees it (DecodeIniText and ParseIni in its utils.cpp): sections ignored, last duplicate wins.
/// A file that is not UTF-8 is converted as a whole, because one line that is not would make SimpleFontHook read all of them differently.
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
        if (wide == null) {
            try { new UTF8Encoding(false, true).GetCharCount(b); return b; }
            catch (DecoderFallbackException) { wide = Encoding.GetEncoding(0); } // the system code page
        }
        return Encoding.UTF8.GetBytes(wide.GetString(b, skip, b.Length - skip));
    }

    static string KeyOf(string line) {
        string text = line.Trim();
        int equals = text.IndexOf('=');
        return equals <= 0 || text[0] == ';' || text[0] == '#' || text[0] == '[' ? null : text.Substring(0, equals).Trim();
    }

    /// <summary>The value, or null when it is absent or not valid UTF-8.</summary>
    public string Get(string key) {
        string line = lines.LastOrDefault(l => key == KeyOf(l));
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
    /// <summary>What the menu in the game allows.</summary>
    public const int MinSpacing = -20, MaxSpacing = 60;
    const int MaxFace = 31;
    /// <summary>Everything that makes SimpleFontHook change the font.</summary>
    static readonly string[] switches = { "EnableFaceNameReplace", "EnableCharsetReplace", "EnableFontHeightScale", "EnableFontWidthScale",
        "EnableFontCharSpacing", "EnableFontVerticalMetrics", "EnableFontLineSpacing", "EnableFontWeight" };

    /// <summary>Empty when only size and style change.</summary>
    public string Face = "Microsoft YaHei";
    public int Height = 100, Width = 100, Spacing = 0, Charset = -1, Vk = 121, Modifiers = 3;
    public bool Bold = false, OverrideFont = false;

    public void Validate() {
        if (Face.Length > MaxFace || Face.Contains("\n") || Face.Contains("\r"))
            throw new Exception(L.T("字型名稱最多 31 個字元。", "A font name has at most 31 characters."));
        if (Height < 50 || Height > 200 || Width < 50 || Width > 200 || Spacing < MinSpacing || Spacing > MaxSpacing || Vk < 1 || Vk > 255 || (Modifiers & ~15) != 0)
            throw new Exception(L.T("字型或快捷鍵設定超出支援範圍。", "A font or hotkey setting is out of range."));
        if (Charset < -1 || Charset > 255)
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

    static int Number(IniText ini, string key, int fallback) {
        string value = ini.Get(key);
        if (value == null) return fallback;
        // Like atoi: "1 ; comment" is 1, and text is 0.
        Match number = Regex.Match(value, "^[+-]?[0-9]+");
        return number.Success ? (int)Math.Max(int.MinValue, Math.Min(double.Parse(number.Value, System.Globalization.CultureInfo.InvariantCulture), int.MaxValue)) : 0;
    }

    static bool IsOn(IniText ini, string key) { return Number(ini, key, 0) != 0; }

    static int Between(int least, int value, int most) { return Math.Max(least, Math.Min(value, most)); }

    static int Percent(IniText ini, string key) { return Between(50, (Number(ini, key, 1000) + 5) / 10, 200); }

    public static FontPreset FromIni(string file) { return File.Exists(file) ? Parse(new IniText(FileOps.Read(file))) : new FontPreset(); }

    /// <summary>What SimpleFontHook makes of this file. A value outside the range of a preset becomes the nearest one inside.</summary>
    public static FontPreset Parse(IniText ini) {
        const int Insert = 45, DefaultCharset = 1; // used by SimpleFontHook when the file names none
        var p = new FontPreset();
        string face = ini.Get("FontNameW");
        // An empty font name switches everything off.
        p.OverrideFont = IsOn(ini, "EnableFontHook") && face != "" && switches.Any(s => IsOn(ini, s));
        if (p.OverrideFont && !IsOn(ini, "EnableFaceNameReplace")) p.Face = "";
        else if (!string.IsNullOrEmpty(face)) p.Face = face.Length > MaxFace ? face.Substring(0, MaxFace) : face;
        if (IsOn(ini, "EnableFontHeightScale")) p.Height = Percent(ini, "FontHeightScale1000");
        if (IsOn(ini, "EnableFontWidthScale")) p.Width = Percent(ini, "FontWidthScale1000");
        if (IsOn(ini, "EnableFontCharSpacing")) p.Spacing = Between(MinSpacing, Number(ini, "FontCharSpacing", 0), MaxSpacing);
        if (IsOn(ini, "EnableCharsetReplace")) p.Charset = Number(ini, "ForcedCharset", DefaultCharset) & 255;
        p.Bold = IsOn(ini, "EnableFontWeight") && Number(ini, "FontWeight", 400) >= 600;
        int vk = Number(ini, "PickerHotkeyVK", Insert);
        p.Vk = vk < 1 || vk > 255 ? Insert : vk;
        p.Modifiers = Number(ini, "PickerHotkeyModifiers", 0) & 15;
        return p;
    }

    /// <summary>Writes the preset into a FontHook.ini. A value that already means the same is left alone: the file can say more, such as weight 500.</summary>
    public byte[] Apply(byte[] previous) {
        Validate();
        var ini = new IniText(Integration.Configure(previous));
        ini.Set("PickerHotkeyVK", Vk.ToString());
        ini.Set("PickerHotkeyModifiers", Modifiers.ToString());
        if (!OverrideFont) {
            // For some engines EnableFontHook and a font name are enough, so the other switches alone do not turn it off.
            ini.Set("EnableFontHook", "0");
            foreach (string key in switches.Where(s => IsOn(ini, s))) ini.Set(key, "0");
            return ini.Bytes();
        }
        FontPreset now = Parse(ini);
        ini.Set("EnableFontHook", "1");
        bool replaced = IsOn(ini, "EnableFaceNameReplace");
        if (Face.Length == 0) {
            if (replaced) ini.Set("EnableFaceNameReplace", "0");
            if (ini.Get("FontNameW") == "") ini.Set("FontNameW", new FontPreset().Face); // not used, but an empty one switches everything off
        } else if (!replaced || Face != ini.Get("FontNameW")) {
            ini.Set("EnableFaceNameReplace", "1");
            ini.Set("FontNameW", Face);
            ini.Set("FontNameA", Face);
        }
        if (Height != now.Height) Put(ini, "EnableFontHeightScale", Height != 100, "FontHeightScale1000", Height * 10);
        if (Width != now.Width) Put(ini, "EnableFontWidthScale", Width != 100, "FontWidthScale1000", Width * 10);
        if (Spacing != now.Spacing) Put(ini, "EnableFontCharSpacing", Spacing != 0, "FontCharSpacing", Spacing);
        if (Bold != now.Bold) Put(ini, "EnableFontWeight", Bold, "FontWeight", Bold ? 700 : 400);
        if (Charset != now.Charset) Put(ini, "EnableCharsetReplace", Charset >= 0, "ForcedCharset", Charset < 0 ? 1 : Charset);
        return ini.Bytes();
    }

    static void Put(IniText ini, string enable, bool on, string key, int value) {
        ini.Set(enable, on ? "1" : "0");
        ini.Set(key, value.ToString());
    }

    public static string CharsetName(int charset) {
        switch (charset) {
            case -1: return L.T("保留遊戲原本的字集", "Keep the game's own");
            case 128: return L.T("日文（Shift-JIS）", "Japanese (Shift-JIS)");
            case 129: return L.T("韓文（EUC-KR）", "Korean (EUC-KR)");
            case 134: return L.T("簡體中文（GB2312）", "Simplified Chinese (GB2312)");
            case 136: return L.T("繁體中文（Big5）", "Traditional Chinese (Big5)");
            default: return L.T("其他（編號 " + charset + "）", "Other (number " + charset + ")");
        }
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
    /// <summary>Most recent first. Change it with <see cref="Remember"/> and <see cref="Forget"/>; <see cref="Save"/> merges only those.</summary>
    public List<string> Games = new List<string>();
    /// <summary>Changes since the last save.</summary>
    readonly List<string> remembered = new List<string>(), forgotten = new List<string>();

    static IEnumerable<string> Locations() {
        yield return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".WinmmProxyMaker", "preferences.xml");
        string local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrEmpty(local)) local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Path.Combine(local, "PatchFontBridge", "preferences.xml");
    }

    /// <summary>The most recently written one first: the other is left from when the folder was, or was not, writable.</summary>
    static IEnumerable<XElement> Saved() {
        return Locations().Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).Select(ReadRoot).Where(x => x != null);
    }

    static XElement ReadRoot(string file) {
        try { return XDocument.Load(new MemoryStream(File.ReadAllBytes(file))).Root; }
        catch (XmlException) { return null; } catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
    }

    static List<string> GamesIn(XElement x) { return Trimmed(x.Elements("Game").Select(e => e.Value)); }

    public static Preferences Load() {
        foreach (XElement x in Saved()) {
            try {
                return new Preferences {
                    Dark = (bool?)x.Attribute("Dark") ?? true, Mini = (bool?)x.Attribute("Mini") ?? false, Maximized = (bool?)x.Attribute("Maximized") ?? false,
                    Language = (string)x.Attribute("Language") ?? "",
                    Window = new Rectangle((int?)x.Attribute("WindowX") ?? 0, (int?)x.Attribute("WindowY") ?? 0, (int?)x.Attribute("WindowWidth") ?? 0, (int?)x.Attribute("WindowHeight") ?? 0),
                    Games = GamesIn(x)
                };
            } catch (FormatException) { }
        }
        return new Preferences();
    }

    static List<string> Trimmed(IEnumerable<string> games) { return games.Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxGames).ToList(); }

    static void Drop(List<string> games, string game) { games.RemoveAll(g => g.Equals(game, StringComparison.OrdinalIgnoreCase)); }

    public void Remember(string game) {
        game = Path.GetFullPath(game);
        Drop(forgotten, game);
        Drop(remembered, game);
        remembered.Insert(0, game);
        Games = Changed(Games);
    }

    public void Forget(string game) {
        Drop(remembered, game);
        forgotten.Add(game);
        Games = Changed(Games);
    }

    List<string> Changed(IEnumerable<string> games) {
        return Trimmed(remembered.Concat(games.Where(g => !forgotten.Contains(g, StringComparer.OrdinalIgnoreCase))));
    }

    /// <summary>False when neither location is writable.</summary>
    public bool Save() {
        // Another window or the command line may have saved since this copy was read, so only the changes made here go on top.
        XElement saved = Saved().FirstOrDefault();
        if (saved != null) Games = Changed(GamesIn(saved));
        var document = new XDocument(new XElement("Preferences", new XAttribute("Dark", Dark), new XAttribute("Mini", Mini), new XAttribute("Maximized", Maximized),
            new XAttribute("Language", Language), new XAttribute("WindowX", Window.X), new XAttribute("WindowY", Window.Y),
            new XAttribute("WindowWidth", Window.Width), new XAttribute("WindowHeight", Window.Height), Trimmed(Games).Select(g => new XElement("Game", g))));
        foreach (string file in Locations()) {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                document.Save(file);
                remembered.Clear();
                forgotten.Clear();
                return true;
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return false;
    }
}
}

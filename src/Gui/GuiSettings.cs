using System;
using System.Drawing;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace WinmmProxyMaker {
/// <summary>
/// Language and window placement. Stand-in until Preferences stores them: move the three fields there,
/// then delete this file; only MainForm uses it.
/// </summary>
sealed class GuiSettings {
    /// <summary>"" follows Windows, otherwise "zh" or "en".</summary>
    public string Language = "";
    /// <summary>Position in screen pixels, size in 96 DPI pixels; empty when never saved.</summary>
    public Rectangle Window;
    public bool Maximized;

    static string FileName { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".WinmmProxyMaker", "window.xml"); } }

    public static GuiSettings Load() {
        var settings = new GuiSettings();
        try {
            if (!File.Exists(FileName)) return settings;
            XElement x = XDocument.Load(FileName).Root;
            string language = (string)x.Attribute("Language");
            if (language == "zh" || language == "en") settings.Language = language;
            settings.Window = new Rectangle((int?)x.Attribute("X") ?? 0, (int?)x.Attribute("Y") ?? 0, (int?)x.Attribute("Width") ?? 0, (int?)x.Attribute("Height") ?? 0);
            settings.Maximized = (bool?)x.Attribute("Maximized") ?? false;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (XmlException) { }
        catch (FormatException) { }
        return settings;
    }

    public void Save() {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            new XDocument(new XElement("Window", new XAttribute("Language", Language), new XAttribute("X", Window.X), new XAttribute("Y", Window.Y),
                new XAttribute("Width", Window.Width), new XAttribute("Height", Window.Height), new XAttribute("Maximized", Maximized))).Save(FileName);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
}

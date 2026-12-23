using System;
using System.Drawing;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>What a message means; decides its colour and icon.</summary>
enum Tone { Neutral, Info, Success, Warning, Error }

/// <summary>Every colour the interface uses. High Contrast maps all of them to system colours.</summary>
sealed class Theme {
    public bool Dark, HighContrast;
    public Color Window, Sidebar, Surface, Input, Raised, RaisedHover, Border, FieldBorder, Selected;
    public Color Text, Muted, Disabled, Link;
    public Color Accent, AccentHover, OnAccent;
    public Color Info, Success, Warning, Error;

    public static Theme Create(bool dark, bool highContrast) {
        return highContrast ? SystemColorTheme() : dark ? DarkTheme() : LightTheme();
    }

    static Theme DarkTheme() {
        return new Theme {
            Dark = true,
            Window = Color.FromArgb(15, 22, 34), Sidebar = Color.FromArgb(11, 16, 26), Surface = Color.FromArgb(24, 34, 49),
            Input = Color.FromArgb(14, 21, 33), Raised = Color.FromArgb(37, 50, 70), RaisedHover = Color.FromArgb(48, 63, 87),
            Border = Color.FromArgb(44, 57, 78), FieldBorder = Color.FromArgb(96, 114, 144), Selected = Color.FromArgb(38, 45, 92),
            Text = Color.FromArgb(226, 234, 248), Muted = Color.FromArgb(158, 175, 201), Disabled = Color.FromArgb(118, 132, 155),
            Link = Color.FromArgb(158, 172, 255),
            Accent = Color.FromArgb(86, 92, 230), AccentHover = Color.FromArgb(102, 107, 240), OnAccent = Color.White,
            Info = Color.FromArgb(125, 176, 250), Success = Color.FromArgb(84, 205, 150), Warning = Color.FromArgb(243, 191, 98), Error = Color.FromArgb(255, 138, 138)
        };
    }

    static Theme LightTheme() {
        return new Theme {
            Window = Color.FromArgb(242, 246, 252), Sidebar = Color.FromArgb(231, 237, 248), Surface = Color.White,
            Input = Color.White, Raised = Color.FromArgb(235, 240, 250), RaisedHover = Color.FromArgb(223, 230, 245),
            Border = Color.FromArgb(211, 221, 237), FieldBorder = Color.FromArgb(130, 144, 170), Selected = Color.FromArgb(214, 219, 251),
            Text = Color.FromArgb(30, 43, 66), Muted = Color.FromArgb(82, 97, 123), Disabled = Color.FromArgb(118, 131, 154),
            Link = Color.FromArgb(68, 74, 205),
            Accent = Color.FromArgb(86, 92, 230), AccentHover = Color.FromArgb(70, 76, 212), OnAccent = Color.White,
            Info = Color.FromArgb(28, 96, 190), Success = Color.FromArgb(14, 118, 78), Warning = Color.FromArgb(143, 88, 0), Error = Color.FromArgb(188, 36, 50)
        };
    }

    static Theme SystemColorTheme() {
        Color back = SystemColors.Window, text = SystemColors.WindowText;
        return new Theme {
            HighContrast = true, Dark = back.GetBrightness() < 0.5f,
            Window = back, Sidebar = back, Surface = back, Input = back, Raised = back, RaisedHover = back,
            Border = text, FieldBorder = text, Selected = SystemColors.Highlight,
            Text = text, Muted = text, Disabled = SystemColors.GrayText, Link = SystemColors.HotTrack,
            Accent = SystemColors.Highlight, AccentHover = SystemColors.Highlight, OnAccent = SystemColors.HighlightText,
            Info = text, Success = text, Warning = text, Error = text
        };
    }

    public Color Of(Tone tone) {
        switch (tone) {
            case Tone.Info: return Info;
            case Tone.Success: return Success;
            case Tone.Warning: return Warning;
            case Tone.Error: return Error;
            default: return Muted;
        }
    }

    /// <summary>Text colour on the selection background.</summary>
    public Color OnSelected { get { return HighContrast ? SystemColors.HighlightText : Text; } }
}

/// <summary>
/// Theme, scale and fonts of one build of the window. Sizes in the code are 96 DPI pixels passed through S().
/// A new DPI, language or theme gets a new context and a rebuilt window, so nothing has to be rescaled in place.
/// </summary>
sealed class UiContext : IDisposable {
    // Spacing scale: 4, 8, 12, 16, 24.
    public readonly Theme Theme;
    public readonly int Dpi;
    public readonly Font Title, Heading, Body, BodyBold, Small, Mono;
    public readonly ToolTip Tips = new ToolTip();
    /// <summary>Nothing is laid out while controls are being created or filled; one layout follows afterwards.</summary>
    public bool Frozen;
    readonly Bitmap surface = new Bitmap(1, 1);
    readonly Graphics measuring;

    public UiContext(Theme theme, int dpi) {
        Theme = theme;
        Dpi = dpi;
        measuring = Graphics.FromImage(surface);
        string family = L.English ? "Segoe UI" : "Microsoft JhengHei UI";
        Title = Make(family, 21, FontStyle.Bold);
        Heading = Make(family, 16, FontStyle.Bold);
        Body = Make(family, 14, FontStyle.Regular);
        BodyBold = Make(family, 14, FontStyle.Bold);
        Small = Make(family, 13, FontStyle.Regular);
        Mono = Make("Consolas", 13, FontStyle.Regular);
        Tips.AutoPopDelay = 20000;
    }

    Font Make(string family, int pixels, FontStyle style) {
        // Slightly under the whole pixel: TextRenderer rounds font heights up.
        return new Font(family, S(pixels) - 0.01f, style, GraphicsUnit.Pixel);
    }

    /// <summary>
    /// Text size as it will be painted. TextRenderer only honours NoPadding with a device context;
    /// without one it adds about half a character and wraps too early.
    /// </summary>
    public Size Measure(string text, Font font, int width, TextFormatFlags flags) {
        return TextRenderer.MeasureText(measuring, text, font, new Size(width, int.MaxValue), flags | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    public Size Measure(string text, Font font) { return Measure(text, font, int.MaxValue, TextFormatFlags.SingleLine); }

    public int S(int pixels) { return (int)Math.Round(pixels * Dpi / 96.0); }

    public void Dispose() {
        Tips.Dispose();
        measuring.Dispose();
        surface.Dispose();
        foreach (Font font in new[] { Title, Heading, Body, BodyBold, Small, Mono }) font.Dispose();
    }
}
}

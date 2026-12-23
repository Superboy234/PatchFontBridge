using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace WinmmProxyMaker {
static class GuiBootstrap {
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    public static void EnableDpi() {
        const int PerMonitorV2 = -4;
        try { if (!SetProcessDpiAwarenessContext(new IntPtr(PerMonitorV2))) SetProcessDPIAware(); }
        catch (EntryPointNotFoundException) { SetProcessDPIAware(); }
    }
}

/// <summary>Win32 calls the interface needs beyond Windows Forms.</summary>
static class Native {
    public const int WM_SETREDRAW = 0x000B, WM_SETFONT = 0x0030, WM_DPICHANGED = 0x02E0;

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect {
        public int Left, Top, Right, Bottom;
        public Rectangle ToRectangle() { return Rectangle.FromLTRB(Left, Top, Right, Bottom); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ComboBoxInfo {
        public int Size;
        public Rect Item, Button;
        public int ButtonState;
        public IntPtr Combo, Edit, List;
    }

    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetComboBoxInfo(IntPtr combo, ref ComboBoxInfo info);
    [DllImport("user32.dll")] static extern bool MoveWindow(IntPtr window, int x, int y, int width, int height, bool repaint);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string application, string classes);

    /// <summary>DPI of the monitor the window is on, or 0 when Windows cannot tell.</summary>
    public static int DpiOf(IntPtr window) {
        try { return (int)GetDpiForWindow(window); }
        catch (EntryPointNotFoundException) { return 0; }
    }

    public static void DarkTitleBar(IntPtr window, bool dark) {
        const int DarkMode = 20, DarkModeBefore20H1 = 19;
        int value = dark ? 1 : 0;
        try {
            if (DwmSetWindowAttribute(window, DarkMode, ref value, 4) != 0)
                DwmSetWindowAttribute(window, DarkModeBefore20H1, ref value, 4);
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    /// <summary>Asks Windows for scroll bars that match the theme; ignored where unsupported.</summary>
    public static void DarkScrollBars(IntPtr window, bool dark) {
        try { SetWindowTheme(window, dark ? "DarkMode_Explorer" : "Explorer", null); }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    public static void ComboParts(IntPtr combo, out IntPtr edit, out IntPtr list) {
        var info = new ComboBoxInfo();
        info.Size = Marshal.SizeOf(typeof(ComboBoxInfo));
        bool known = GetComboBoxInfo(combo, ref info);
        edit = known && info.Edit != combo ? info.Edit : IntPtr.Zero;
        list = known ? info.List : IntPtr.Zero;
    }

    public static void Place(IntPtr window, Rectangle bounds, bool visible) {
        const int Hide = 0, ShowWithoutActivating = 8;
        MoveWindow(window, bounds.X, bounds.Y, bounds.Width, bounds.Height, true);
        ShowWindow(window, visible ? ShowWithoutActivating : Hide);
    }

    // GDI text, used by the font preview because SimpleFontHook works on GDI fonts.
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut,
        uint charset, uint outPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string face);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr handle);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr handle);
    [DllImport("gdi32.dll")] public static extern int SetTextCharacterExtra(IntPtr dc, int extra);
    [DllImport("gdi32.dll")] public static extern int SetBkMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] public static extern int SetTextColor(IntPtr dc, int color);
    [DllImport("gdi32.dll")] public static extern int SetBkColor(IntPtr dc, int color);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateSolidBrush(int color);
    [DllImport("gdi32.dll")] public static extern int IntersectClipRect(IntPtr dc, int left, int top, int right, int bottom);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] public static extern bool TextOutW(IntPtr dc, int x, int y, string text, int length);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool GetTextExtentPoint32W(IntPtr dc, string text, int length, out Size size);

    public static IntPtr CreateTextFont(string face, int height, int width, bool bold, int charset) {
        const uint DefaultCharset = 1, ClearTypeQuality = 5;
        return CreateFontW(-height, width, 0, 0, bold ? 700 : 400, 0, 0, 0, charset < 0 ? DefaultCharset : (uint)charset, 0, 0, ClearTypeQuality, 0, face);
    }

    public static Size TextExtent(IntPtr dc, string text) {
        Size size;
        return GetTextExtentPoint32W(dc, text, text.Length, out size) ? size : Size.Empty;
    }
}
}

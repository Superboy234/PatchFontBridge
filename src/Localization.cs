using System;
using System.Globalization;

namespace WinmmProxyMaker {
/// <summary>Two-language UI text. Call sites keep both strings side by side: L.T("中文", "English").</summary>
static class L {
    public static bool English = Detect();

    static bool Detect() {
        string forced = Environment.GetEnvironmentVariable("PFB_LANG");
        if (!string.IsNullOrEmpty(forced)) return forced.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh";
    }

    public static string T(string zh, string en) { return English ? en : zh; }
}
}
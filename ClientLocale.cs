using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal static class ClientLocale
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetUserDefaultLocaleName(StringBuilder name, int capacity);

    internal static void Apply(ProcessStartInfo info)
    {
        // Use the Windows regional format, independent of Playnite's UI language.
        // Aurelia skips C, POSIX and C.UTF-8, then tries LANG last.
        var lang = (info.EnvironmentVariables["LANG"] ?? "").Split('.', '@')[0].Trim();
        if (lang.Length > 0 && !lang.Equals("C", System.StringComparison.OrdinalIgnoreCase)
            && !lang.Equals("POSIX", System.StringComparison.OrdinalIgnoreCase)) return;
        var locale = new StringBuilder(85);
        if (GetUserDefaultLocaleName(locale, locale.Capacity) > 1)
            info.EnvironmentVariables["LANG"] = locale.ToString();
    }
}

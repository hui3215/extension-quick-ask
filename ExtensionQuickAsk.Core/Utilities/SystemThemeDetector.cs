using Microsoft.Win32;

namespace ExtensionQuickAsk.Core.Utilities;

/// <summary>
/// Reads Windows personalization theme state (dark/light mode) without requiring WebView2 or UI frameworks.
/// </summary>
public static class SystemThemeDetector
{
    public static bool IsSystemDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            if (val is int intVal)
            {
                return intVal == 0;
            }
        }
        catch
        {
        }

        return true;
    }
}

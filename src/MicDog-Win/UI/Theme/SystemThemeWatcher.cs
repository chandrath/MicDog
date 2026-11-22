using System;
using System.Windows;
using Microsoft.Win32;

namespace MicDog.UI.Theme
{
    public static class SystemThemeWatcher
    {
        private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        public static event Action<bool>? ThemeChanged; // true = Light, false = Dark

        public static bool IsSystemLightTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
                object? val = key?.GetValue("AppsUseLightTheme");
                if (val is int intVal)
                {
                    return intVal == 1;
                }
            }
            catch
            {
                // Fallback to dark theme
            }
            return false;
        }

        public static void Initialize()
        {
            SystemEvents.UserPreferenceChanged += (s, e) =>
            {
                if (e.Category == UserPreferenceCategory.General)
                {
                    ThemeChanged?.Invoke(IsSystemLightTheme());
                }
            };
        }
    }
}

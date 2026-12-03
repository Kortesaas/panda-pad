using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using PandaPad.Core.Keys;
using PandaPad.Core.Storage;

namespace PandaPad.Services
{
    /// <summary>Swaps the colour dictionary at runtime and follows the Windows app theme when asked to.</summary>
    public static class ThemeService
    {
        private static ThemePreference _preference = ThemePreference.Dark;
        public static bool IsDark { get; private set; } = true;
        public static event EventHandler? ThemeChanged;

        public static void Apply(ThemePreference preference)
        {
            _preference = preference;
            bool dark = preference switch
            {
                ThemePreference.Light => false,
                ThemePreference.System => !SystemUsesLightTheme(),
                _ => true,
            };
            IsDark = dark;
            var uri = new Uri(dark ? "pack://application:,,,/Themes/Dark.xaml" : "pack://application:,,,/Themes/Light.xaml");
            var merged = Application.Current.Resources.MergedDictionaries;
            var existing = merged.FirstOrDefault(d => d.Source != null && (d.Source.OriginalString.EndsWith("Dark.xaml") || d.Source.OriginalString.EndsWith("Light.xaml")));
            var replacement = new ResourceDictionary { Source = uri };
            if (existing != null)
                merged[merged.IndexOf(existing)] = replacement;
            else
                merged.Insert(0, replacement);
            foreach (Window w in Application.Current.Windows)
                WindowChromeHelper.ApplyDarkTitleBar(w, dark);
            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }

        public static void Initialize()
        {
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category == UserPreferenceCategory.General && _preference == ThemePreference.System)
                    Application.Current.Dispatcher.BeginInvoke(new Action(() => Apply(ThemePreference.System)));
            };
        }

        public static bool SystemUsesLightTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is int v && v == 1;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public static class WindowChromeHelper
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>Dark/light system frame + Windows 11 rounded corners (no-ops on Windows 10).</summary>
        public static void ApplyDarkTitleBar(Window window, bool dark)
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
                return;
            int value = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref value, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            int corner = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));
        }
    }

    public static class LayoutService
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint thread);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetKeyboardLayoutName(System.Text.StringBuilder klid);

        /// <summary>
        /// The active Windows keyboard *layout* (not the input language: "English (US)" with a
        /// German keyboard is common), mapped to the two layouts PandaPad labels natively.
        /// </summary>
        public static KeyLayout SystemLayout()
        {
            int layoutLang = 0;
            var sb = new System.Text.StringBuilder(9);
            if (GetKeyboardLayoutName(sb) && int.TryParse(sb.ToString(), System.Globalization.NumberStyles.HexNumber, null, out int klid))
                layoutLang = klid & 0xFFFF;
            if (layoutLang == 0)
            {
                // Fallback: high word of the HKL is the layout (unless it is a custom layout handle 0xFxxx).
                long hkl = GetKeyboardLayout(0).ToInt64();
                int device = (int)((hkl >> 16) & 0xFFFF);
                layoutLang = (device & 0xF000) == 0xF000 ? (int)(hkl & 0xFFFF) : device;
            }
            return (layoutLang & 0x3FF) == 0x07 ? KeyLayout.German : KeyLayout.US; // German-family layouts (DE, AT, CH)
        }

        public static KeyLayout Resolve(LayoutPreference pref) => pref switch
        {
            LayoutPreference.German => KeyLayout.German,
            LayoutPreference.US => KeyLayout.US,
            _ => SystemLayout(),
        };
    }
}

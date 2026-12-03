using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using PandaPad.Core.Keys;
using PandaPad.Core.Storage;
using PandaPad.Localization;
using PandaPad.Services;

namespace PandaPad
{
    public partial class App : Application
    {
        private Mutex? _single;

        public static string DataRoot { get; private set; } = ProfileStore.DefaultRoot;
        public static bool Simulate { get; private set; }

        /// <summary>--open lighting|settings|device|about : start on a given view (used for screenshots / QA).</summary>
        public static string? OpenView { get; private set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            // --simulate : use the in-memory keyboard (development only, clearly labelled in the UI)
            // --data <dir>: use another data folder (testing)
            Simulate = e.Args.Contains("--simulate", StringComparer.OrdinalIgnoreCase);
            int dataArg = Array.FindIndex(e.Args, a => a.Equals("--data", StringComparison.OrdinalIgnoreCase));
            int openArg = Array.FindIndex(e.Args, a => a.Equals("--open", StringComparison.OrdinalIgnoreCase));
            if (openArg >= 0 && openArg + 1 < e.Args.Length)
                OpenView = e.Args[openArg + 1].ToLowerInvariant();
            if (dataArg >= 0 && dataArg + 1 < e.Args.Length)
                DataRoot = Path.GetFullPath(e.Args[dataArg + 1]);

            _single = new Mutex(true, "PandaPad.SingleInstance." + DataRoot.GetHashCode().ToString("X"), out bool first);
            if (!first && !Simulate)
            {
                NativeActivate.BringExistingToFront();
                Shutdown();
                return;
            }

            DispatcherUnhandledException += OnUnhandled;
            Directory.CreateDirectory(DataRoot);
            base.OnStartup(e);

            var settings = AppSettings.Load(DataRoot);
            Loc.Instance.SetLanguage(settings.Language switch
            {
                LanguagePreference.German => UiLanguage.German,
                LanguagePreference.English => UiLanguage.English,
                _ => Loc.SystemLanguage(),
            });
            ThemeService.Initialize();
            ThemeService.Apply(settings.Theme);

            var window = new MainWindow(settings);
            MainWindow = window;
            window.Show();
        }

        private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                File.AppendAllText(Path.Combine(DataRoot, "error.log"), $"[{DateTime.Now:O}] {e.Exception}\n\n");
            }
            catch (IOException) { }
            MessageBox.Show(Loc.F("Error.Unexpected", e.Exception.Message), "PandaPad", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _single?.Dispose();
            base.OnExit(e);
        }
    }

    internal static class NativeActivate
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr FindWindow(string? cls, string title);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hwnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hwnd, int cmd);

        public static void BringExistingToFront()
        {
            var h = FindWindow(null, "PandaPad");
            if (h != IntPtr.Zero)
            {
                ShowWindow(h, 9); // SW_RESTORE
                SetForegroundWindow(h);
            }
        }
    }
}

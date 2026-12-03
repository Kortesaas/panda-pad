using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PandaPad.Core.Keys;
using PandaPad.Core.Model;
using PandaPad.Core.Storage;
using PandaPad.Localization;
using PandaPad.Services;
using PandaPad.ViewModels;

namespace PandaPad.Views
{
    public partial class SettingsSheet : UserControl
    {
        private readonly MainViewModel _vm;
        private bool _loading = true;

        public event EventHandler? Closed;
        public event EventHandler? WelcomeRequested;

        public SettingsSheet(MainViewModel vm, string? tab = null)
        {
            _vm = vm;
            DataContext = vm;
            InitializeComponent();
            var s = vm.Settings;
            (s.Theme switch { ThemePreference.Light => ThemeLight, ThemePreference.System => ThemeSystem, _ => ThemeDark }).IsChecked = true;
            (s.Language switch { LanguagePreference.English => LangEn, LanguagePreference.German => LangDe, _ => LangSystem }).IsChecked = true;
            (s.Layout switch { LayoutPreference.German => LayoutDe, LayoutPreference.US => LayoutUs, _ => LayoutSystem }).IsChecked = true;
            PressFeedback.IsChecked = s.ShowPressFeedback;
            var v = typeof(SettingsSheet).Assembly.GetName().Version;
            VersionText.Text = Loc.F("About.Version", $"{v.Major}.{v.Minor}.{v.Build}");
            LicenseText.Text = Licenses.Text;
            _loading = false;
            if (tab == "device") TabDevice.IsChecked = true;
            if (tab == "about") TabAbout.IsChecked = true;
            vm.Device.StatusChanged += (_, _) => FillDiagnostics();
            Loc.Instance.LanguageChanged += (_, _) => FillDiagnostics();
            FillDiagnostics();
            Loaded += (_, _) =>
            {
                SheetShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(40, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            };
        }

        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (PageSettings == null) return;
            PageSettings.Visibility = TabSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageDevice.Visibility = TabDevice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageAbout.Visibility = TabAbout.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Theme_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            var pref = ThemeLight.IsChecked == true ? ThemePreference.Light : ThemeSystem.IsChecked == true ? ThemePreference.System : ThemePreference.Dark;
            _vm.Settings.Theme = pref;
            _vm.SaveSettings();
            ThemeService.Apply(pref);
        }

        private void Lang_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            var pref = LangEn.IsChecked == true ? LanguagePreference.English : LangDe.IsChecked == true ? LanguagePreference.German : LanguagePreference.System;
            _vm.Settings.Language = pref;
            _vm.SaveSettings();
            Loc.Instance.SetLanguage(pref switch { LanguagePreference.English => UiLanguage.English, LanguagePreference.German => UiLanguage.German, _ => Loc.SystemLanguage() });
            var v = typeof(SettingsSheet).Assembly.GetName().Version;
            VersionText.Text = Loc.F("About.Version", $"{v.Major}.{v.Minor}.{v.Build}");
        }

        private void Layout_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            _vm.SetLayout(LayoutDe.IsChecked == true ? LayoutPreference.German : LayoutUs.IsChecked == true ? LayoutPreference.US : LayoutPreference.System);
        }

        private void Press_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            _vm.Settings.ShowPressFeedback = PressFeedback.IsChecked == true;
            _vm.SaveSettings();
        }

        private void OpenData_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + App.DataRoot + "\"") { UseShellExecute = true }); }
            catch (Exception) { /* explorer unavailable: nothing else to do */ }
        }

        private void Welcome_Click(object sender, RoutedEventArgs e) => WelcomeRequested?.Invoke(this, EventArgs.Empty);
        private void Rescan_Click(object sender, RoutedEventArgs e) { _vm.Device.Refresh(); FillDiagnostics(); }
        private void CopyDiag_Click(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText(DiagnosticsText()); } catch (Exception) { }
        }

        private void Scrim_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => Close();
        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        public void Close() => Closed?.Invoke(this, EventArgs.Empty);

        // ----------------------------------------------------------- diagnostics
        private IEnumerable<(string, string)> DiagnosticsRows()
        {
            var d = _vm.Device;
            var info = d.Interface;
            yield return (Loc.T("Diag.Status"), _vm.DeviceStatusText + (d.Detail != null ? $" ({d.Detail})" : ""));
            yield return (Loc.T("Diag.Ids"), $"VID 0x{DeviceLimits.VendorId:X4} · PID 0x{DeviceLimits.ProductId:X4}");
            yield return (Loc.T("Diag.Interface"), info != null ? $"MI_{info.InterfaceNumber:X2} · usage page 0x{info.UsagePage:X4} · out {info.OutputReportLength} B · report ID {DeviceLimits.ReportId}" : d.IsSimulated ? Loc.T("Device.Simulated") : "—");
            yield return (Loc.T("Diag.Path"), info?.DevicePath ?? "—");
            yield return (Loc.T("Diag.AllInterfaces"), d.AllInterfaces.Count == 0 ? "—" : string.Join("\n", d.AllInterfaces.Select(i => $"MI_{i.InterfaceNumber:X2}  {i.UsagePage:X4}/{i.Usage:X4}")));
            var rec = _vm.Settings.Device;
            yield return (Loc.T("Diag.LastWrite"), rec == null ? Loc.T("Diag.Never") : $"{rec.RouteName} · {MainViewModel.FormatWhen(rec.WrittenUtc)}" + (rec.PendingTransferUtc != null ? " · " + Loc.T("Sync.Interrupted") : ""));
            yield return (Loc.T("Diag.LastError"), d.LastError == null ? "—" : $"{d.LastErrorTime:T} {d.LastError}");
            var v = typeof(SettingsSheet).Assembly.GetName().Version;
            yield return (Loc.T("Diag.App"), $"PandaPad {v} · .NET {Environment.Version} · {Environment.OSVersion.Version} · {(Environment.Is64BitProcess ? "x64" : "x86")}");
        }

        private string DiagnosticsText()
        {
            var sb = new StringBuilder("PandaPad diagnostics\n");
            foreach (var (k, v) in DiagnosticsRows())
                sb.Append(k).Append(": ").Append(v.Replace("\n", "; ")).Append('\n');
            return sb.ToString();
        }

        private void FillDiagnostics()
        {
            DiagGrid.Children.Clear();
            DiagGrid.RowDefinitions.Clear();
            int row = 0;
            foreach (var (k, v) in DiagnosticsRows())
            {
                DiagGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var key = new TextBlock { Text = k, Style = (Style)FindResource("DiagKey") };
                var val = new TextBlock { Text = v, Style = (Style)FindResource("DiagVal") };
                if (k == Loc.T("Diag.Path")) val.FontFamily = (FontFamily)FindResource("F.Mono");
                Grid.SetRow(key, row);
                Grid.SetRow(val, row);
                Grid.SetColumn(val, 1);
                DiagGrid.Children.Add(key);
                DiagGrid.Children.Add(val);
                row++;
            }

            var ok = (Brush)FindResource("B.Success");
            var no = (Brush)FindResource("B.TextMuted");
            CapsList.ItemsSource = new[]
            {
                new { Icon = "I.Check", Brush = ok, Text = Loc.T("Cap.Keys") },
                new { Icon = "I.Check", Brush = ok, Text = Loc.T("Cap.Sequences") },
                new { Icon = "I.Check", Brush = ok, Text = Loc.T("Cap.Media") },
                new { Icon = "I.Check", Brush = ok, Text = Loc.T("Cap.Mouse") },
                new { Icon = "I.Check", Brush = ok, Text = Loc.T("Cap.Lighting") },
                new { Icon = "I.Check", Brush = ok, Text = Loc.T("Cap.Persistence") },
                new { Icon = "I.Close", Brush = no, Text = Loc.T("Cap.NoReadback") },
                new { Icon = "I.Close", Brush = no, Text = Loc.T("Cap.NoLayers") },
                new { Icon = "I.Close", Brush = no, Text = Loc.T("Cap.NoColors") },
                new { Icon = "I.Close", Brush = no, Text = Loc.T("Cap.NoDelays") },
            };
        }
    }
}

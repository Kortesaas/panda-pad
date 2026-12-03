using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using PandaPad.Core.Hardware;
using PandaPad.Core.Model;
using PandaPad.Core.Storage;
using PandaPad.Infrastructure;
using PandaPad.Localization;
using PandaPad.Services;
using PandaPad.ViewModels;
using PandaPad.Views;
using Shape = System.Windows.Shapes.Shape;

namespace PandaPad
{
    public partial class MainWindow : Window
    {
        private const int WM_DEVICECHANGE = 0x0219;

        private readonly MainViewModel _vm;
        private readonly DeviceService _device;
        private readonly KeyRecorder _recorder;
        private readonly KeyEditorPanel _keyPanel;
        private readonly LightingPanel _lightPanel;
        private readonly DispatcherTimer _toastTimer;
        private SettingsSheet? _sheet;
        private Popup? _routePopup;
        private IntPtr _hwnd;

        public ICommand UndoCommand { get; }
        public ICommand RedoCommand { get; }

        public MainWindow(AppSettings settings)
        {
            _device = new DeviceService(Dispatcher, App.Simulate);
            _recorder = new KeyRecorder(Dispatcher);
            _vm = new MainViewModel(settings, App.DataRoot, _device);
            _vm.Editor.AttachRecorder(_recorder);
            // Recording uses raw input in capture mode (no global hook needed).
            _recorder.Starting += () => { if (_hwnd != IntPtr.Zero) RawInput.Register(_hwnd, background: false, captureKeyboard: true); };
            _recorder.Stopped += () => { if (_hwnd != IntPtr.Zero) RawInput.Register(_hwnd, background: false); };
            UndoCommand = new RelayCommand(_vm.Undo, () => _vm.CanUndo);
            RedoCommand = new RelayCommand(_vm.Redo, () => _vm.CanRedo);

            InitializeComponent();
            DataContext = _vm;

            _keyPanel = new KeyEditorPanel { DataContext = _vm, Prompt = PromptAsync };
            _lightPanel = new LightingPanel { DataContext = _vm };
            EditorHost.Content = _keyPanel;

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
            _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); ToastHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250))); };

            _vm.PropertyChanged += OnVmChanged;
            _vm.Toast += (_, msg) => ShowToast(msg);
            _vm.ApplySucceeded += (_, _) => ShowSuccess();
            _device.StatusChanged += (_, _) => UpdateDeviceVisuals();

            if (settings.WindowWidth is double w && settings.WindowHeight is double h && w >= MinWidth && h >= MinHeight)
            {
                Width = Math.Min(w, SystemParameters.WorkArea.Width);
                Height = Math.Min(h, SystemParameters.WorkArea.Height);
            }
            if (settings.WindowMaximized)
                WindowState = WindowState.Maximized;

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closing += OnClosing;
            StateChanged += (_, _) => UpdateMaxIcon();
            PreviewKeyDown += OnPreviewKeyDown;
            Activated += (_, _) => _vm.RefreshSystemLayout();
            Loc.Instance.LanguageChanged += (_, _) => UpdateDeviceVisuals();
        }

        // =============================================================== lifecycle
        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            var source = (HwndSource)PresentationSource.FromVisual(this)!;
            source.AddHook(WndProc);
            WindowChromeHelper.ApplyDarkTitleBar(this, ThemeService.IsDark);
            // Foreground-only raw input: used to light up the hold you physically press.
            _hwnd = source.Handle;
            RawInput.Register(_hwnd, background: false);
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _device.Start();
            UpdateDeviceVisuals();
            UpdateMaxIcon();
            if (!_vm.Settings.WelcomeSeen)
                ShowWelcome();
            if (_vm.Settings.Device?.PendingTransferUtc != null)
                ShowToast(Loc.T("Toast.InterruptedAtStart"));
            if (_vm.LoadProblems.Count > 0)
                ShowToast(Loc.F("Toast.LoadProblems", _vm.LoadProblems.Count));
            switch (App.OpenView)
            {
                case "lighting": _vm.Stage = StageMode.Lighting; break;
                case "settings": OpenSettings(null); break;
                case "device": OpenSettings("device"); break;
                case "about": OpenSettings("about"); break;
                case "knob": _vm.SelectedInput = InputId.KnobLeft; break;
                case "media": _vm.SelectedInput = InputId.KnobRight; break;
                case "routes": RouteButton_Click(this, new RoutedEventArgs()); break;
                case "apply" when App.Simulate: _ = _vm.ApplyAsync(); break;
                case "record": _vm.Editor.StartRecording(append: false); break;
                case "spin": Keyboard.RotateKnobForQa(2); break;
            }
        }

        private void OnClosing(object? sender, CancelEventArgs e)
        {
            _recorder.Stop();
            _vm.FlushSave();
            var s = _vm.Settings;
            s.WindowMaximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
            {
                s.WindowWidth = ActualWidth;
                s.WindowHeight = ActualHeight;
            }
            _vm.SaveSettings();
            _device.Dispose();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_DEVICECHANGE)
                _device.NotifyDevicesChanged();
            else if (msg == RawInput.WM_INPUT)
            {
                var ev = RawInput.Decode(lParam);
                if (ev != null && _recorder.Feed(ev))
                    return IntPtr.Zero;
                if (ev != null && ev.FromPandaPad)
                    _vm.OnRawInput(ev);
            }
            return IntPtr.Zero;
        }

        // =============================================================== view model reactions
        private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(MainViewModel.Stage):
                    EditorHost.Content = _vm.Stage == StageMode.Lighting ? _lightPanel : _keyPanel;
                    break;
                case nameof(MainViewModel.ApplyProgress):
                    ProgressFill.Width = Math.Max(0, 180 * _vm.ApplyProgress);
                    break;
                case nameof(MainViewModel.Sync):
                    UpdateSyncBadge();
                    break;
                case nameof(MainViewModel.CanUndo):
                case nameof(MainViewModel.CanRedo):
                    CommandManager.InvalidateRequerySuggested();
                    break;
            }
        }

        private void UpdateDeviceVisuals()
        {
            var status = _device.Status;
            string dotKey = status switch
            {
                DeviceStatus.Connected => "B.Success",
                DeviceStatus.Simulated => "B.Warning",
                DeviceStatus.Unsupported or DeviceStatus.Error => "B.Danger",
                _ => "B.TextMuted",
            };
            DeviceDot.SetResourceReference(Shape.FillProperty, dotKey);
            DeviceDotHalo.SetResourceReference(Shape.FillProperty, dotKey);
            if (status == DeviceStatus.Connected)
            {
                var pulse = new DoubleAnimation(1, 2.4, TimeSpan.FromSeconds(1.8)) { RepeatBehavior = RepeatBehavior.Forever };
                var fade = new DoubleAnimation(0.45, 0, TimeSpan.FromSeconds(1.8)) { RepeatBehavior = RepeatBehavior.Forever };
                DeviceDotHaloScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
                DeviceDotHaloScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
                DeviceDotHalo.BeginAnimation(OpacityProperty, fade);
            }
            else
            {
                DeviceDotHaloScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                DeviceDotHaloScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                DeviceDotHalo.BeginAnimation(OpacityProperty, null);
                DeviceDotHalo.Opacity = 0;
            }
            DevicePill.ToolTip = _device.Status == DeviceStatus.Unsupported ? Loc.F("Device.UnsupportedTip", _device.Detail ?? "") : Loc.T("Tip.Device");
            UpdateSyncBadge();
        }

        private void UpdateSyncBadge()
        {
            (string icon, string fg, string bg) = _vm.Sync switch
            {
                SyncState.InSync => ("I.Check", "B.Success", "B.SuccessSoft"),
                SyncState.Unapplied or SyncState.OtherRoute => ("I.Upload", "B.AccentText", "B.AccentSoft"),
                SyncState.Interrupted => ("I.Warning", "B.Warning", "B.WarningSoft"),
                SyncState.Unknown => ("I.Info", "B.Ice", "B.IceSoft"),
                _ => ("I.Plug", "B.TextMuted", "B.SurfaceHover"),
            };
            SyncIcon.Data = (Geometry)FindResource(icon);
            SyncIcon.SetResourceReference(Shape.StrokeProperty, fg);
            SyncBadge.SetResourceReference(Border.BackgroundProperty, bg);
        }

        // =============================================================== title bar
        private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void UpdateMaxIcon()
        {
            MaxIcon.Data = (Geometry)FindResource(WindowState == WindowState.Maximized ? "I.Restore" : "I.Maximize");
            // Keep content inside the screen when maximized with a custom chrome.
            RootGrid.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        }

        private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings(null);
        private void DevicePill_Click(object sender, RoutedEventArgs e) => OpenSettings("device");

        private void OpenSettings(string? tab)
        {
            CloseSheet();
            _sheet = new SettingsSheet(_vm, tab);
            _sheet.Closed += (_, _) => CloseSheet();
            _sheet.WelcomeRequested += (_, _) => { CloseSheet(); ShowWelcome(); };
            OverlayLayer.Children.Add(_sheet);
        }

        private void CloseSheet()
        {
            if (_sheet == null) return;
            OverlayLayer.Children.Remove(_sheet);
            _sheet = null;
        }

        private void ShowWelcome()
        {
            var welcome = new WelcomeOverlay();
            welcome.Done += (_, _) =>
            {
                OverlayLayer.Children.Remove(welcome);
                _vm.Settings.WelcomeSeen = true;
                _vm.SaveSettings();
            };
            OverlayLayer.Children.Add(welcome);
        }

        // =============================================================== routes menu
        private void RouteButton_Click(object sender, RoutedEventArgs e)
        {
            if (_routePopup?.IsOpen == true) { _routePopup.IsOpen = false; return; }
            _routePopup = new Popup
            {
                PlacementTarget = RouteButton, Placement = PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false,
                AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade, Child = BuildRouteMenu(),
            };
            _routePopup.IsOpen = true;
        }

        private FrameworkElement BuildRouteMenu()
        {
            var list = new StackPanel { Margin = new Thickness(6) };
            list.Children.Add(new TextBlock { Text = Loc.T("Route.MenuTitle"), Style = (Style)FindResource("Text.Eyebrow"), Margin = new Thickness(10, 6, 10, 6) });
            foreach (var r in _vm.Routes)
            {
                var id = r.Id;
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                if (r.IsActive)
                    row.Children.Add(MakeIcon("I.Check", "B.Ice", 14));
                var names = new StackPanel();
                names.Children.Add(new TextBlock { Text = r.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                names.Children.Add(new TextBlock { Text = r.Summary, Style = (Style)FindResource("Text.Caption"), FontWeight = FontWeights.Normal });
                Grid.SetColumn(names, 1);
                row.Children.Add(names);
                if (r.IsOnDevice)
                {
                    var badge = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                    badge.SetResourceReference(Border.BackgroundProperty, "B.SuccessSoft");
                    var t = new TextBlock { Text = Loc.T("Route.OnKeyboard"), FontSize = 11, FontWeight = FontWeights.SemiBold };
                    t.SetResourceReference(TextBlock.ForegroundProperty, "B.Success");
                    badge.Child = t;
                    Grid.SetColumn(badge, 2);
                    row.Children.Add(badge);
                }
                var btn = new Button { Style = (Style)FindResource("Btn.Ghost"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 10, 7), Height = double.NaN, Foreground = (Brush)FindResource("B.Text") };
                btn.Click += (_, _) => { _routePopup!.IsOpen = false; _vm.SwitchRoute(id); };
                list.Children.Add(btn);
            }
            list.Children.Add(new Separator());

            list.Children.Add(MenuButton("I.Plus", Loc.T("Route.New"), b => StarterMenu(b, s => _vm.NewRoute(s))));
            list.Children.Add(MenuButton("I.Duplicate", Loc.T("Route.Duplicate"), _ => { _routePopup!.IsOpen = false; _vm.DuplicateRoute(); }));
            list.Children.Add(MenuButton("I.Edit", Loc.T("Route.Rename"), async _ =>
            {
                _routePopup!.IsOpen = false;
                var name = await PromptAsync(Loc.T("Route.RenameTitle"), Loc.T("Route.RenameMessage"), _vm.RouteName);
                if (name != null) _vm.RenameRoute(name);
            }));
            list.Children.Add(MenuButton("I.Reset", Loc.T("Route.Reset"), b => StarterMenu(b, async s =>
            {
                if (await ConfirmAsync(Loc.T("Route.ResetTitle"), Loc.F("Route.ResetMessage", s.Name(_vm.Language)), Loc.T("Route.ResetConfirm")))
                    _vm.ResetRoute(s);
            })));
            list.Children.Add(new Separator());
            list.Children.Add(MenuButton("I.Import", Loc.T("Route.Import"), _ => { _routePopup!.IsOpen = false; ImportRoute(); }));
            list.Children.Add(MenuButton("I.Export", Loc.T("Route.Export"), _ => { _routePopup!.IsOpen = false; ExportRoute(); }));
            var del = MenuButton("I.Trash", Loc.T("Route.Delete"), async _ =>
            {
                _routePopup!.IsOpen = false;
                if (await ConfirmAsync(Loc.T("Route.DeleteTitle"), Loc.F("Route.DeleteMessage", _vm.RouteName), Loc.T("Route.DeleteConfirm"), danger: true))
                    _vm.DeleteRoute();
            });
            del.IsEnabled = _vm.CanDeleteRoute;
            list.Children.Add(del);

            var card = new Border
            {
                Width = 320, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = new ScrollViewer { Content = list, MaxHeight = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                Margin = new Thickness(10), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.35 },
            };
            card.SetResourceReference(Border.BackgroundProperty, "B.SurfaceRaised");
            card.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            return card;
        }

        private System.Windows.Shapes.Path MakeIcon(string key, string brush, double size)
        {
            var p = new System.Windows.Shapes.Path { Data = (Geometry)FindResource(key), Style = (Style)FindResource("Icon"), Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            p.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, brush);
            return p;
        }

        private Button MenuButton(string icon, string text, Action<Button> click)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(MakeIcon(icon, "B.TextSecondary", 15));
            row.Children.Add(new TextBlock { Text = text, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Normal });
            var b = new Button { Style = (Style)FindResource("Btn.Ghost"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 0, 10, 0), Height = 34, Foreground = (Brush)FindResource("B.Text") };
            b.Click += (_, _) => click(b);
            return b;
        }

        private void StarterMenu(Button anchor, Action<StarterRoute> pick)
        {
            var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Right };
            foreach (var s in StarterRoutes.All)
            {
                var item = new MenuItem { Header = new StackPanel { Children = { new TextBlock { Text = s.Name(_vm.Language), FontWeight = FontWeights.SemiBold }, new TextBlock { Text = s.Blurb(_vm.Language), Style = (Style)FindResource("Text.Caption"), MaxWidth = 240 } } } };
                item.Click += (_, _) => { if (_routePopup != null) _routePopup.IsOpen = false; pick(s); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        private void ImportRoute()
        {
            var dlg = new OpenFileDialog { Filter = Loc.T("File.Filter") + "|*" + ProfileSerializer.FileExtension + "|JSON|*.json", Title = Loc.T("Route.Import") };
            if (dlg.ShowDialog(this) == true)
                _vm.ImportRoute(dlg.FileName);
        }

        private void ExportRoute()
        {
            string safe = string.Concat(_vm.RouteName.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var dlg = new SaveFileDialog { Filter = Loc.T("File.Filter") + "|*" + ProfileSerializer.FileExtension, FileName = safe + ProfileSerializer.FileExtension, Title = Loc.T("Route.Export") };
            if (dlg.ShowDialog(this) == true)
                _vm.ExportRoute(dlg.FileName);
        }

        // =============================================================== apply
        private async void Apply_Click(object sender, RoutedEventArgs e) => await ApplyAsync();

        private async Task ApplyAsync()
        {
            if (!_vm.CanApply) return;
            _recorder.Stop();
            if (_vm.NeedsOverwriteConfirmation &&
                !await ConfirmAsync(Loc.T("Apply.FirstTitle"), Loc.T("Apply.FirstMessage"), Loc.T("Apply.FirstConfirm")))
                return;
            await _vm.ApplyAsync();
        }

        private void ShowSuccess()
        {
            var emblem = new Image { Source = (ImageSource)new ImageSourceConverter().ConvertFromString("pack://application:,,,/Assets/Brand/panda-emblem.png")!, Width = 56, Height = 56 };
            RenderOptions.SetBitmapScalingMode(emblem, BitmapScalingMode.HighQuality);
            var title = new TextBlock { Text = Loc.T("Apply.SuccessTitle"), FontFamily = (FontFamily)FindResource("F.Display"), FontSize = 17, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
            var card = new Border
            {
                CornerRadius = new CornerRadius(18), Padding = new Thickness(32, 22, 32, 22), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                Child = new StackPanel { Children = { emblem, title } },
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.8, 0.8), Opacity = 0,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Opacity = 0.4 },
            };
            card.SetResourceReference(Border.BackgroundProperty, "B.SurfaceRaised");
            card.SetResourceReference(Border.BorderBrushProperty, "B.Accent");
            Grid.SetRow(card, 1);
            Grid.SetColumnSpan(card, 1);
            card.Margin = new Thickness(0, 0, 392, 0);
            OverlayLayer.Children.Add(card);

            // chalk dust: a few soft particles bursting from the emblem
            var dust = new Canvas { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -70, 392, 0), Width = 1, Height = 1 };
            var rng = new Random();
            for (int i = 0; i < 18; i++)
            {
                var dot = new System.Windows.Shapes.Ellipse { Width = rng.Next(4, 9), Height = rng.Next(4, 9), Fill = new SolidColorBrush(Color.FromArgb(220, 243, 245, 250)), Opacity = 0 };
                var tt = new TranslateTransform();
                dot.RenderTransform = tt;
                dust.Children.Add(dot);
                double angle = rng.NextDouble() * Math.PI * 2, dist = 60 + rng.NextDouble() * 70;
                var d = TimeSpan.FromMilliseconds(700 + rng.Next(300));
                tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, Math.Cos(angle) * dist, d) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, Math.Sin(angle) * dist - 20, d) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                dot.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames { KeyFrames = { new LinearDoubleKeyFrame(0.9, KeyTime.FromPercent(0.1)), new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)) }, Duration = d });
            }
            Grid.SetRow(dust, 1);
            OverlayLayer.Children.Add(dust);

            var st = (ScaleTransform)card.RenderTransform;
            var pop = new DoubleAnimation(0.8, 1, TimeSpan.FromMilliseconds(420)) { EasingFunction = new BackEase { Amplitude = 0.45, EasingMode = EasingMode.EaseOut } };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            var fade = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(2300) };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.1)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.8)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
            fade.Completed += (_, _) => { OverlayLayer.Children.Remove(card); OverlayLayer.Children.Remove(dust); };
            card.BeginAnimation(OpacityProperty, fade);
        }

        // =============================================================== toast + dialogs
        private void ShowToast(string message)
        {
            ToastText.Text = message;
            ToastHost.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        private Task<bool> ConfirmAsync(string title, string message, string confirm, bool danger = false) =>
            ShowDialog(title, message, confirm, withInput: false, initial: null, danger).ContinueWith(t => t.Result != null, TaskScheduler.FromCurrentSynchronizationContext());

        private Task<string?> PromptAsync(string title, string message, string initial) =>
            ShowDialog(title, message, Loc.T("Dialog.Ok"), withInput: true, initial, danger: false);

        private Task<string?> ShowDialog(string title, string message, string confirm, bool withInput, string? initial, bool danger)
        {
            var tcs = new TaskCompletionSource<string?>();
            var scrim = new Grid();
            var shade = new Border();
            shade.SetResourceReference(Border.BackgroundProperty, "B.Scrim");
            scrim.Children.Add(shade);

            var input = new TextBox { Text = initial ?? "", Margin = new Thickness(0, 16, 0, 0), MaxLength = 40 };
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Text.Title") });
            body.Children.Add(new TextBlock { Text = message, Style = (Style)FindResource("Text.Body"), Margin = new Thickness(0, 10, 0, 0) });
            if (withInput) body.Children.Add(input);

            var ok = new Button { Content = confirm, Style = (Style)FindResource(danger ? "Btn.Danger" : "Btn.Primary"), MinWidth = 110, IsDefault = true };
            var cancel = new Button { Content = Loc.T("Dialog.Cancel"), MinWidth = 100, Margin = new Thickness(0, 0, 10, 0), IsCancel = true };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0), Children = { cancel, ok } };
            body.Children.Add(buttons);

            var card = new Border
            {
                Width = 440, Padding = new Thickness(26, 24, 26, 22), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = body,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Opacity = 0.4 },
            };
            card.SetResourceReference(Border.BackgroundProperty, "B.SurfaceRaised");
            card.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            scrim.Children.Add(card);
            OverlayLayer.Children.Add(scrim);

            void Finish(string? result)
            {
                OverlayLayer.Children.Remove(scrim);
                tcs.TrySetResult(result);
            }
            ok.Click += (_, _) => Finish(withInput ? input.Text.Trim() : "ok");
            cancel.Click += (_, _) => Finish(null);
            shade.MouseLeftButtonDown += (_, _) => Finish(null);
            scrim.Loaded += (_, _) =>
            {
                if (withInput) { input.Focus(); input.SelectAll(); }
                else ok.Focus();
            };
            return tcs.Task;
        }

        // =============================================================== keyboard shortcuts
        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_recorder.IsRecording)
                return;
            bool typing = System.Windows.Input.Keyboard.FocusedElement is TextBox;
            bool ctrl = (System.Windows.Input.Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool overlay = OverlayLayer.Children.Count > 0;

            if (e.Key == Key.Escape)
            {
                if (_sheet != null) { CloseSheet(); e.Handled = true; }
                return;
            }
            if (overlay)
                return;

            if (ctrl && (e.Key == Key.S || e.Key == Key.Enter)) { _ = ApplyAsync(); e.Handled = true; return; }
            if (ctrl && e.Key == Key.OemComma) { OpenSettings(null); e.Handled = true; return; }
            if (typing)
                return;
            if (ctrl && e.Key == Key.Z) { _vm.Undo(); e.Handled = true; return; }
            if (ctrl && e.Key == Key.Y) { _vm.Redo(); e.Handled = true; return; }
            if (ctrl && e.Key == Key.C) { _vm.CopySelected(); e.Handled = true; return; }
            if (ctrl && e.Key == Key.V) { _vm.PasteSelected(); e.Handled = true; return; }
            if (ctrl && e.Key == Key.L) { _vm.Stage = _vm.Stage == StageMode.Keys ? StageMode.Lighting : StageMode.Keys; e.Handled = true; return; }
            if (ctrl)
                return;

            InputId? target = e.Key switch
            {
                Key.D1 or Key.NumPad1 => InputId.Key1,
                Key.D2 or Key.NumPad2 => InputId.Key2,
                Key.D3 or Key.NumPad3 => InputId.Key3,
                Key.D4 or Key.NumPad4 => InputId.Key4,
                Key.D5 or Key.NumPad5 => InputId.Key5,
                Key.D6 or Key.NumPad6 => InputId.Key6,
                Key.D7 or Key.NumPad7 => InputId.KnobLeft,
                Key.D8 or Key.NumPad8 => InputId.KnobPress,
                Key.D9 or Key.NumPad9 => InputId.KnobRight,
                _ => null,
            };
            if (target.HasValue) { _vm.SelectedInput = target.Value; e.Handled = true; return; }
            if (e.Key == Key.Delete) { _vm.ClearSelected(); e.Handled = true; return; }
            if (e.Key == Key.R && _vm.Stage == StageMode.Keys) { _vm.Editor.Mode = EditorMode.Keys; _vm.Editor.StartRecording(append: false); e.Handled = true; return; }
            if (e.Key == Key.F1) { OpenSettings("about"); e.Handled = true; }
        }
    }
}

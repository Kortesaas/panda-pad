using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PandaPad.Core.Device;
using PandaPad.Core.Hardware;
using PandaPad.Core.Keys;
using PandaPad.Core.Model;
using PandaPad.Core.Protocol;
using PandaPad.Core.Storage;
using PandaPad.Core.Validation;
using PandaPad.Infrastructure;
using PandaPad.Localization;
using PandaPad.Services;

namespace PandaPad.ViewModels
{
    public enum SyncState
    {
        /// <summary>No keyboard connected; editing works offline.</summary>
        NoDevice,
        /// <summary>Keyboard connected, but this computer has never written to it (contents unknown).</summary>
        Unknown,
        /// <summary>The active route matches what this computer last wrote.</summary>
        InSync,
        /// <summary>The active route was written before but has been edited since.</summary>
        Unapplied,
        /// <summary>A different route was written last.</summary>
        OtherRoute,
        /// <summary>The last transfer did not finish.</summary>
        Interrupted,
    }

    public enum StageMode { Keys, Lighting }

    public sealed class MainViewModel : ObservableObject
    {
        private readonly string _root;
        private readonly ProfileStore _store;
        private readonly DispatcherTimer _saveTimer;
        private readonly List<Profile> _undo = new();
        private readonly List<Profile> _redo = new();
        private Profile _current;
        private Profile? _savedCurrent;

        public AppSettings Settings { get; }
        public DeviceService Device { get; }
        public ObservableCollection<RouteItem> Routes { get; } = new();
        public IReadOnlyList<InputSlot> Slots { get; }
        public EditorViewModel Editor { get; }
        public IReadOnlyList<LoadProblem> LoadProblems { get; private set; } = Array.Empty<LoadProblem>();

        /// <summary>Internal clipboard for copy/paste of assignments (works across routes).</summary>
        public Binding? Clipboard { get; private set; }

        public event EventHandler? ApplySucceeded;
        public event EventHandler<string>? Toast;
        public event EventHandler<InputId>? InputWritten;

        public static readonly IReadOnlyDictionary<InputId, Color> HoldColors = new Dictionary<InputId, Color>
        {
            [InputId.Key1] = Color.FromRgb(0xF0, 0xBA, 0x28),
            [InputId.Key2] = Color.FromRgb(0x30, 0xA8, 0x3A),
            [InputId.Key3] = Color.FromRgb(0xE8, 0x6A, 0x24),
            [InputId.Key4] = Color.FromRgb(0x26, 0x5C, 0xD6),
            [InputId.Key5] = Color.FromRgb(0xE4, 0x30, 0x2A),
            [InputId.Key6] = Color.FromRgb(0xB2, 0x42, 0xC8),
            [InputId.KnobLeft] = Color.FromRgb(0x1F, 0x82, 0xBD),
            [InputId.KnobPress] = Color.FromRgb(0x1F, 0x82, 0xBD),
            [InputId.KnobRight] = Color.FromRgb(0x1F, 0x82, 0xBD),
        };

        public MainViewModel(AppSettings settings, string root, DeviceService device)
        {
            Settings = settings;
            _root = root;
            Device = device;
            _store = new ProfileStore(System.IO.Path.Combine(root, "Routes"));
            _saveTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => FlushSave(), Dispatcher.CurrentDispatcher);
            _saveTimer.Stop();

            Slots = Inputs.All.Select(i => new InputSlot(i, HoldColors[i])).ToList();
            Layout = LayoutService.Resolve(settings.Layout);

            var routes = _store.LoadAll(out var problems).ToList();
            LoadProblems = problems;
            if (routes.Count == 0)
            {
                var lang = Loc.Instance.Language;
                foreach (var id in new[] { "yippie", "everyday", "productivity", "multimedia", "gaming" })
                {
                    var p = StarterRoutes.All.First(s => s.Id == id).Create(Layout, lang);
                    _store.Save(p);
                    routes.Add(p);
                }
            }
            _allRoutes = routes;
            _current = routes.FirstOrDefault(r => r.Id == settings.ActiveRouteId) ?? routes[0];
            _savedCurrent = _current;
            Settings.ActiveRouteId = _current.Id;

            Editor = new EditorViewModel(this);
            Device.StatusChanged += (_, _) => RefreshDevice();
            Loc.Instance.LanguageChanged += (_, _) => RefreshAll();
            RefreshAll();
            Editor.Load(); // open the tab that matches the initially selected input
        }

        private List<Profile> _allRoutes;
        private bool _lightingPreviewed;

        // ------------------------------------------------------------ basic state
        public Profile Current => _current;
        public KeyLayout Layout { get; private set; }
        public UiLanguage Language => Loc.Instance.Language;

        private InputId _selected = InputId.Key1;
        public InputId SelectedInput
        {
            get => _selected;
            set
            {
                if (!Set(ref _selected, value))
                    return;
                foreach (var s in Slots)
                    s.IsSelected = s.Id == value;
                Raise(nameof(SelectedSlot));
                Editor.Load();
            }
        }

        public InputSlot SelectedSlot => Slots.First(s => s.Id == _selected);

        private StageMode _stage = StageMode.Keys;
        public StageMode Stage { get => _stage; set { if (Set(ref _stage, value)) { Raise(nameof(IsLightingStage)); Raise(nameof(IsKeysStage)); } } }
        public bool IsLightingStage { get => Stage == StageMode.Lighting; set { if (value) Stage = StageMode.Lighting; } }
        public bool IsKeysStage { get => Stage == StageMode.Keys; set { if (value) Stage = StageMode.Keys; } }

        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;

        /// <summary>Re-read the Windows keyboard layout (it can change while PandaPad runs).</summary>
        public void RefreshSystemLayout()
        {
            if (Settings.Layout != LayoutPreference.System) return;
            var now = LayoutService.SystemLayout();
            if (now == Layout) return;
            Layout = now;
            RefreshAll();
        }

        public void SetLayout(LayoutPreference pref)
        {
            Settings.Layout = pref;
            Layout = LayoutService.Resolve(pref);
            SaveSettings();
            RefreshAll();
        }

        // ------------------------------------------------------------ editing
        /// <summary>Replace the active route with an edited version (undoable, auto-saved).</summary>
        public void Edit(Profile next)
        {
            if (next.SameContent(_current))
                return;
            _undo.Add(_current);
            if (_undo.Count > 200)
                _undo.RemoveAt(0);
            _redo.Clear();
            SetCurrent(next);
        }

        public void EditBinding(InputId input, Binding binding) => Edit(_current.With(input, binding));

        private void SetCurrent(Profile next)
        {
            _current = next;
            int idx = _allRoutes.FindIndex(r => r.Id == next.Id);
            if (idx >= 0) _allRoutes[idx] = next; else _allRoutes.Add(next);
            _saveTimer.Stop();
            _saveTimer.Start();
            RefreshAll();
        }

        public void Undo()
        {
            if (_undo.Count == 0) return;
            _redo.Add(_current);
            var prev = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            SetCurrent(prev);
        }

        public void Redo()
        {
            if (_redo.Count == 0) return;
            _undo.Add(_current);
            var next = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            SetCurrent(next);
        }

        public void CopySelected()
        {
            Clipboard = _current[_selected];
            Toast?.Invoke(this, Loc.T("Toast.Copied"));
            Raise(nameof(Clipboard));
        }

        public void PasteSelected()
        {
            if (Clipboard == null) return;
            EditBinding(_selected, Clipboard);
        }

        public void ClearSelected() => EditBinding(_selected, Binding.Empty);

        public void ApplyKnobPreset(InputAction left, InputAction press, InputAction right)
        {
            Edit(_current.WithBindings(new Dictionary<InputId, Binding>(_current.Bindings.ToDictionary(k => k.Key, k => k.Value))
            {
                [InputId.KnobLeft] = new Binding(left),
                [InputId.KnobPress] = new Binding(press),
                [InputId.KnobRight] = new Binding(right),
            }));
        }

        public void SetLighting(LightingMode mode) => Edit(_current.WithLighting(mode));

        public void FlushSave()
        {
            _saveTimer.Stop();
            if (_savedCurrent != null && _savedCurrent.SameContent(_current))
                return;
            try
            {
                _store.Save(_current);
                _savedCurrent = _current;
            }
            catch (Exception ex)
            {
                Toast?.Invoke(this, Loc.F("Toast.SaveFailed", ex.Message));
            }
        }

        public void SaveSettings()
        {
            try { Settings.Save(_root); }
            catch (Exception ex) { Toast?.Invoke(this, Loc.F("Toast.SaveFailed", ex.Message)); }
        }

        // ------------------------------------------------------------ routes
        public void SwitchRoute(Guid id)
        {
            if (id == _current.Id) return;
            FlushSave();
            var route = _allRoutes.FirstOrDefault(r => r.Id == id);
            if (route == null) return;
            _undo.Clear();
            _redo.Clear();
            _current = route;
            _savedCurrent = route;
            Settings.ActiveRouteId = id;
            SaveSettings();
            RefreshAll();
            Editor.Load();
        }

        public void NewRoute(StarterRoute starter)
        {
            FlushSave();
            var p = starter.Create(Layout, Language, UniqueName(starter.Name(Language)));
            _store.Save(p);
            _allRoutes.Add(p);
            SwitchRoute(p.Id);
            Toast?.Invoke(this, Loc.F("Toast.RouteCreated", p.Name));
        }

        public void DuplicateRoute()
        {
            FlushSave();
            var copy = _current.CloneAs(UniqueName(Loc.F("Route.CopyName", _current.Name)));
            _store.Save(copy);
            _allRoutes.Add(copy);
            SwitchRoute(copy.Id);
        }

        public void RenameRoute(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || name == _current.Name) return;
            Edit(_current.WithName(name.Length > 40 ? name.Substring(0, 40) : name));
            FlushSave();
        }

        public bool CanDeleteRoute => _allRoutes.Count > 1;

        public void DeleteRoute()
        {
            if (_allRoutes.Count <= 1) return;
            var gone = _current;
            _saveTimer.Stop();
            _store.Delete(gone.Id);
            _allRoutes.RemoveAll(r => r.Id == gone.Id);
            _current = _allRoutes[0];
            _savedCurrent = _current;
            _undo.Clear();
            _redo.Clear();
            Settings.ActiveRouteId = _current.Id;
            SaveSettings();
            RefreshAll();
            Editor.Load();
            Toast?.Invoke(this, Loc.F("Toast.RouteDeleted", gone.Name));
        }

        public void ResetRoute(StarterRoute starter)
        {
            var fresh = starter.Create(Layout, Language);
            Edit(_current.WithBindings(fresh.Bindings).WithLighting(fresh.Lighting));
        }

        public void ImportRoute(string path)
        {
            try
            {
                var p = ProfileStore.Import(path);
                p = p.WithName(UniqueName(p.Name));
                _store.Save(p);
                _allRoutes.Add(p);
                SwitchRoute(p.Id);
                var issues = ProfileValidator.Validate(p);
                Toast?.Invoke(this, ProfileValidator.CanWrite(issues) ? Loc.F("Toast.Imported", p.Name) : Loc.F("Toast.ImportedWithIssues", p.Name));
            }
            catch (Exception ex) when (ex is FormatException or System.IO.IOException or UnauthorizedAccessException)
            {
                Toast?.Invoke(this, Loc.F("Toast.ImportFailed", ex.Message));
            }
        }

        public void ExportRoute(string path)
        {
            try
            {
                FlushSave();
                ProfileStore.Export(_current, path);
                Toast?.Invoke(this, Loc.F("Toast.Exported", System.IO.Path.GetFileName(path)));
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                Toast?.Invoke(this, Loc.F("Toast.ExportFailed", ex.Message));
            }
        }

        public Profile? ProfileById(Guid id) => _allRoutes.FirstOrDefault(r => r.Id == id);

        private string UniqueName(string name)
        {
            string candidate = name;
            int n = 2;
            while (_allRoutes.Any(r => string.Equals(r.Name, candidate, StringComparison.CurrentCultureIgnoreCase)))
                candidate = $"{name} {n++}";
            return candidate;
        }

        // ------------------------------------------------------------ device + sync
        public DeviceRecord? DeviceRecord => Settings.Device;

        public SyncState Sync
        {
            get
            {
                if (!Device.CanWrite && !Device.IsTransferring)
                    return SyncState.NoDevice;
                var rec = Settings.Device;
                if (rec == null) return SyncState.Unknown;
                if (rec.PendingTransferUtc != null) return SyncState.Interrupted;
                if (rec.Fingerprint == ProfileSerializer.ConfigurationFingerprint(_current)) return SyncState.InSync;
                if (rec.RouteId == _current.Id) return SyncState.Unapplied;
                return SyncState.OtherRoute;
            }
        }

        public int ChangedCount => Slots.Count(s => s.IsChanged) + (LightingChanged ? 1 : 0);

        public bool LightingChanged => Settings.Device?.Snapshot is { } snap && snap.Lighting != _current.Lighting;

        public string SyncTitle => Sync switch
        {
            SyncState.NoDevice => Loc.T("Sync.NoDevice"),
            SyncState.Unknown => Loc.T("Sync.Unknown"),
            SyncState.InSync => Loc.T("Sync.InSync"),
            SyncState.Unapplied => ChangedCount == 1 ? Loc.T("Sync.UnappliedOne") : Loc.F("Sync.UnappliedMany", Math.Max(ChangedCount, 1)),
            SyncState.OtherRoute => Loc.F("Sync.OtherRoute", Settings.Device?.RouteName ?? "?"),
            SyncState.Interrupted => Loc.T("Sync.Interrupted"),
            _ => "",
        };

        public string SyncDetail
        {
            get
            {
                var rec = Settings.Device;
                switch (Sync)
                {
                    case SyncState.NoDevice:
                        return rec != null && rec.PendingTransferUtc == null
                            ? Loc.F("Sync.LastWritten", rec.RouteName, FormatWhen(rec.WrittenUtc))
                            : Loc.T("Sync.NoDeviceDetail");
                    case SyncState.Unknown: return Loc.T("Sync.UnknownDetail");
                    case SyncState.InSync: return rec != null ? Loc.F("Sync.InSyncDetail", FormatWhen(rec.WrittenUtc)) : "";
                    case SyncState.Unapplied: return Loc.T("Sync.UnappliedDetail");
                    case SyncState.OtherRoute: return Loc.T("Sync.OtherRouteDetail");
                    case SyncState.Interrupted: return Loc.T("Sync.InterruptedDetail");
                    default: return "";
                }
            }
        }

        public static string FormatWhen(DateTime utc)
        {
            var local = utc.ToLocalTime();
            var span = DateTime.Now - local;
            if (span.TotalMinutes < 1) return Loc.T("When.JustNow");
            if (span.TotalHours < 1) return Loc.F("When.Minutes", (int)span.TotalMinutes);
            if (local.Date == DateTime.Today) return Loc.F("When.Today", local.ToString("t"));
            return local.ToString("d") + " " + local.ToString("t");
        }

        public bool CanApply => Device.CanWrite && !IsApplying;

        private bool _isApplying;
        public bool IsApplying { get => _isApplying; private set { if (Set(ref _isApplying, value)) { Raise(nameof(CanApply)); } } }

        private double _applyProgress;
        public double ApplyProgress { get => _applyProgress; private set => Set(ref _applyProgress, value); }

        private string _applyStep = "";
        public string ApplyStep { get => _applyStep; private set => Set(ref _applyStep, value); }

        public IReadOnlyList<ValidationIssue> Issues { get; private set; } = Array.Empty<ValidationIssue>();
        public bool HasBlockingIssues => !ProfileValidator.CanWrite(Issues);

        /// <summary>True when the user should confirm before overwriting (first write from this computer, or another route is on the device).</summary>
        public bool NeedsOverwriteConfirmation => Settings.Device == null;

        public async Task<bool> ApplyAsync()
        {
            if (!CanApply) return false;
            FlushSave();
            Issues = ProfileValidator.Validate(_current);
            if (!ProfileValidator.CanWrite(Issues))
            {
                RefreshAll();
                var first = Issues.First(i => i.Severity == IssueSeverity.Error);
                if (first.Input.HasValue) SelectedInput = first.Input.Value;
                Toast?.Invoke(this, Loc.T("Toast.FixErrors"));
                return false;
            }

            var profile = _current;
            var previous = Settings.Device;
            bool includeLighting = _lightingPreviewed || previous?.Snapshot == null || previous.PendingTransferUtc != null || previous.Snapshot.Lighting != profile.Lighting;
            var packets = PacketBuilder.ForProfile(profile, includeLighting, commit: true, keyMapPasses: 2);

            // Remember that a transfer started; if the app dies midway we can tell the user next time.
            Settings.Device = new DeviceRecord
            {
                RouteId = previous?.RouteId ?? Guid.Empty,
                RouteName = previous?.RouteName ?? "",
                Fingerprint = previous?.Fingerprint ?? "",
                WrittenUtc = previous?.WrittenUtc ?? DateTime.MinValue,
                Snapshot = previous?.Snapshot,
                PendingTransferUtc = DateTime.UtcNow,
            };
            SaveSettings();

            IsApplying = true;
            ApplyProgress = 0;
            InputId? lastInput = null;
            var progress = new Progress<TransferProgress>(p =>
            {
                ApplyProgress = p.Fraction;
                var payload = p.Current?.Payload;
                if (payload != null && Enum.IsDefined(typeof(InputId), payload[0]))
                {
                    var input = (InputId)payload[0];
                    if (input != lastInput)
                    {
                        lastInput = input;
                        InputWritten?.Invoke(this, input);
                    }
                }
                ApplyStep = p.Current?.IsCommit == true ? Loc.T("Apply.Saving") : Loc.T("Apply.Writing");
            });

            var result = await Device.TransferAsync(packets, progress);
            IsApplying = false;
            WriteTransferLog(profile, result);

            if (result.Success)
            {
                if (includeLighting) _lightingPreviewed = false;
                Settings.Device = new DeviceRecord
                {
                    RouteId = profile.Id,
                    RouteName = profile.Name,
                    Fingerprint = ProfileSerializer.ConfigurationFingerprint(profile),
                    WrittenUtc = DateTime.UtcNow,
                    Snapshot = profile,
                    PendingTransferUtc = null,
                };
                SaveSettings();
                // Shortcuts follow the real keyboard; a simulated one must not touch the Start menu.
                try { if (!App.Simulate) AppShortcuts.Sync(profile, InputTitle); }
                catch (Exception ex) { Toast?.Invoke(this, Loc.F("Toast.ShortcutsFailed", ex.Message)); }
                RefreshAll();
                ApplySucceeded?.Invoke(this, EventArgs.Empty);
                return true;
            }

            SaveSettings();
            RefreshAll();
            string reason = result.Error is HidException hid && hid.IsDisconnect ? Loc.T("Apply.Disconnected") : result.Error?.Message ?? "";
            Toast?.Invoke(this, Loc.F("Toast.ApplyFailed", reason));
            return false;
        }

        /// <summary>Keep a plain-text record of the last transfer for troubleshooting (data folder, overwritten each time).</summary>
        private void WriteTransferLog(Profile profile, TransferResult result)
        {
            try
            {
                var lines = new List<string>
                {
                    $"PandaPad transfer {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                    $"route: {profile.Name} ({profile.Id})",
                    $"result: {(result.Success ? "success" : "FAILED " + result.Error?.Message)}, {result.PacketsSent}/{result.PacketsTotal} packets, commit={result.CommitSent}",
                    $"device: {Device.Interface?.DevicePath ?? (Device.IsSimulated ? "simulated" : "-")}",
                    "",
                };
                lines.AddRange(result.Log);
                System.IO.File.WriteAllLines(System.IO.Path.Combine(_root, "last-transfer.log"), lines);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        }

        /// <summary>Try a lighting mode on the keyboard without saving it (reverts when re-plugged).</summary>
        public async Task PreviewLightingAsync(LightingMode mode)
        {
            if (!Device.CanWrite) return;
            var r = await Device.TransferAsync(PacketBuilder.ForLighting(mode, save: false), null);
            if (r.Success)
            {
                // The keyboard now shows an unsaved mode: make sure the next Apply re-saves lighting.
                _lightingPreviewed = true;
                Toast?.Invoke(this, Loc.T("Toast.LightingPreview"));
            }
        }

        // ------------------------------------------------------------ physical press feedback
        public void OnRawInput(RawInputEvent e)
        {
            if (!Settings.ShowPressFeedback || !e.FromPandaPad) return;
            // Prefer what this computer last wrote; if that is unknown, assume the open route
            // (only used for on-screen feedback, never for anything that changes the keyboard).
            var known = Settings.Device is { PendingTransferUtc: null, Snapshot: { } snap } ? snap : _current;
            foreach (var input in PressMatcher.Match(known, e))
                Slots.First(s => s.Id == input).FirePressed();
        }

        // ------------------------------------------------------------ refresh
        private void RefreshDevice()
        {
            Raise(nameof(Sync));
            Raise(nameof(SyncTitle));
            Raise(nameof(SyncDetail));
            Raise(nameof(CanApply));
            Raise(nameof(DeviceStatusText));
            Raise(nameof(DeviceStatus));
            Raise(nameof(IsSimulated));
        }

        public DeviceStatus DeviceStatus => Device.Status;
        public bool IsSimulated => Device.IsSimulated;

        public string DeviceStatusText => Device.Status switch
        {
            DeviceStatus.Connected => Loc.T("Device.Connected"),
            DeviceStatus.Simulated => Loc.T("Device.Simulated"),
            DeviceStatus.NotConnected => Loc.T("Device.NotConnected"),
            DeviceStatus.Unsupported => Loc.T("Device.Unsupported"),
            DeviceStatus.Error => Loc.T("Device.Error"),
            _ => Loc.T("Device.Searching"),
        };

        public void RefreshAll()
        {
            Issues = ProfileValidator.Validate(_current);
            var snapshot = Settings.Device?.PendingTransferUtc == null ? Settings.Device?.Snapshot : null;
            foreach (var slot in Slots)
            {
                var b = _current[slot.Id];
                slot.Title = InputTitle(slot.Id);
                slot.IsAssigned = !b.IsEmpty;
                slot.Label = b.Label ?? (b.IsEmpty ? Loc.T("Slot.Unassigned") : ActionText.Short(b.Action, Layout, Language));
                slot.KindIcon = KindIcon(b.Action);
                slot.IsSelected = slot.Id == _selected;
                slot.IsChanged = snapshot != null && !snapshot[slot.Id].Action.Equals(b.Action);
                slot.HasError = Issues.Any(i => i.Input == slot.Id && i.Severity == IssueSeverity.Error);
            }

            Routes.Clear();
            foreach (var r in _allRoutes)
            {
                Routes.Add(new RouteItem(r.Id)
                {
                    Name = r.Name,
                    Summary = Loc.F("Route.Summary", r.AssignedCount),
                    IsActive = r.Id == _current.Id,
                    IsOnDevice = Settings.Device?.PendingTransferUtc == null && Settings.Device?.Fingerprint == ProfileSerializer.ConfigurationFingerprint(r),
                });
            }

            Raise(nameof(Current));
            Raise(nameof(RouteName));
            Raise(nameof(CanUndo));
            Raise(nameof(CanRedo));
            Raise(nameof(CanDeleteRoute));
            Raise(nameof(LightingMode));
            Raise(nameof(IsLightOff));
            Raise(nameof(IsLightReactive));
            Raise(nameof(IsLightCycle));
            Raise(nameof(ChangedCount));
            Raise(nameof(HasBlockingIssues));
            Raise(nameof(Layout));
            RefreshDevice();
            Editor.Refresh();
        }

        public string RouteName => _current.Name;
        public LightingMode LightingMode => _current.Lighting;
        public bool IsLightOff { get => LightingMode == LightingMode.Off; set { if (value) SetLighting(LightingMode.Off); } }
        public bool IsLightReactive { get => LightingMode == LightingMode.Reactive; set { if (value) SetLighting(LightingMode.Reactive); } }
        public bool IsLightCycle { get => LightingMode == LightingMode.Cycle; set { if (value) SetLighting(LightingMode.Cycle); } }

        public static string InputTitle(InputId id) => Loc.T("Input." + id);

        public static string KindIcon(InputAction a) => a switch
        {
            NoAction => "I.Plus",
            KeySequenceAction { Steps.Count: 1 } => "I.Keyboard",
            KeySequenceAction => "I.Text",
            MediaAction => "I.Music",
            MouseAction => "I.Mouse",
            LaunchAppAction => "I.Folder",
            _ => "I.None",
        };
    }
}

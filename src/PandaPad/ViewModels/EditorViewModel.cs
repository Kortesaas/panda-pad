using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Media;
using PandaPad.Core.Keys;
using PandaPad.Core.Model;
using PandaPad.Core.Storage;
using PandaPad.Core.Validation;
using PandaPad.Infrastructure;
using PandaPad.Localization;
using PandaPad.Services;

namespace PandaPad.ViewModels
{
    public enum EditorMode { Keys, Text, Media, Mouse, App, None }

    public sealed class StepItem
    {
        public int Index { get; init; }
        public int Number => Index + 1;
        public string Label { get; init; } = "";
        public KeyStroke Stroke { get; init; }
        public bool IsFirst { get; init; }
        public bool IsLast { get; init; }
    }

    public sealed class PickItem : ObservableObject
    {
        public object Value { get; init; } = null!;
        public string Name { get; init; } = "";
        public string Group { get; init; } = "";
        public string? Hint { get; init; }
        private bool _isCurrent;
        public bool IsCurrent { get => _isCurrent; set => Set(ref _isCurrent, value); }
    }

    public sealed class KnobPreset
    {
        public string Name { get; init; } = "";
        public string Icon { get; init; } = "I.Music";
        public InputAction Left { get; init; } = NoAction.Instance;
        public InputAction Press { get; init; } = NoAction.Instance;
        public InputAction Right { get; init; } = NoAction.Instance;
    }

    /// <summary>Context-sensitive editor for the selected input.</summary>
    public sealed class EditorViewModel : ObservableObject
    {
        private readonly MainViewModel _main;
        private KeyRecorder? _recorder;
        private bool _recordAppend;
        private bool _loading;

        public ObservableCollection<StepItem> Steps { get; } = new();
        public ObservableCollection<PickItem> MediaItems { get; } = new();
        public ObservableCollection<PickItem> MouseItems { get; } = new();
        public ObservableCollection<PickItem> KeyItems { get; } = new();
        public ObservableCollection<PickItem> SavedMacros { get; } = new();
        public ObservableCollection<KnobPreset> KnobPresets { get; } = new();
        public ObservableCollection<string> IssueTexts { get; } = new();

        public EditorViewModel(MainViewModel main)
        {
            _main = main;
        }

        public void AttachRecorder(KeyRecorder recorder)
        {
            _recorder = recorder;
            recorder.ChordChanged += s => LiveChord = KeyCatalog.ChordLabel(s, _main.Layout, _main.Language);
            recorder.ChordCaptured += OnChordCaptured;
            recorder.Stopped += () => { IsRecording = false; LiveChord = ""; };
        }

        private InputId Input => _main.SelectedInput;
        private Binding Binding => _main.Current[Input];

        // ------------------------------------------------------------ header
        public string Title => MainViewModel.InputTitle(Input);
        public string KindText => ActionText.KindName(Binding.Action, _main.Language);
        public Color HoldColor => MainViewModel.HoldColors[Input];
        public bool IsKnob => Input.IsKnob();
        public bool IsAssigned => !Binding.IsEmpty;
        public string Summary => Binding.IsEmpty ? Loc.T("Editor.NothingAssigned") : ActionText.Short(Binding.Action, _main.Layout, _main.Language);
        public string KnobGlyph => Input switch { InputId.KnobLeft => "I.RotateLeft", InputId.KnobRight => "I.RotateRight", _ => "I.Press" };

        private string _label = "";
        public string LabelText
        {
            get => _label;
            set
            {
                if (!Set(ref _label, value ?? "") || _loading) return;
                _main.EditBinding(Input, Binding.WithLabel(_label.Length > ProfileValidator.MaxLabelLength ? _label.Substring(0, ProfileValidator.MaxLabelLength) : _label));
            }
        }

        // ------------------------------------------------------------ mode
        private EditorMode _mode = EditorMode.Keys;
        public EditorMode Mode
        {
            get => _mode;
            set
            {
                if (!Set(ref _mode, value)) return;
                StopRecording();
                RaiseModeFlags();
            }
        }

        public bool IsKeysMode { get => Mode == EditorMode.Keys; set { if (value) Mode = EditorMode.Keys; } }
        public bool IsTextMode { get => Mode == EditorMode.Text; set { if (value) Mode = EditorMode.Text; } }
        public bool IsMediaMode { get => Mode == EditorMode.Media; set { if (value) Mode = EditorMode.Media; } }
        public bool IsMouseMode { get => Mode == EditorMode.Mouse; set { if (value) Mode = EditorMode.Mouse; } }
        public bool IsAppMode { get => Mode == EditorMode.App; set { if (value) Mode = EditorMode.App; } }

        private void RaiseModeFlags()
        {
            Raise(nameof(IsKeysMode));
            Raise(nameof(IsTextMode));
            Raise(nameof(IsMediaMode));
            Raise(nameof(IsMouseMode));
            Raise(nameof(IsAppMode));
        }

        private static EditorMode ModeFor(InputAction action, KeyLayout layout) => action switch
        {
            KeySequenceAction seq when seq.Steps.Count > 1 && ActionText.AsText(seq, layout) != null => EditorMode.Text,
            KeySequenceAction => EditorMode.Keys,
            MediaAction => EditorMode.Media,
            MouseAction => EditorMode.Mouse,
            LaunchAppAction => EditorMode.App,
            _ => EditorMode.Keys,
        };

        /// <summary>Called when the selection changes: pick the right tab for the assignment.</summary>
        public void Load()
        {
            StopRecording();
            _mode = ModeFor(Binding.Action, _main.Layout);
            RaiseModeFlags();
            Raise(nameof(Mode));
            Refresh();
        }

        /// <summary>Re-read the binding into the editor fields.</summary>
        public void Refresh()
        {
            _loading = true;
            try
            {
                _label = Binding.Label ?? "";
                Raise(nameof(LabelText));
                RefreshSteps();
                RefreshText();
                RefreshMedia();
                RefreshMouse();
                RefreshApp();
                RefreshKeys();
                RefreshMacros();
                RefreshKnobPresets();
                IssueTexts.Clear();
                foreach (var issue in _main.Issues.Where(i => i.Input == Input))
                    IssueTexts.Add(Loc.F("Issue." + issue.Code, issue.Value));
                Raise(nameof(Title));
                Raise(nameof(KindText));
                Raise(nameof(HoldColor));
                Raise(nameof(IsKnob));
                Raise(nameof(IsAssigned));
                Raise(nameof(Summary));
                Raise(nameof(KnobGlyph));
                Raise(nameof(HasIssues));
            }
            finally
            {
                _loading = false;
            }
        }

        public bool HasIssues => IssueTexts.Count > 0;

        // ------------------------------------------------------------ keys / sequence
        private IReadOnlyList<KeyStroke> CurrentSteps => Binding.Action is KeySequenceAction seq ? seq.Steps : Array.Empty<KeyStroke>();

        private void RefreshSteps()
        {
            Steps.Clear();
            var steps = Mode == EditorMode.Keys || Binding.Action is KeySequenceAction ? CurrentSteps : Array.Empty<KeyStroke>();
            for (int i = 0; i < steps.Count; i++)
                Steps.Add(new StepItem { Index = i, Stroke = steps[i], Label = KeyCatalog.ChordLabel(steps[i], _main.Layout, _main.Language), IsFirst = i == 0, IsLast = i == steps.Count - 1 });
            Raise(nameof(HasSteps));
            Raise(nameof(CanAddStep));
            Raise(nameof(StepCountText));
            Raise(nameof(IsSequence));
        }

        public bool HasSteps => Steps.Count > 0;
        public bool IsSequence => Steps.Count > 1;
        public bool CanAddStep => Steps.Count < DeviceLimits.MaxSequenceSteps;
        public string StepCountText => Loc.F("Editor.StepCount", Steps.Count, DeviceLimits.MaxSequenceSteps);

        private void SetSteps(IEnumerable<KeyStroke> steps)
        {
            var list = steps.Take(DeviceLimits.MaxSequenceSteps).ToList();
            _main.EditBinding(Input, Binding.WithAction(list.Count == 0 ? NoAction.Instance : new KeySequenceAction(list)));
        }

        /// <summary>A completely new action: a custom label would describe the old one, so it is dropped.</summary>
        private void ReplaceAction(InputAction action) => _main.EditBinding(Input, new Binding(action));

        public void RemoveStep(int index)
        {
            var list = CurrentSteps.ToList();
            if (index < 0 || index >= list.Count) return;
            list.RemoveAt(index);
            SetSteps(list);
        }

        public void MoveStep(int index, int delta)
        {
            var list = CurrentSteps.ToList();
            int target = index + delta;
            if (index < 0 || index >= list.Count || target < 0 || target >= list.Count) return;
            (list[index], list[target]) = (list[target], list[index]);
            SetSteps(list);
        }

        private bool _isRecording;
        public bool IsRecording { get => _isRecording; private set { if (Set(ref _isRecording, value)) Raise(nameof(RecordHint)); } }

        private string _liveChord = "";
        public string LiveChord { get => _liveChord; private set => Set(ref _liveChord, value); }

        public string RecordHint => IsRecording
            ? (_recordAppend ? Loc.T("Editor.RecordingSequence") : Loc.T("Editor.RecordingShortcut"))
            : Loc.T("Editor.RecordIdle");

        /// <summary>Start recording. append=false replaces with one chord; append=true adds chords until stopped or full.</summary>
        public void StartRecording(bool append)
        {
            if (_recorder == null) return;
            if (append && !CanAddStep) return;
            _recordAppend = append;
            if (_recorder.Start())
            {
                IsRecording = true;
                LiveChord = "";
                Raise(nameof(RecordHint));
            }
        }

        public void StopRecording() => _recorder?.Stop();

        private void OnChordCaptured(KeyStroke stroke)
        {
            if (!IsRecording) return;
            if (_recordAppend)
            {
                var list = CurrentSteps.ToList();
                list.Add(stroke);
                SetSteps(list);
                if (list.Count >= DeviceLimits.MaxSequenceSteps)
                    StopRecording();
            }
            else
            {
                StopRecording();
                ReplaceAction(new KeySequenceAction(stroke));
            }
            LiveChord = "";
        }

        // ------------------------------------------------------------ key picker (manual entry)
        private string _keySearch = "";
        public string KeySearch { get => _keySearch; set { if (Set(ref _keySearch, value ?? "")) RefreshKeys(); } }

        public bool ModCtrl { get; set; }
        public bool ModShift { get; set; }
        public bool ModAlt { get; set; }
        public bool ModAltGr { get; set; }
        public bool ModWin { get; set; }

        private Modifiers PickerModifiers =>
            (ModCtrl ? Modifiers.LeftCtrl : 0) | (ModShift ? Modifiers.LeftShift : 0) | (ModAlt ? Modifiers.LeftAlt : 0) |
            (ModAltGr ? Modifiers.RightAlt : 0) | (ModWin ? Modifiers.LeftWin : 0);

        private void RefreshKeys()
        {
            KeyItems.Clear();
            string q = _keySearch.Trim();
            foreach (var key in KeyCatalog.All.Where(k => k.Category != KeyCategory.Modifier).OrderBy(k => (int)k.Category).ThenBy(k => k.Usage))
            {
                string name = KeyCatalog.Label(key.Usage, _main.Layout, _main.Language);
                string alt = _main.Language == UiLanguage.German ? key.EnglishName : key.GermanName;
                if (q.Length > 0 && name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) < 0 && alt.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) < 0)
                    continue;
                KeyItems.Add(new PickItem { Value = key.Usage, Name = name, Group = Loc.T("KeyCat." + key.Category) });
            }
        }

        /// <summary>Add (or replace with) a chord built from the picker.</summary>
        public void PickKey(byte usage, bool append)
        {
            var stroke = new KeyStroke(PickerModifiers, usage);
            if (append && Binding.Action is KeySequenceAction && CanAddStep)
                SetSteps(CurrentSteps.Concat(new[] { stroke }));
            else
                ReplaceAction(new KeySequenceAction(stroke));
        }

        // ------------------------------------------------------------ text
        private string _text = "";
        public string TextValue
        {
            get => _text;
            set
            {
                if (!Set(ref _text, value ?? "") || _loading) return;
                ApplyText();
            }
        }

        private string _textError = "";
        public string TextError { get => _textError; private set { if (Set(ref _textError, value)) Raise(nameof(HasTextError)); } }
        public bool HasTextError => TextError.Length > 0;
        public string TextLayoutNote => Loc.F("Editor.TextLayout", _main.Layout == KeyLayout.German ? Loc.T("Layout.German") : Loc.T("Layout.US"));

        private void RefreshText()
        {
            _text = Binding.Action is KeySequenceAction seq ? ActionText.AsText(seq, _main.Layout) ?? "" : "";
            TextError = "";
            Raise(nameof(TextValue));
            Raise(nameof(TextLayoutNote));
        }

        private void ApplyText()
        {
            if (_text.Length > DeviceLimits.MaxSequenceSteps)
            {
                TextError = Loc.F("Editor.TextTooLong", DeviceLimits.MaxSequenceSteps);
                return;
            }
            var chords = new List<KeyStroke>();
            foreach (char c in _text)
            {
                var chord = KeyCatalog.ChordFor(c, _main.Layout);
                if (chord == null)
                {
                    TextError = Loc.F("Editor.TextUnsupported", c);
                    return;
                }
                chords.Add(chord.Value);
            }
            TextError = "";
            ReplaceAction(chords.Count == 0 ? NoAction.Instance : new KeySequenceAction(chords));
        }

        // ------------------------------------------------------------ media
        private string _mediaSearch = "";
        public string MediaSearch { get => _mediaSearch; set { if (Set(ref _mediaSearch, value ?? "")) RefreshMedia(); } }

        private void RefreshMedia()
        {
            MediaItems.Clear();
            ushort current = Binding.Action is MediaAction m ? m.Usage : (ushort)0;
            foreach (var info in ActionCatalog.Media)
            {
                string name = info.Name(_main.Language);
                if (_mediaSearch.Length > 0 && name.IndexOf(_mediaSearch, StringComparison.CurrentCultureIgnoreCase) < 0)
                    continue;
                MediaItems.Add(new PickItem { Value = info.Usage, Name = name, Group = Loc.T("MediaGroup." + info.Group), IsCurrent = info.Usage == current });
            }
        }

        public void PickMedia(ushort usage) => ReplaceAction(new MediaAction(usage));

        // ------------------------------------------------------------ mouse
        private void RefreshMouse()
        {
            MouseItems.Clear();
            var current = Binding.Action as MouseAction;
            foreach (var preset in ActionCatalog.Mouse)
                MouseItems.Add(new PickItem { Value = preset.Action, Name = preset.Name(_main.Language), IsCurrent = current != null && preset.Action.Equals(current) });
        }

        public void PickMouse(MouseAction action) => ReplaceAction(action);

        // ------------------------------------------------------------ open app
        private void RefreshApp()
        {
            Raise(nameof(HasApp));
            Raise(nameof(AppName));
            Raise(nameof(AppPath));
            Raise(nameof(AppHotkeyNote));
        }

        public bool HasApp => Binding.Action is LaunchAppAction;
        public string AppName => Binding.Action is LaunchAppAction a ? a.DisplayName : "";
        public string AppPath => Binding.Action is LaunchAppAction a ? a.Path : "";
        public string AppHotkeyNote => Loc.F("Editor.AppHotkey", KeyCatalog.ChordLabel(AppHotkeys.For(Input), _main.Layout, _main.Language));

        public void PickApp(string path) => ReplaceAction(new LaunchAppAction(path));

        // ------------------------------------------------------------ saved macros
        private void RefreshMacros()
        {
            SavedMacros.Clear();
            foreach (var m in _main.Settings.Macros)
                SavedMacros.Add(new PickItem
                {
                    Value = m,
                    Name = m.Name,
                    Hint = string.Join(" › ", m.Steps.Select(s => KeyCatalog.ChordLabel(s, _main.Layout, _main.Language))),
                });
            Raise(nameof(HasSavedMacros));
        }

        public bool HasSavedMacros => SavedMacros.Count > 0;

        public void SaveAsMacro(string name)
        {
            if (Binding.Action is not KeySequenceAction seq || string.IsNullOrWhiteSpace(name)) return;
            _main.Settings.Macros.Add(new SavedMacro { Name = name.Trim(), Steps = seq.Steps.ToArray() });
            _main.SaveSettings();
            RefreshMacros();
        }

        public void UseMacro(SavedMacro macro)
        {
            _main.EditBinding(Input, new Binding(new KeySequenceAction(macro.Steps), Binding.Label ?? macro.Name));
        }

        public void DeleteMacro(SavedMacro macro)
        {
            _main.Settings.Macros.Remove(macro);
            _main.SaveSettings();
            RefreshMacros();
        }

        // ------------------------------------------------------------ knob presets
        private void RefreshKnobPresets()
        {
            if (KnobPresets.Count > 0 && _presetLanguage == _main.Language && _presetLayout == _main.Layout) return;
            _presetLanguage = _main.Language;
            _presetLayout = _main.Layout;
            KnobPresets.Clear();
            var z = KeyCatalog.ChordFor('z', _main.Layout)!.Value.Usage;
            var y = KeyCatalog.ChordFor('y', _main.Layout)!.Value.Usage;
            KnobPresets.Add(new KnobPreset { Name = Loc.T("Knob.Volume"), Icon = "I.Music", Left = new MediaAction(0xEA), Press = new MediaAction(0xE2), Right = new MediaAction(0xE9) });
            KnobPresets.Add(new KnobPreset { Name = Loc.T("Knob.Tracks"), Icon = "I.Music", Left = new MediaAction(0xB6), Press = new MediaAction(0xCD), Right = new MediaAction(0xB5) });
            KnobPresets.Add(new KnobPreset { Name = Loc.T("Knob.Scroll"), Icon = "I.Mouse", Left = MouseAction.Scroll(1), Press = MouseAction.Click(MouseButtons.Middle), Right = MouseAction.Scroll(-1) });
            KnobPresets.Add(new KnobPreset { Name = Loc.T("Knob.Zoom"), Icon = "I.Search", Left = MouseAction.Scroll(-1, Modifiers.LeftCtrl), Press = KeySequenceAction.Single(Modifiers.LeftCtrl, 0x27), Right = MouseAction.Scroll(1, Modifiers.LeftCtrl) });
            KnobPresets.Add(new KnobPreset { Name = Loc.T("Knob.UndoRedo"), Icon = "I.Undo", Left = KeySequenceAction.Single(Modifiers.LeftCtrl, z), Press = KeySequenceAction.Single(Modifiers.LeftCtrl, 0x16), Right = KeySequenceAction.Single(Modifiers.LeftCtrl, y) });
            KnobPresets.Add(new KnobPreset { Name = Loc.T("Knob.Brightness"), Icon = "I.Light", Left = new MediaAction(0x70), Press = new MediaAction(0xCD), Right = new MediaAction(0x6F) });
        }

        private UiLanguage? _presetLanguage;
        private KeyLayout? _presetLayout;

        public void ApplyKnobPreset(KnobPreset preset) => _main.ApplyKnobPreset(preset.Left, preset.Press, preset.Right);
    }
}

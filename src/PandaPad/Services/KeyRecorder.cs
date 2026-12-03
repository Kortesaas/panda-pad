using System;
using System.Collections.Generic;
using System.Windows.Threading;
using PandaPad.Core.Hardware;
using PandaPad.Core.Keys;
using PandaPad.Core.Model;

namespace PandaPad.Services
{
    /// <summary>
    /// Records key combinations from the computer's keyboard using Raw Input (no global
    /// hook). While recording, the window registers keyboard raw input with
    /// RIDEV_NOLEGACY | RIDEV_NOHOTKEYS, so shortcuts such as Win+E or Alt+F4 are captured
    /// instead of being executed. Keys are identified by scan code (physical position),
    /// which is exactly what the PandaPad stores; labels come from the layout afterwards.
    /// Events from the PandaPad itself are ignored.
    /// </summary>
    public sealed class KeyRecorder : IDisposable
    {
        private readonly DispatcherTimer _timeout;
        private readonly HashSet<byte> _down = new();
        private Modifiers _chordMods;
        private byte _chordKey;
        private bool _chordHasKey;
        private bool _active;

        public bool IsRecording => _active;

        /// <summary>Raised before recording starts: the window switches raw input to capture mode.</summary>
        public event Action? Starting;

        /// <summary>Raised after recording ends: the window restores normal input.</summary>
        public event Action? Stopped;

        /// <summary>A complete chord was captured (all keys released).</summary>
        public event Action<KeyStroke>? ChordCaptured;

        /// <summary>The chord currently held, for live display.</summary>
        public event Action<KeyStroke>? ChordChanged;

        public KeyRecorder(Dispatcher dispatcher)
        {
            _timeout = new DispatcherTimer(TimeSpan.FromSeconds(12), DispatcherPriority.Normal, (_, _) => Stop(), dispatcher);
            _timeout.Stop();
        }

        public bool Start()
        {
            if (_active)
                return true;
            _down.Clear();
            ResetChord();
            _active = true;
            Starting?.Invoke();
            _timeout.Start();
            return true;
        }

        public void Stop()
        {
            _timeout.Stop();
            if (!_active)
                return;
            _active = false;
            Stopped?.Invoke();
        }

        private void ResetChord()
        {
            _chordMods = Modifiers.None;
            _chordKey = 0;
            _chordHasKey = false;
        }

        /// <summary>Feed a decoded WM_INPUT keyboard event. Returns true when it was consumed.</summary>
        public bool Feed(RawInputEvent e)
        {
            if (!_active || e.Kind != RawInputKind.Keyboard || e.FromPandaPad)
                return false;
            if (e.MakeCode == 0 || e.MakeCode == 0xFF || e.VirtualKey == 0xFF)
                return true; // fake/overrun codes (e.g. the E1 Pause prefix)
            byte usage = ScanCodes.ToUsage(e.MakeCode, e.Extended);
            if (usage == 0)
                return true;

            _timeout.Stop();
            _timeout.Start();

            if (!e.KeyUp)
            {
                if (!_down.Add(usage))
                    return true; // auto-repeat
                if (ScanCodes.IsModifierUsage(usage))
                    _chordMods |= ScanCodes.ModifierForUsage(usage);
                else
                {
                    _chordKey = usage;
                    _chordHasKey = true;
                }
                ChordChanged?.Invoke(new KeyStroke(Normalize(_chordMods), _chordKey));
            }
            else
            {
                _down.Remove(usage);
                if (_down.Count == 0 && (_chordHasKey || _chordMods != Modifiers.None))
                {
                    var stroke = new KeyStroke(Normalize(_chordMods), _chordKey);
                    ResetChord();
                    ChordCaptured?.Invoke(stroke);
                }
            }
            return true;
        }

        /// <summary>AltGr arrives as a synthetic left Ctrl plus right Alt: keep only the AltGr.</summary>
        private static Modifiers Normalize(Modifiers m) =>
            (m & Modifiers.RightAlt) != 0 ? m & ~Modifiers.LeftCtrl : m;

        public void Dispose() => Stop();
    }
}

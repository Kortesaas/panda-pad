using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using PandaPad.Core.Keys;
using PandaPad.Core.Model;

namespace PandaPad.Services
{
    /// <summary>
    /// Records key combinations from the computer's own keyboard. Uses a low-level
    /// keyboard hook only while recording, so shortcuts like Alt+Tab or Win+E are
    /// captured instead of being executed. Keys are identified by scan code (their
    /// physical position), which is exactly what the PandaPad stores; labels are
    /// derived from the layout afterwards. The hook is always removed on Stop,
    /// after a timeout, and when the app exits.
    /// </summary>
    public sealed class KeyRecorder : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
        private const int LLKHF_EXTENDED = 0x01, LLKHF_INJECTED = 0x10;

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public int vkCode, scanCode, flags, time;
            public IntPtr dwExtraInfo;
        }

        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string? name);

        private readonly HookProc _proc;
        private readonly Dispatcher _dispatcher;
        private readonly DispatcherTimer _timeout;
        private IntPtr _hook = IntPtr.Zero;
        private readonly HashSet<byte> _down = new();
        private Modifiers _chordMods;
        private byte _chordKey;
        private bool _chordHasKey;

        public bool IsRecording => _hook != IntPtr.Zero;

        /// <summary>A complete chord was captured (all keys released).</summary>
        public event Action<KeyStroke>? ChordCaptured;

        /// <summary>The chord currently held, for live display.</summary>
        public event Action<KeyStroke>? ChordChanged;

        public event Action? Stopped;

        public KeyRecorder(Dispatcher dispatcher)
        {
            _proc = Hook;
            _dispatcher = dispatcher;
            _timeout = new DispatcherTimer(TimeSpan.FromSeconds(12), DispatcherPriority.Normal, (_, _) => Stop(), dispatcher);
            _timeout.Stop();
        }

        public bool Start()
        {
            if (IsRecording)
                return true;
            _down.Clear();
            ResetChord();
            using var module = System.Diagnostics.Process.GetCurrentProcess().MainModule;
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(module?.ModuleName), 0);
            if (_hook == IntPtr.Zero)
                return false;
            _timeout.Start();
            return true;
        }

        public void Stop()
        {
            _timeout.Stop();
            if (_hook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
                Stopped?.Invoke();
            }
        }

        private void ResetChord()
        {
            _chordMods = Modifiers.None;
            _chordKey = 0;
            _chordHasKey = false;
        }

        private IntPtr Hook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0 || _hook == IntPtr.Zero)
                return CallNextHookEx(_hook, nCode, wParam, lParam);

            var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if ((data.flags & LLKHF_INJECTED) != 0)
                return CallNextHookEx(_hook, nCode, wParam, lParam);

            int msg = wParam.ToInt32();
            bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
            bool up = msg is WM_KEYUP or WM_SYSKEYUP;
            bool extended = (data.flags & LLKHF_EXTENDED) != 0;
            byte usage = ScanCodes.ToUsage(data.scanCode, extended);

            // Right Alt on layouts with AltGr also produces a fake left Ctrl (scan 0x1D, not extended, same timestamp).
            if (usage == 0xE0 && data.vkCode == 0xA2 && (data.scanCode & 0x200) != 0)
                return (IntPtr)1;

            if (usage != 0)
            {
                _dispatcher.BeginInvoke(new Action(() => Process(usage, down, up)));
            }
            // Swallow everything while recording so the combination is not executed.
            return (IntPtr)1;
        }

        private void Process(byte usage, bool down, bool up)
        {
            if (!IsRecording)
                return;
            _timeout.Stop();
            _timeout.Start();

            if (down)
            {
                _down.Add(usage);
                if (ScanCodes.IsModifierUsage(usage))
                {
                    _chordMods |= ScanCodes.ModifierForUsage(usage);
                }
                else
                {
                    _chordKey = usage;
                    _chordHasKey = true;
                }
                ChordChanged?.Invoke(new KeyStroke(_chordMods, _chordKey));
            }
            else if (up)
            {
                _down.Remove(usage);
                if (_down.Count == 0 && (_chordHasKey || _chordMods != Modifiers.None))
                {
                    var stroke = new KeyStroke(_chordMods, _chordKey);
                    ResetChord();
                    ChordCaptured?.Invoke(stroke);
                }
            }
        }

        public void Dispose() => Stop();
    }
}

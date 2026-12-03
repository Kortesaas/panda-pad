using System;
using System.IO;
using System.Windows.Forms;
using PandaPad.Core.Hardware;

namespace PandaPad.Diag
{
    /// <summary>
    /// Read-only observer: prints every keyboard/mouse/consumer event that originates
    /// from the PandaPad (VID 1189 / PID 8890). Uses a hidden window + Raw Input with
    /// RIDEV_INPUTSINK so it works in the background. Never blocks or alters input.
    /// </summary>
    internal sealed class Listener : NativeWindow, IDisposable
    {
        private readonly TextWriter _log;
        private readonly bool _all;
        private readonly DateTime _start = DateTime.Now;

        public Listener(TextWriter log, bool all)
        {
            _log = log;
            _all = all;
            CreateHandle(new CreateParams { Caption = "PandaPad.Diag listener" });
            if (!RawInput.Register(Handle, background: true))
                throw new InvalidOperationException("RegisterRawInputDevices failed.");
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == RawInput.WM_INPUT)
            {
                var e = RawInput.Decode(m.LParam);
                if (e != null && (e.FromPandaPad || _all))
                {
                    // Skip pure mouse-move noise from other mice.
                    if (!(e.Kind == RawInputKind.Mouse && !e.FromPandaPad && e.ButtonFlags == 0))
                    {
                        string iface = e.DeviceName.IndexOf("mi_", StringComparison.OrdinalIgnoreCase) is int idx and >= 0
                            ? e.DeviceName.Substring(idx, Math.Min(10, e.DeviceName.Length - idx)).Split('#')[0]
                            : "?";
                        string line = $"{(DateTime.Now - _start).TotalSeconds,8:0.000}s {(e.FromPandaPad ? "PAD" : "other"),-5} {iface,-10} {e}{KeyName(e)}";
                        _log.WriteLine(line);
                        _log.Flush();
                    }
                }
            }
            base.WndProc(ref m);
        }

        private static string KeyName(RawInputEvent e)
        {
            if (e.Kind != RawInputKind.Keyboard)
                return "";
            try { return "  (" + (Keys)e.VirtualKey + ")"; }
            catch { return ""; }
        }

        public void Dispose() => DestroyHandle();
    }
}

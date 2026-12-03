using System.Collections.Generic;
using System.Linq;
using PandaPad.Core.Hardware;
using PandaPad.Core.Keys;
using PandaPad.Core.Model;

namespace PandaPad.Core.Device
{
    /// <summary>
    /// Works out which physical input most likely produced a raw input event, given
    /// the configuration known to be on the keyboard. Used only for the visual "you
    /// pressed this hold" feedback; ambiguous matches light up every candidate.
    /// </summary>
    public static class PressMatcher
    {
        public static IReadOnlyList<InputId> Match(Profile onDevice, RawInputEvent e)
        {
            if (!e.FromPandaPad)
                return new InputId[0];

            switch (e.Kind)
            {
                case RawInputKind.Keyboard:
                {
                    if (e.KeyUp)
                        return new InputId[0];
                    byte usage = ScanCodes.ToUsage(e.MakeCode, e.Extended);
                    if (usage == 0 || ScanCodes.IsModifierUsage(usage))
                        return new InputId[0];
                    // A sequence announces itself with its first chord's key.
                    return Inputs.All.Where(i => (onDevice[i].Action is KeySequenceAction seq && seq.Steps.Count > 0 && seq.Steps[0].Usage == usage) ||
                                                 (onDevice[i].Action is LaunchAppAction && AppHotkeys.For(i).Usage == usage)).ToList();
                }
                case RawInputKind.Hid:
                {
                    // Consumer report on this device: [report id 2][usage lo][usage hi]
                    if (e.HidReport.Length < 3)
                        return new InputId[0];
                    ushort usage = (ushort)(e.HidReport[1] | (e.HidReport[2] << 8));
                    if (usage == 0)
                        return new InputId[0];
                    return Inputs.All.Where(i => onDevice[i].Action is MediaAction m && m.Usage == usage).ToList();
                }
                case RawInputKind.Mouse:
                {
                    const ushort downMask = 0x0001 | 0x0004 | 0x0010 | 0x0040 | 0x0100; // L, R, M, X1, X2 down
                    bool wheel = (e.ButtonFlags & 0x0400) != 0;
                    bool buttonDown = (e.ButtonFlags & downMask) != 0;
                    bool move = e.LastX != 0 || e.LastY != 0;
                    if (!wheel && !buttonDown && !move)
                        return new InputId[0];
                    return Inputs.All.Where(i =>
                    {
                        if (onDevice[i].Action is not MouseAction m) return false;
                        if (wheel) return m.Wheel != 0 && (m.Wheel > 0) == (e.WheelDelta > 0);
                        if (buttonDown) return m.Buttons != MouseButtons.None;
                        return (m.DeltaX != 0 || m.DeltaY != 0) && m.Buttons == MouseButtons.None;
                    }).ToList();
                }
                default:
                    return new InputId[0];
            }
        }
    }
}

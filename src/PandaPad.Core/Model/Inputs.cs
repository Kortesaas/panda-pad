using System;
using System.Collections.Generic;

namespace PandaPad.Core.Model
{
    /// <summary>
    /// The nine physical inputs of the PandaPad. The numeric values are the key
    /// numbers used by the device protocol (verified on hardware: keys are
    /// numbered row-major from the top-left hold, the knob uses 13/14/15).
    /// </summary>
    public enum InputId : byte
    {
        Key1 = 1, // top left    – yellow hold
        Key2 = 2, // top center  – green pocket
        Key3 = 3, // top right   – orange hold
        Key4 = 4, // bottom left – blue triangle
        Key5 = 5, // bottom center – red pocket
        Key6 = 6, // bottom right – purple hold
        KnobLeft = 13,  // rotate counter-clockwise
        KnobPress = 14, // press
        KnobRight = 15, // rotate clockwise
    }

    public static class Inputs
    {
        /// <summary>All inputs in a stable, natural order (keys row-major, then knob CCW/press/CW).</summary>
        public static readonly IReadOnlyList<InputId> All = new[]
        {
            InputId.Key1, InputId.Key2, InputId.Key3,
            InputId.Key4, InputId.Key5, InputId.Key6,
            InputId.KnobLeft, InputId.KnobPress, InputId.KnobRight,
        };

        public static bool IsKnob(this InputId id) => id is InputId.KnobLeft or InputId.KnobPress or InputId.KnobRight;

        /// <summary>Stable identifier used in profile files.</summary>
        public static string ToKey(this InputId id) => id switch
        {
            InputId.Key1 => "key1",
            InputId.Key2 => "key2",
            InputId.Key3 => "key3",
            InputId.Key4 => "key4",
            InputId.Key5 => "key5",
            InputId.Key6 => "key6",
            InputId.KnobLeft => "knobLeft",
            InputId.KnobPress => "knobPress",
            InputId.KnobRight => "knobRight",
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        };

        public static bool TryParse(string key, out InputId id)
        {
            foreach (var candidate in All)
            {
                if (string.Equals(candidate.ToKey(), key, StringComparison.OrdinalIgnoreCase))
                {
                    id = candidate;
                    return true;
                }
            }
            id = default;
            return false;
        }
    }

    /// <summary>HID keyboard modifier bitmask (standard HID boot layout, verified on hardware).</summary>
    [Flags]
    public enum Modifiers : byte
    {
        None = 0,
        LeftCtrl = 0x01,
        LeftShift = 0x02,
        LeftAlt = 0x04,
        LeftWin = 0x08,
        RightCtrl = 0x10,
        RightShift = 0x20,
        RightAlt = 0x40, // AltGr on German layouts
        RightWin = 0x80,
    }

    public static class ModifierExtensions
    {
        public static bool HasCtrl(this Modifiers m) => (m & (Modifiers.LeftCtrl | Modifiers.RightCtrl)) != 0;
        public static bool HasShift(this Modifiers m) => (m & (Modifiers.LeftShift | Modifiers.RightShift)) != 0;
        public static bool HasAlt(this Modifiers m) => (m & Modifiers.LeftAlt) != 0;
        public static bool HasAltGr(this Modifiers m) => (m & Modifiers.RightAlt) != 0;
        public static bool HasWin(this Modifiers m) => (m & (Modifiers.LeftWin | Modifiers.RightWin)) != 0;
    }

    /// <summary>Lighting modes offered by the firmware (verified 2026-12-03; values 3–8 do nothing).</summary>
    public enum LightingMode : byte
    {
        Off = 0,
        Reactive = 1, // the pressed key fades in and keeps animating until another key is pressed
        Cycle = 2,
    }
}

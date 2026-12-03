using System;
using System.Collections.Generic;
using System.Linq;

namespace PandaPad.Core.Model
{
    /// <summary>One chord: modifiers held while a key (HID usage) is tapped. Usage 0 = modifiers only.</summary>
    public readonly struct KeyStroke : IEquatable<KeyStroke>
    {
        public Modifiers Modifiers { get; }
        public byte Usage { get; }

        public KeyStroke(Modifiers modifiers, byte usage)
        {
            Modifiers = modifiers;
            Usage = usage;
        }

        public bool IsEmpty => Modifiers == Modifiers.None && Usage == 0;

        public bool Equals(KeyStroke other) => Modifiers == other.Modifiers && Usage == other.Usage;
        public override bool Equals(object? obj) => obj is KeyStroke k && Equals(k);
        public override int GetHashCode() => ((int)Modifiers << 8) | Usage;
        public static bool operator ==(KeyStroke a, KeyStroke b) => a.Equals(b);
        public static bool operator !=(KeyStroke a, KeyStroke b) => !a.Equals(b);
        public override string ToString() => $"{Modifiers}+0x{Usage:X2}";
    }

    [Flags]
    public enum MouseButtons : byte
    {
        None = 0,
        Left = 0x01,
        Right = 0x02,
        Middle = 0x04,
        Back = 0x08,
        Forward = 0x10,
    }

    /// <summary>Base type for everything that can be assigned to an input. Immutable.</summary>
    public abstract class InputAction : IEquatable<InputAction>
    {
        public abstract string Kind { get; }
        public abstract bool Equals(InputAction? other);
        public override bool Equals(object? obj) => obj is InputAction a && Equals(a);
        public abstract override int GetHashCode();
    }

    /// <summary>The input does nothing.</summary>
    public sealed class NoAction : InputAction
    {
        public static readonly NoAction Instance = new();
        private NoAction() { }
        public override string Kind => "none";
        public override bool Equals(InputAction? other) => other is NoAction;
        public override int GetHashCode() => 0;
    }

    /// <summary>
    /// One or more chords sent in order (a shortcut is a sequence of length 1).
    /// The firmware stores at most <see cref="DeviceLimits.MaxSequenceSteps"/> chords and
    /// has no delay support.
    /// </summary>
    public sealed class KeySequenceAction : InputAction
    {
        public IReadOnlyList<KeyStroke> Steps { get; }

        public KeySequenceAction(IEnumerable<KeyStroke> steps)
        {
            Steps = steps.ToArray();
        }

        public KeySequenceAction(params KeyStroke[] steps) : this((IEnumerable<KeyStroke>)steps) { }

        public static KeySequenceAction Single(Modifiers modifiers, byte usage) => new(new KeyStroke(modifiers, usage));

        public bool IsShortcut => Steps.Count == 1;
        public override string Kind => "keys";
        public override bool Equals(InputAction? other) => other is KeySequenceAction k && k.Steps.SequenceEqual(Steps);
        public override int GetHashCode() => Steps.Aggregate(17, (h, s) => h * 31 + s.GetHashCode());
    }

    /// <summary>A consumer-control usage (HID usage page 0x0C), e.g. volume or play/pause.</summary>
    public sealed class MediaAction : InputAction
    {
        public ushort Usage { get; }
        public MediaAction(ushort usage) { Usage = usage; }
        public override string Kind => "media";
        public override bool Equals(InputAction? other) => other is MediaAction m && m.Usage == Usage;
        public override int GetHashCode() => Usage;
    }

    /// <summary>A mouse report: buttons, relative movement, wheel and optional held modifiers.</summary>
    public sealed class MouseAction : InputAction
    {
        public MouseButtons Buttons { get; }
        public sbyte DeltaX { get; }
        public sbyte DeltaY { get; }
        public sbyte Wheel { get; }
        public Modifiers Modifiers { get; }

        public MouseAction(MouseButtons buttons, sbyte deltaX = 0, sbyte deltaY = 0, sbyte wheel = 0, Modifiers modifiers = Modifiers.None)
        {
            Buttons = buttons;
            DeltaX = deltaX;
            DeltaY = deltaY;
            Wheel = wheel;
            Modifiers = modifiers;
        }

        public static MouseAction Click(MouseButtons buttons) => new(buttons);
        public static MouseAction Scroll(sbyte amount, Modifiers modifiers = Modifiers.None) => new(MouseButtons.None, wheel: amount, modifiers: modifiers);
        public static MouseAction Move(sbyte dx, sbyte dy) => new(MouseButtons.None, dx, dy);

        public override string Kind => "mouse";
        public override bool Equals(InputAction? other) =>
            other is MouseAction m && m.Buttons == Buttons && m.DeltaX == DeltaX && m.DeltaY == DeltaY && m.Wheel == Wheel && m.Modifiers == Modifiers;
        public override int GetHashCode() => ((int)Buttons << 24) ^ (DeltaX << 16) ^ (DeltaY << 8) ^ Wheel ^ ((int)Modifiers << 4);
    }

    /// <summary>
    /// Opens a program, file or folder on this PC. The keyboard cannot start programs, so
    /// the input sends a reserved chord (<see cref="AppHotkeys"/>) and PandaPad creates a
    /// Start menu shortcut with that Windows hotkey. Windows then opens the target without
    /// PandaPad running, but only on the PC where the route was applied.
    /// </summary>
    public sealed class LaunchAppAction : InputAction
    {
        public string Path { get; }
        public LaunchAppAction(string path) { Path = path ?? ""; }

        /// <summary>File name without extension (or the folder name), for labels.</summary>
        public string DisplayName
        {
            get
            {
                string trimmed = Path.TrimEnd('\\', '/');
                int slash = trimmed.LastIndexOfAny(new[] { '\\', '/' });
                string name = slash >= 0 ? trimmed.Substring(slash + 1) : trimmed;
                int dot = name.LastIndexOf('.');
                return dot > 0 ? name.Substring(0, dot) : name.Length > 0 ? name : trimmed;
            }
        }

        public override string Kind => "app";
        public override bool Equals(InputAction? other) => other is LaunchAppAction a && string.Equals(a.Path, Path, StringComparison.OrdinalIgnoreCase);
        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Path);
    }

    /// <summary>
    /// The chord each input sends for <see cref="LaunchAppAction"/>: Ctrl + Alt + F13…F21,
    /// one per input in <see cref="Inputs.All"/> order. F13–F24 exist on no ordinary keyboard,
    /// so these chords do not collide with real shortcuts.
    /// </summary>
    public static class AppHotkeys
    {
        public const Modifiers HotkeyModifiers = Modifiers.LeftCtrl | Modifiers.LeftAlt;
        public const byte FirstUsage = 0x68; // F13

        public static KeyStroke For(InputId input)
        {
            int index = 0;
            while (Inputs.All[index] != input) index++;
            return new KeyStroke(HotkeyModifiers, (byte)(FirstUsage + index));
        }

        /// <summary>Windows virtual-key code of the hotkey's key (VK_F13 = 0x7C).</summary>
        public static byte VirtualKey(InputId input) => (byte)(0x7C + (For(input).Usage - FirstUsage));
    }

    /// <summary>Firmware limits, documented in docs/HARDWARE.md.</summary>
    public static class DeviceLimits
    {
        public const ushort VendorId = 0x1189;
        public const ushort ProductId = 0x8890;
        public const byte ReportId = 3;
        public const int PayloadLength = 8;

        /// <summary>Sequence numbers 0..5 exist; 0 is a header, so 5 real chords.</summary>
        public const int MaxSequenceSteps = 5;
    }
}

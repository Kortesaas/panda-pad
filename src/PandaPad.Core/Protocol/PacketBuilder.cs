using System;
using System.Collections.Generic;
using System.Linq;
using PandaPad.Core.Model;

namespace PandaPad.Core.Protocol
{
    /// <summary>One 8-byte payload of the configuration protocol plus a human-readable note.</summary>
    public sealed class Packet
    {
        public byte[] Payload { get; }
        public string Description { get; }

        /// <summary>True for the flash-commit command (writes persistent memory).</summary>
        public bool IsCommit { get; }

        public Packet(byte[] payload, string description, bool isCommit = false)
        {
            if (payload.Length != DeviceLimits.PayloadLength)
                throw new ArgumentException("Payload must be 8 bytes.", nameof(payload));
            Payload = payload;
            Description = description;
            IsCommit = isCommit;
        }

        public string Hex => string.Join(" ", Payload.Select(b => b.ToString("X2")));
        public override string ToString() => $"{Hex}   {Description}";

        /// <summary>Full HID output report for the given report length: [reportId][payload][zero padding].</summary>
        public byte[] ToReport(int reportLength, byte reportId = DeviceLimits.ReportId)
        {
            var report = new byte[reportLength];
            report[0] = reportId;
            Array.Copy(Payload, 0, report, 1, Math.Min(Payload.Length, reportLength - 1));
            return report;
        }
    }

    /// <summary>
    /// Pure packet assembly for the 1189:8890 (CH57x-based) macro keypad. Knows nothing
    /// about devices or UI, so every byte can be unit-tested without hardware.
    ///
    /// Protocol knowledge originates from civilian7/hid-macro-keypad (MIT) and
    /// kriomant/ch57x-keyboard-tool (MIT), and was re-verified on the PandaPad.
    /// See docs/HARDWARE.md.
    /// </summary>
    public static class PacketBuilder
    {
        public const byte TypeKeyboard = 0x01;
        public const byte TypeMedia = 0x02;
        public const byte TypeMouse = 0x03;
        public const byte TypeLighting = 0x08;

        /// <summary>The device has one shared mapping store; layer 1 is the only meaningful layer.</summary>
        public const byte Layer = 1;

        public const byte CommandLighting = 0xB0;
        public const byte CommandCommit = 0xAA;

        private static byte TypeByte(byte type) => (byte)((Layer << 4) | type);

        public static Packet Ping() => new(new byte[8], "ping (no key number, ignored by firmware)");

        public static Packet Commit() => new(new byte[] { CommandCommit, CommandCommit, 0, 0, 0, 0, 0, 0 }, "commit configuration to flash", isCommit: true);

        public static Packet Lighting(LightingMode mode) =>
            new(new byte[] { CommandLighting, TypeByte(TypeLighting), (byte)mode, 0, 0, 0, 0, 0 }, $"lighting mode {mode}");

        public const byte CommandSelectLayer = 0xA1;

        /// <summary>Layer select (layer 1). Ignored for key storage on this device; precedes the lighting save.</summary>
        public static Packet SelectLayer1() => new(new byte[] { CommandSelectLayer, Layer, 0, 0, 0, 0, 0, 0 }, "select layer 1");

        /// <summary>Lighting save command (AA A1), distinct from the key-map commit (AA AA).</summary>
        public static Packet LightingCommit() => new(new byte[] { CommandCommit, CommandSelectLayer, 0, 0, 0, 0, 0, 0 }, "commit lighting to flash", isCommit: true);

        /// <summary>Lighting mode change that survives re-plugging: select layer, set mode, save lighting.</summary>
        public static IReadOnlyList<Packet> PersistentLighting(LightingMode mode) => new[] { SelectLayer1(), Lighting(mode), LightingCommit() };

        /// <summary>All packets for one input (without commit).</summary>
        public static IReadOnlyList<Packet> ForInput(InputId input, InputAction action)
        {
            byte key = (byte)input;
            switch (action)
            {
                case NoAction:
                    // Header announcing one chord, but no chord packet: the firmware clears the key.
                    return new[] { new Packet(new byte[] { key, TypeByte(TypeKeyboard), 1, 0, 0, 0, 0, 0 }, $"{input}: clear") };

                case KeySequenceAction seq:
                {
                    if (seq.Steps.Count == 0)
                        return ForInput(input, NoAction.Instance);
                    if (seq.Steps.Count > DeviceLimits.MaxSequenceSteps)
                        throw new ArgumentException($"At most {DeviceLimits.MaxSequenceSteps} steps are supported.");

                    byte count = (byte)seq.Steps.Count;
                    var packets = new List<Packet>(count + 1)
                    {
                        // Sequence 0 is a header: modifier of the first chord, key code always 0.
                        new(new byte[] { key, TypeByte(TypeKeyboard), count, 0, (byte)seq.Steps[0].Modifiers, 0, 0, 0 }, $"{input}: sequence header ({count} step{(count == 1 ? "" : "s")})"),
                    };
                    for (int i = 0; i < count; i++)
                    {
                        var step = seq.Steps[i];
                        packets.Add(new Packet(new byte[] { key, TypeByte(TypeKeyboard), count, (byte)(i + 1), (byte)step.Modifiers, step.Usage, 0, 0 },
                            $"{input}: step {i + 1} mods 0x{(byte)step.Modifiers:X2} usage 0x{step.Usage:X2}"));
                    }
                    return packets;
                }

                case MediaAction media:
                    return new[]
                    {
                        new Packet(new byte[] { key, TypeByte(TypeMedia), (byte)(media.Usage & 0xFF), (byte)(media.Usage >> 8), 0, 0, 0, 0 },
                            $"{input}: consumer usage 0x{media.Usage:X3}"),
                    };

                case MouseAction mouse:
                    return new[]
                    {
                        new Packet(new byte[] { key, TypeByte(TypeMouse), (byte)mouse.Buttons, unchecked((byte)mouse.DeltaX), unchecked((byte)mouse.DeltaY), unchecked((byte)mouse.Wheel), (byte)mouse.Modifiers, 0 },
                            $"{input}: mouse buttons 0x{(byte)mouse.Buttons:X2} dx {mouse.DeltaX} dy {mouse.DeltaY} wheel {mouse.Wheel} mods 0x{(byte)mouse.Modifiers:X2}"),
                    };

                case LaunchAppAction:
                    // The keyboard sends the reserved hotkey; a Start menu shortcut on the PC opens the app.
                    return ForInput(input, new KeySequenceAction(AppHotkeys.For(input)));

                default:
                    throw new NotSupportedException($"Unsupported action type {action.GetType().Name}.");
            }
        }

        /// <summary>
        /// The complete transfer for a profile: every input is rewritten (unassigned
        /// inputs are explicitly cleared because the device cannot be read back),
        /// followed by a single key-map commit (AA AA). Nothing reaches flash until
        /// that last packet, so an interrupted transfer is undone by re-plugging.
        /// Lighting is saved separately (A1 01, B0 18 mode, AA A1): verified on
        /// hardware that AA AA alone does not persist the lighting mode.
        /// </summary>
        /// <param name="keyMapPasses">
        /// How many times the key map is sent before the commit. Writes before the commit only touch
        /// the keyboard's working memory, so a second identical pass costs no flash wear; it is a
        /// defensive measure against a lost packet on a busy USB bus (the device cannot be read back
        /// to verify, so redundancy is the only safeguard available).
        /// </param>
        public static IReadOnlyList<Packet> ForProfile(Profile profile, bool includeLighting = true, bool commit = true, int keyMapPasses = 1)
        {
            var packets = new List<Packet>();
            for (int pass = 0; pass < Math.Max(1, keyMapPasses); pass++)
                foreach (var input in Inputs.All)
                    packets.AddRange(ForInput(input, profile[input].Action));
            if (commit)
                packets.Add(Commit());
            if (includeLighting)
            {
                if (commit)
                    packets.AddRange(PersistentLighting(profile.Lighting));
                else
                    packets.Add(Lighting(profile.Lighting));
            }
            return packets;
        }

        /// <summary>Lighting only (for the lighting editor), optionally saved.</summary>
        public static IReadOnlyList<Packet> ForLighting(LightingMode mode, bool save) =>
            save ? PersistentLighting(mode) : new[] { Lighting(mode) };
    }
}

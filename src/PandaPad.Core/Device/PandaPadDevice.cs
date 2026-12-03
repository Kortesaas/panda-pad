using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using PandaPad.Core.Hardware;
using PandaPad.Core.Model;
using PandaPad.Core.Protocol;

namespace PandaPad.Core.Device
{
    /// <summary>A connected (or simulated) PandaPad that accepts configuration packets.</summary>
    public interface IPandaPadDevice : IDisposable
    {
        /// <summary>True for the in-memory simulator. Simulated results are never reported as hardware verification.</summary>
        bool IsSimulated { get; }

        /// <summary>Stable-ish identity of the physical unit (USB instance path) used to remember what was written to it.</summary>
        string DeviceKey { get; }

        HidInterfaceInfo? Interface { get; }

        void Send(Packet packet);
    }

    /// <summary>The real keyboard, reached through the vendor-defined MI_01 interface.</summary>
    public sealed class HidPandaPadDevice : IPandaPadDevice
    {
        private readonly HidConnection _connection;

        private HidPandaPadDevice(HidConnection connection)
        {
            _connection = connection;
            DeviceKey = MakeDeviceKey(connection.Info.DevicePath);
        }

        public bool IsSimulated => false;
        public string DeviceKey { get; }
        public HidInterfaceInfo? Interface => _connection.Info;

        /// <summary>Find the configuration interface: VID/PID match, interface MI_01, vendor usage page, 65-byte output reports.</summary>
        public static HidInterfaceInfo? FindConfigurationInterface(out IReadOnlyList<HidInterfaceInfo> allInterfaces)
        {
            allInterfaces = HidEnumerator.Enumerate(DeviceLimits.VendorId, DeviceLimits.ProductId);
            return allInterfaces
                .Where(i => i.VendorId == DeviceLimits.VendorId && i.ProductId == DeviceLimits.ProductId)
                .Where(i => i.InterfaceNumber == 1 && i.UsagePage >= 0xFF00 && i.OutputReportLength >= 1 + DeviceLimits.PayloadLength)
                .FirstOrDefault();
        }

        public static HidPandaPadDevice Open(HidInterfaceInfo info)
        {
            var connection = HidConnection.Open(info);
            try
            {
                // Harmless handshake used by the vendor tool: a payload without key number.
                connection.Write(PacketBuilder.Ping().ToReport(info.OutputReportLength));
                return new HidPandaPadDevice(connection);
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }

        public void Send(Packet packet) => _connection.Write(packet.ToReport(_connection.Info.OutputReportLength));

        /// <summary>The USB parent instance (serial-less devices): "1189:8890@&lt;container&gt;" – best effort.</summary>
        internal static string MakeDeviceKey(string path)
        {
            // \\?\hid#vid_1189&pid_8890&mi_01#7&33f9e570&0&0000#{guid}  → the instance part identifies the port.
            var parts = path.Split('#');
            return parts.Length >= 3 ? "1189:8890/" + parts[2].ToLowerInvariant() : "1189:8890";
        }

        public void Dispose() => _connection.Dispose();
    }

    /// <summary>
    /// In-memory stand-in for UI development and tests. It applies packets to its own
    /// state the way the firmware is documented to, so the UI can be exercised
    /// without hardware. Never counts as hardware verification.
    /// </summary>
    public sealed class SimulatedPandaPadDevice : IPandaPadDevice
    {
        private readonly Dictionary<InputId, List<Packet>> _pending = new();
        public List<Packet> Log { get; } = new();
        public Dictionary<InputId, InputAction> Committed { get; } = new();
        public LightingMode? CommittedLighting { get; private set; }
        public int CommitCount { get; private set; }
        public int FailAfterPackets { get; set; } = -1;
        public int PacketDelayMs { get; set; }

        public bool IsSimulated => true;
        public string DeviceKey => "simulated";
        public HidInterfaceInfo? Interface => null;
        private LightingMode? _pendingLighting;

        public void Send(Packet packet)
        {
            if (FailAfterPackets >= 0 && Log.Count >= FailAfterPackets)
                throw new HidException("Simulated disconnect", HidNative.ERROR_DEVICE_NOT_CONNECTED);
            if (PacketDelayMs > 0)
                Thread.Sleep(PacketDelayMs);
            Log.Add(packet);

            byte[] p = packet.Payload;
            if (packet.IsCommit)
            {
                foreach (var kv in _pending)
                    Committed[kv.Key] = Decode(kv.Value);
                _pending.Clear();
                if (_pendingLighting.HasValue)
                    CommittedLighting = _pendingLighting;
                CommitCount++;
                return;
            }
            if (p[0] == PacketBuilder.CommandLighting)
            {
                _pendingLighting = (LightingMode)p[2];
                return;
            }
            if (p[0] == 0)
                return; // ping
            var input = (InputId)p[0];
            if (!_pending.TryGetValue(input, out var list) || (p[1] & 0x0F) != PacketBuilder.TypeKeyboard || p[3] == 0)
                _pending[input] = list = new List<Packet>();
            list.Add(packet);
        }

        private static InputAction Decode(List<Packet> packets)
        {
            var first = packets[0].Payload;
            switch (first[1] & 0x0F)
            {
                case PacketBuilder.TypeMedia:
                    return new MediaAction((ushort)(first[2] | (first[3] << 8)));
                case PacketBuilder.TypeMouse:
                    return new MouseAction((MouseButtons)first[2], unchecked((sbyte)first[3]), unchecked((sbyte)first[4]), unchecked((sbyte)first[5]), (Modifiers)first[6]);
                default:
                    var steps = packets.Skip(1).Select(p => new KeyStroke((Modifiers)p.Payload[4], p.Payload[5])).ToList();
                    return steps.Count == 0 ? NoAction.Instance : new KeySequenceAction(steps);
            }
        }

        public void Dispose() { }
    }
}

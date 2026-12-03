using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace PandaPad.Core.Hardware
{
    public enum RawInputKind { Keyboard, Mouse, Hid }

    /// <summary>One decoded WM_INPUT event.</summary>
    public sealed class RawInputEvent
    {
        public RawInputKind Kind { get; init; }
        public IntPtr Device { get; init; }
        public string DeviceName { get; init; } = "";

        /// <summary>True when the event came from a 1189:8890 interface.</summary>
        public bool FromPandaPad { get; init; }

        // Keyboard
        public ushort VirtualKey { get; init; }
        public ushort MakeCode { get; init; }
        public bool Extended { get; init; }
        public bool KeyUp { get; init; }

        // Mouse
        public ushort ButtonFlags { get; init; }
        public short WheelDelta { get; init; }
        public int LastX { get; init; }
        public int LastY { get; init; }

        // Generic HID (consumer control)
        public byte[] HidReport { get; init; } = Array.Empty<byte>();

        public override string ToString() => Kind switch
        {
            RawInputKind.Keyboard => $"key {(KeyUp ? "up  " : "down")} vk 0x{VirtualKey:X2} scan 0x{MakeCode:X2}{(Extended ? " (E0)" : "")}",
            RawInputKind.Mouse => $"mouse buttons 0x{ButtonFlags:X4} wheel {WheelDelta} dx {LastX} dy {LastY}",
            _ => "hid " + BitConverter.ToString(HidReport),
        };
    }

    /// <summary>
    /// Raw Input helper used to observe what the PandaPad actually sends. Only reads
    /// input; it never blocks or alters it. Requires a window handle to receive WM_INPUT.
    /// </summary>
    public static class RawInput
    {
        public const int WM_INPUT = 0x00FF;
        private const uint RID_INPUT = 0x10000003;
        private const uint RIDI_DEVICENAME = 0x20000007;
        private const int RIM_TYPEMOUSE = 0;
        private const int RIM_TYPEKEYBOARD = 1;
        private const int RIM_TYPEHID = 2;
        private const int RIDEV_INPUTSINK = 0x00000100;
        private const int RI_KEY_BREAK = 1;
        private const int RI_KEY_E0 = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE
        {
            public ushort UsagePage;
            public ushort Usage;
            public int Flags;
            public IntPtr Target;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTHEADER
        {
            public int Type;
            public int Size;
            public IntPtr Device;
            public IntPtr WParam;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, int count, int size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref int size, int headerSize);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern int GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref int size);

        private static readonly ConcurrentDictionary<IntPtr, string> NameCache = new();

        /// <summary>Register for keyboard, mouse and consumer-control input. <paramref name="background"/> keeps receiving while unfocused.</summary>
        public static bool Register(IntPtr hwnd, bool background, bool captureKeyboard = false)
        {
            const int RIDEV_NOLEGACY = 0x00000030, RIDEV_NOHOTKEYS = 0x00000200;
            int flags = background ? RIDEV_INPUTSINK : 0;
            // Capture mode: no legacy WM_KEYDOWN messages and no system/app hotkeys while focused,
            // so a combination like Win+E can be recorded instead of being executed.
            int keyboardFlags = captureKeyboard ? flags | RIDEV_NOLEGACY | RIDEV_NOHOTKEYS : flags;
            var devices = new[]
            {
                new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x06, Flags = keyboardFlags, Target = hwnd }, // keyboard
                new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x02, Flags = flags, Target = hwnd }, // mouse
                new RAWINPUTDEVICE { UsagePage = 0x0C, Usage = 0x01, Flags = flags, Target = hwnd }, // consumer control
            };
            return RegisterRawInputDevices(devices, devices.Length, Marshal.SizeOf<RAWINPUTDEVICE>());
        }

        /// <summary>Remove the registrations again (e.g. while a low-level keyboard hook records keys:
        /// with keyboard raw input registered in the same process, the hook receives no events).</summary>
        public static bool Unregister()
        {
            const int RIDEV_REMOVE = 0x00000001;
            var devices = new[]
            {
                new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x06, Flags = RIDEV_REMOVE, Target = IntPtr.Zero },
                new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x02, Flags = RIDEV_REMOVE, Target = IntPtr.Zero },
                new RAWINPUTDEVICE { UsagePage = 0x0C, Usage = 0x01, Flags = RIDEV_REMOVE, Target = IntPtr.Zero },
            };
            return RegisterRawInputDevices(devices, devices.Length, Marshal.SizeOf<RAWINPUTDEVICE>());
        }

        public static string GetDeviceName(IntPtr device)
        {
            if (device == IntPtr.Zero)
                return "";
            return NameCache.GetOrAdd(device, d =>
            {
                int size = 0;
                GetRawInputDeviceInfo(d, RIDI_DEVICENAME, IntPtr.Zero, ref size);
                if (size <= 0)
                    return "";
                IntPtr buffer = Marshal.AllocHGlobal(size * 2 + 2);
                try
                {
                    return GetRawInputDeviceInfo(d, RIDI_DEVICENAME, buffer, ref size) > 0 ? Marshal.PtrToStringUni(buffer) ?? "" : "";
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            });
        }

        public static bool IsPandaPadName(string name) =>
            name.IndexOf("VID_1189", StringComparison.OrdinalIgnoreCase) >= 0 &&
            name.IndexOf("PID_8890", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Decode the lParam of a WM_INPUT message.</summary>
        public static RawInputEvent? Decode(IntPtr lParam)
        {
            int headerSize = Marshal.SizeOf<RAWINPUTHEADER>();
            int size = 0;
            GetRawInputData(lParam, RID_INPUT, IntPtr.Zero, ref size, headerSize);
            if (size <= 0)
                return null;

            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (GetRawInputData(lParam, RID_INPUT, buffer, ref size, headerSize) != size)
                    return null;

                var header = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
                string name = GetDeviceName(header.Device);
                IntPtr body = IntPtr.Add(buffer, headerSize);
                bool fromPad = IsPandaPadName(name);

                switch (header.Type)
                {
                    case RIM_TYPEKEYBOARD:
                    {
                        // RAWKEYBOARD: MakeCode(2) Flags(2) Reserved(2) VKey(2) Message(4) ExtraInformation(4)
                        ushort make = (ushort)Marshal.ReadInt16(body, 0);
                        ushort keyFlags = (ushort)Marshal.ReadInt16(body, 2);
                        ushort vkey = (ushort)Marshal.ReadInt16(body, 6);
                        return new RawInputEvent
                        {
                            Kind = RawInputKind.Keyboard, Device = header.Device, DeviceName = name, FromPandaPad = fromPad,
                            MakeCode = make, VirtualKey = vkey, KeyUp = (keyFlags & RI_KEY_BREAK) != 0, Extended = (keyFlags & RI_KEY_E0) != 0,
                        };
                    }
                    case RIM_TYPEMOUSE:
                    {
                        // RAWMOUSE: Flags(2) pad(2) ButtonFlags(2) ButtonData(2) RawButtons(4) LastX(4) LastY(4) Extra(4)
                        ushort buttonFlags = (ushort)Marshal.ReadInt16(body, 4);
                        short buttonData = Marshal.ReadInt16(body, 6);
                        return new RawInputEvent
                        {
                            Kind = RawInputKind.Mouse, Device = header.Device, DeviceName = name, FromPandaPad = fromPad,
                            ButtonFlags = buttonFlags, WheelDelta = (buttonFlags & 0x0400) != 0 ? buttonData : (short)0,
                            LastX = Marshal.ReadInt32(body, 12), LastY = Marshal.ReadInt32(body, 16),
                        };
                    }
                    case RIM_TYPEHID:
                    {
                        // RAWHID: dwSizeHid(4) dwCount(4) bRawData[]
                        int sizeHid = Marshal.ReadInt32(body, 0);
                        int count = Marshal.ReadInt32(body, 4);
                        int total = Math.Max(0, Math.Min(sizeHid * count, size - headerSize - 8));
                        var report = new byte[total];
                        Marshal.Copy(IntPtr.Add(body, 8), report, 0, total);
                        return new RawInputEvent { Kind = RawInputKind.Hid, Device = header.Device, DeviceName = name, FromPandaPad = fromPad, HidReport = report };
                    }
                    default:
                        return null;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }
}

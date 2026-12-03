using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace PandaPad.Core.Hardware
{
    /// <summary>Static facts about one HID interface (top-level collection).</summary>
    public sealed class HidInterfaceInfo
    {
        public string DevicePath { get; init; } = "";
        public ushort VendorId { get; init; }
        public ushort ProductId { get; init; }
        public ushort VersionNumber { get; init; }
        public ushort UsagePage { get; init; }
        public ushort Usage { get; init; }
        public int InputReportLength { get; init; }
        public int OutputReportLength { get; init; }
        public int FeatureReportLength { get; init; }
        public string? Product { get; init; }
        public string? Manufacturer { get; init; }

        /// <summary>True when the attributes could be queried (a handle with zero access rights was opened).</summary>
        public bool AttributesKnown { get; init; }

        /// <summary>Win32 error when even a query-only handle could not be opened.</summary>
        public int OpenError { get; init; }

        /// <summary>The USB interface number parsed from the path (MI_xx), or -1.</summary>
        public int InterfaceNumber
        {
            get
            {
                var m = Regex.Match(DevicePath, "mi_([0-9a-f]{2})", RegexOptions.IgnoreCase);
                return m.Success ? Convert.ToInt32(m.Groups[1].Value, 16) : -1;
            }
        }

        public override string ToString() =>
            $"VID {VendorId:X4} PID {ProductId:X4} MI_{InterfaceNumber:X2} UsagePage {UsagePage:X4} Usage {Usage:X4} In {InputReportLength} Out {OutputReportLength} Feat {FeatureReportLength}";
    }

    /// <summary>
    /// Enumerates HID interfaces through SetupAPI. Enumeration is read-only:
    /// handles are opened with zero access rights purely to query attributes.
    /// </summary>
    public static class HidEnumerator
    {
        public static IReadOnlyList<HidInterfaceInfo> Enumerate(ushort? vendorId = null, ushort? productId = null)
        {
            var result = new List<HidInterfaceInfo>();
            HidNative.HidD_GetHidGuid(out var hidGuid);
            IntPtr set = HidNative.SetupDiGetClassDevs(ref hidGuid, null, IntPtr.Zero, HidNative.DIGCF_PRESENT | HidNative.DIGCF_DEVICEINTERFACE);
            if (set == IntPtr.Zero || set == new IntPtr(-1))
                return result;

            try
            {
                var data = new HidNative.SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<HidNative.SP_DEVICE_INTERFACE_DATA>() };
                for (int index = 0; HidNative.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref data); index++)
                {
                    string? path = GetDevicePath(set, ref data);
                    if (path == null)
                        continue;

                    // Cheap pre-filter on the path before touching the device.
                    if (vendorId.HasValue && path.IndexOf($"vid_{vendorId.Value:x4}", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    if (productId.HasValue && path.IndexOf($"pid_{productId.Value:x4}", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    result.Add(Describe(path));
                }
            }
            finally
            {
                HidNative.SetupDiDestroyDeviceInfoList(set);
            }

            return result;
        }

        private static string? GetDevicePath(IntPtr set, ref HidNative.SP_DEVICE_INTERFACE_DATA data)
        {
            int required = 0;
            HidNative.SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, ref required, IntPtr.Zero);
            if (required <= 0)
                return null;

            IntPtr buffer = Marshal.AllocHGlobal(required);
            try
            {
                // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W: 8 on x64, 6 on x86.
                Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                if (!HidNative.SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, required, ref required, IntPtr.Zero))
                    return null;
                return Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>Query attributes and capabilities without requesting read or write access.</summary>
        public static HidInterfaceInfo Describe(string path)
        {
            using SafeFileHandle handle = HidNative.CreateFile(path, 0, HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE,
                IntPtr.Zero, HidNative.OPEN_EXISTING, 0, IntPtr.Zero);
            if (handle.IsInvalid)
                return new HidInterfaceInfo { DevicePath = path, OpenError = Marshal.GetLastWin32Error() };

            var attributes = new HidNative.HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HidNative.HIDD_ATTRIBUTES>() };
            bool haveAttributes = HidNative.HidD_GetAttributes(handle, ref attributes);

            HidNative.HIDP_CAPS caps = default;
            if (HidNative.HidD_GetPreparsedData(handle, out IntPtr preparsed))
            {
                try { HidNative.HidP_GetCaps(preparsed, out caps); }
                finally { HidNative.HidD_FreePreparsedData(preparsed); }
            }

            return new HidInterfaceInfo
            {
                DevicePath = path,
                AttributesKnown = haveAttributes,
                VendorId = attributes.VendorID,
                ProductId = attributes.ProductID,
                VersionNumber = attributes.VersionNumber,
                UsagePage = caps.UsagePage,
                Usage = caps.Usage,
                InputReportLength = caps.InputReportByteLength,
                OutputReportLength = caps.OutputReportByteLength,
                FeatureReportLength = caps.FeatureReportByteLength,
                Product = ReadString(handle, HidNative.HidD_GetProductString),
                Manufacturer = ReadString(handle, HidNative.HidD_GetManufacturerString),
            };
        }

        private static string? ReadString(SafeFileHandle handle, Func<SafeFileHandle, byte[], int, bool> getter)
        {
            var buffer = new byte[256];
            if (!getter(handle, buffer, buffer.Length))
                return null;
            string s = Encoding.Unicode.GetString(buffer);
            int nul = s.IndexOf('\0');
            s = nul >= 0 ? s.Substring(0, nul) : s;
            return s.Length == 0 ? null : s;
        }
    }
}

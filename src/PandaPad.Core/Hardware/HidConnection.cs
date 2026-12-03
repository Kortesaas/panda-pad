using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace PandaPad.Core.Hardware
{
    /// <summary>Raised when the HID layer cannot complete an operation.</summary>
    public sealed class HidException : Exception
    {
        public int Win32Error { get; }
        public bool IsDisconnect => Win32Error is HidNative.ERROR_DEVICE_NOT_CONNECTED or HidNative.ERROR_GEN_FAILURE or HidNative.ERROR_OPERATION_ABORTED or 2 /* file not found */;
        public bool IsTimeout { get; }

        public HidException(string message, int win32Error, bool timeout = false)
            : base(win32Error != 0 ? $"{message} ({new Win32Exception(win32Error).Message}, error {win32Error})" : message)
        {
            Win32Error = win32Error;
            IsTimeout = timeout;
        }
    }

    /// <summary>
    /// An open read/write handle to one HID interface. Writes use WriteFile on the
    /// interrupt OUT endpoint with a timeout (this device rejects HidD_SetOutputReport).
    /// </summary>
    public sealed class HidConnection : IDisposable
    {
        private readonly SafeFileHandle _handle;
        private readonly object _ioLock = new();

        public HidInterfaceInfo Info { get; }

        private HidConnection(SafeFileHandle handle, HidInterfaceInfo info)
        {
            _handle = handle;
            Info = info;
        }

        public static HidConnection Open(HidInterfaceInfo info)
        {
            SafeFileHandle handle = HidNative.CreateFile(info.DevicePath,
                HidNative.GENERIC_READ | HidNative.GENERIC_WRITE,
                HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE,
                IntPtr.Zero, HidNative.OPEN_EXISTING, HidNative.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (handle.IsInvalid)
                throw new HidException("Could not open the configuration interface", Marshal.GetLastWin32Error());
            return new HidConnection(handle, info);
        }

        /// <summary>Write one complete output report (report ID in byte 0).</summary>
        public void Write(byte[] report, int timeoutMs = 500)
        {
            if (report.Length != Info.OutputReportLength)
                throw new ArgumentException($"Report must be exactly {Info.OutputReportLength} bytes (got {report.Length}).", nameof(report));
            Transfer(report, write: true, timeoutMs, out _);
        }

        /// <summary>
        /// Try to read one input report. Returns null on timeout. Used only by
        /// diagnostics: the device is not known to answer on this interface.
        /// </summary>
        public byte[]? TryRead(int timeoutMs)
        {
            int length = Math.Max(1, Info.InputReportLength);
            var buffer = new byte[length];
            try
            {
                Transfer(buffer, write: false, timeoutMs, out int read);
                if (read <= 0)
                    return null;
                if (read < buffer.Length)
                    Array.Resize(ref buffer, read);
                return buffer;
            }
            catch (HidException ex) when (ex.IsTimeout)
            {
                return null;
            }
        }

        private unsafe void Transfer(byte[] buffer, bool write, int timeoutMs, out int transferred)
        {
            lock (_ioLock)
            {
                using var done = new ManualResetEvent(false);
                IntPtr overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
                try
                {
                    var ov = new NativeOverlapped { EventHandle = done.SafeWaitHandle.DangerousGetHandle() };
                    Marshal.StructureToPtr(ov, overlapped, false);

                    fixed (byte* p = buffer)
                    {
                        bool ok = write
                            ? HidNative.WriteFile(_handle, p, buffer.Length, IntPtr.Zero, overlapped)
                            : HidNative.ReadFile(_handle, p, buffer.Length, IntPtr.Zero, overlapped);
                        if (!ok)
                        {
                            int error = Marshal.GetLastWin32Error();
                            if (error != HidNative.ERROR_IO_PENDING)
                                throw new HidException(write ? "Writing to the device failed" : "Reading from the device failed", error);

                            uint wait = HidNative.WaitForSingleObject(done.SafeWaitHandle.DangerousGetHandle(), (uint)timeoutMs);
                            if (wait != HidNative.WAIT_OBJECT_0)
                            {
                                HidNative.CancelIoEx(_handle, overlapped);
                                // Wait for the cancellation to complete before the buffer is unpinned.
                                HidNative.GetOverlappedResult(_handle, overlapped, out _, true);
                                throw new HidException(write ? "The device did not accept data in time" : "No data from the device", 0, timeout: true);
                            }
                        }

                        if (!HidNative.GetOverlappedResult(_handle, overlapped, out transferred, false))
                            throw new HidException(write ? "Writing to the device failed" : "Reading from the device failed", Marshal.GetLastWin32Error());
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(overlapped);
                }
            }
        }

        public void Dispose() => _handle.Dispose();
    }
}

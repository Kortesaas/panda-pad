using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using PandaPad.Core.Device;
using PandaPad.Core.Hardware;
using PandaPad.Core.Model;
using PandaPad.Core.Protocol;

namespace PandaPad.Services
{
    public enum DeviceStatus
    {
        Searching,
        NotConnected,
        Connected,
        Simulated,
        Unsupported,
        Error,
    }

    /// <summary>
    /// Owns the connection to the keyboard: detection, hot-plug, reconnects and
    /// transfers. Connecting never writes configuration; only an explicit Apply does.
    /// </summary>
    public sealed class DeviceService : IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly DispatcherTimer _poll;
        private readonly DispatcherTimer _debounce;
        private readonly bool _simulate;
        private IPandaPadDevice? _device;
        private int _busy;

        public DeviceStatus Status { get; private set; } = DeviceStatus.Searching;
        public string? Detail { get; private set; }
        public HidInterfaceInfo? Interface => _device?.Interface;
        public IReadOnlyList<HidInterfaceInfo> AllInterfaces { get; private set; } = Array.Empty<HidInterfaceInfo>();
        public string? LastError { get; private set; }
        public DateTime? LastErrorTime { get; private set; }
        public bool IsTransferring => _busy != 0;
        public bool IsSimulated => _simulate;
        public bool CanWrite => _device != null && (Status is DeviceStatus.Connected or DeviceStatus.Simulated) && !IsTransferring;

        public event EventHandler? StatusChanged;

        public DeviceService(Dispatcher dispatcher, bool simulate)
        {
            _dispatcher = dispatcher;
            _simulate = simulate;
            _poll = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, (_, _) => Refresh(), dispatcher);
            _debounce = new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Background, (_, _) => { _debounce!.Stop(); Refresh(); }, dispatcher);
            _debounce.Stop();
        }

        public void Start()
        {
            Refresh();
            _poll.Start();
        }

        /// <summary>Called on WM_DEVICECHANGE; coalesces bursts of notifications.</summary>
        public void NotifyDevicesChanged()
        {
            _debounce.Stop();
            _debounce.Start();
        }

        public void Refresh()
        {
            if (IsTransferring)
                return;

            if (_simulate)
            {
                _device ??= new SimulatedPandaPadDevice { PacketDelayMs = 12 };
                SetStatus(DeviceStatus.Simulated, null);
                return;
            }

            try
            {
                var config = HidPandaPadDevice.FindConfigurationInterface(out var all);
                AllInterfaces = all;
                if (config == null)
                {
                    CloseDevice();
                    if (all.Count > 0)
                    {
                        SetStatus(DeviceStatus.Unsupported, "noConfigInterface");
                        return;
                    }
                    var other = HidEnumerator.Enumerate(DeviceLimits.VendorId).FirstOrDefault();
                    if (other != null && other.ProductId != DeviceLimits.ProductId)
                    {
                        SetStatus(DeviceStatus.Unsupported, $"{other.VendorId:X4}:{other.ProductId:X4}");
                        return;
                    }
                    SetStatus(DeviceStatus.NotConnected, null);
                    return;
                }

                if (_device?.Interface?.DevicePath == config.DevicePath)
                {
                    if (Status != DeviceStatus.Connected)
                        SetStatus(DeviceStatus.Connected, null);
                    return;
                }

                CloseDevice();
                _device = HidPandaPadDevice.Open(config);
                SetStatus(DeviceStatus.Connected, null);
            }
            catch (HidException ex)
            {
                CloseDevice();
                RecordError(ex.Message);
                SetStatus(ex.Win32Error == HidNative.ERROR_ACCESS_DENIED ? DeviceStatus.Error : DeviceStatus.NotConnected, ex.Message);
            }
            catch (Exception ex)
            {
                CloseDevice();
                RecordError(ex.Message);
                SetStatus(DeviceStatus.Error, ex.Message);
            }
        }

        /// <summary>Send packets on a worker thread. Progress is reported on the UI thread.</summary>
        public async Task<TransferResult> TransferAsync(IReadOnlyList<Packet> packets, IProgress<TransferProgress>? progress, CancellationToken cancel = default)
        {
            var device = _device;
            if (device == null)
                return new TransferResult { Success = false, Error = new InvalidOperationException("No keyboard connected."), PacketsTotal = packets.Count };
            if (Interlocked.Exchange(ref _busy, 1) == 1)
                return new TransferResult { Success = false, Error = new InvalidOperationException("A transfer is already running."), PacketsTotal = packets.Count };

            StatusChanged?.Invoke(this, EventArgs.Empty);
            try
            {
                var result = await Task.Run(() => ConfigurationTransfer.Run(device, packets, progress, cancel), cancel).ConfigureAwait(true);
                if (!result.Success && result.Error != null && result.Error is not OperationCanceledException)
                    RecordError(result.Error.Message);
                return result;
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
                // A failure may mean the cable was pulled: re-check right away.
                Refresh();
                StatusChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void RecordError(string message)
        {
            LastError = message;
            LastErrorTime = DateTime.Now;
        }

        private void SetStatus(DeviceStatus status, string? detail)
        {
            if (Status == status && Detail == detail)
                return;
            Status = status;
            Detail = detail;
            if (_dispatcher.CheckAccess())
                StatusChanged?.Invoke(this, EventArgs.Empty);
            else
                _dispatcher.BeginInvoke(new Action(() => StatusChanged?.Invoke(this, EventArgs.Empty)));
        }

        private void CloseDevice()
        {
            if (_device is SimulatedPandaPadDevice)
                return;
            _device?.Dispose();
            _device = null;
        }

        public void Dispose()
        {
            _poll.Stop();
            _debounce.Stop();
            _device?.Dispose();
        }
    }
}

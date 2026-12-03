using System;
using System.Collections.Generic;
using System.Threading;
using PandaPad.Core.Hardware;
using PandaPad.Core.Protocol;

namespace PandaPad.Core.Device
{
    public sealed class TransferProgress
    {
        public int Sent { get; init; }
        public int Total { get; init; }
        public Packet? Current { get; init; }
        public double Fraction => Total == 0 ? 1 : (double)Sent / Total;
    }

    public sealed class TransferResult
    {
        public bool Success { get; init; }
        public int PacketsSent { get; init; }
        public int PacketsTotal { get; init; }
        public bool CommitSent { get; init; }
        public Exception? Error { get; init; }
        public Packet? FailedPacket { get; init; }
        public IReadOnlyList<string> Log { get; init; } = Array.Empty<string>();
    }

    /// <summary>
    /// Sends a packet list in order with gentle pacing. Stops at the first failure
    /// (retrying a single packet once on timeout). Because the commit packet is
    /// always last, an interrupted transfer never reaches flash: after re-plugging,
    /// the keyboard falls back to its last committed configuration.
    /// </summary>
    public static class ConfigurationTransfer
    {
        /// <summary>Delay between packets. The firmware handles bursts, but a short gap keeps it relaxed.</summary>
        public static int PacketGapMs { get; set; } = 10;

        /// <summary>Pause after the initial wake-up ping before real data is sent.</summary>
        public static int WakeSettleMs { get; set; } = 60;

        /// <summary>Grace period after the flash commit before anything else is sent.</summary>
        public static int CommitSettleMs { get; set; } = 150;

        public static TransferResult Run(IPandaPadDevice device, IReadOnlyList<Packet> packets, IProgress<TransferProgress>? progress = null, CancellationToken cancel = default)
        {
            var log = new List<string>();
            int sent = 0;
            bool commitSent = false;

            // Wake-up: a harmless ping (no key number) and a short pause before the real data.
            try
            {
                device.Send(PacketBuilder.Ping());
                log.Add("sent    " + PacketBuilder.Ping());
                Thread.Sleep(WakeSettleMs);
            }
            catch (Exception ex)
            {
                log.Add("FAILED  ping → " + ex.Message);
                return new TransferResult { Success = false, PacketsTotal = packets.Count, Error = ex, Log = log };
            }
            foreach (var packet in packets)
            {
                if (cancel.IsCancellationRequested && !packet.IsCommit)
                {
                    log.Add("cancelled before commit");
                    return new TransferResult { Success = false, PacketsSent = sent, PacketsTotal = packets.Count, Error = new OperationCanceledException(), Log = log };
                }

                progress?.Report(new TransferProgress { Sent = sent, Total = packets.Count, Current = packet });
                try
                {
                    SendWithRetry(device, packet);
                }
                catch (Exception ex)
                {
                    log.Add($"FAILED  {packet}  → {ex.Message}");
                    return new TransferResult { Success = false, PacketsSent = sent, PacketsTotal = packets.Count, CommitSent = commitSent, Error = ex, FailedPacket = packet, Log = log };
                }

                log.Add($"sent    {packet}");
                sent++;
                if (packet.IsCommit)
                {
                    commitSent = true;
                    Thread.Sleep(CommitSettleMs);
                }
                else if (PacketGapMs > 0)
                {
                    Thread.Sleep(PacketGapMs);
                }
            }

            progress?.Report(new TransferProgress { Sent = sent, Total = packets.Count });
            return new TransferResult { Success = true, PacketsSent = sent, PacketsTotal = packets.Count, CommitSent = commitSent, Log = log };
        }

        private static void SendWithRetry(IPandaPadDevice device, Packet packet)
        {
            try
            {
                device.Send(packet);
            }
            catch (HidException ex) when (ex.IsTimeout)
            {
                Thread.Sleep(50);
                device.Send(packet);
            }
        }
    }
}

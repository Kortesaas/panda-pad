using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Application = System.Windows.Forms.Application;
using Binding = PandaPad.Core.Model.Binding;
using MouseButtons = PandaPad.Core.Model.MouseButtons;
using PandaPad.Core.Device;
using PandaPad.Core.Hardware;
using PandaPad.Core.Model;
using PandaPad.Core.Protocol;

namespace PandaPad.Diag
{
    /// <summary>
    /// PandaPad hardware diagnostics (developer tool, not shipped).
    /// Every command states whether it can change the keyboard's configuration.
    /// Commands that write mappings refuse to run without --yes.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string command = args.FirstOrDefault()?.ToLowerInvariant() ?? "help";
            bool yes = args.Contains("--yes");
            bool noCommit = args.Contains("--no-commit");
            try
            {
                switch (command)
                {
                    case "list": return List();
                    case "probe": return Probe();
                    case "listen": return Listen(args.Skip(1).FirstOrDefault(a => !a.StartsWith("--")), args.Contains("--all"));
                    case "led-try":
                    {
                        // Volatile: sends only the lighting packet, never a save command. Replug reverts it.
                        if (!yes) { Console.WriteLine("Refusing without --yes (undocumented values are possible)."); return 3; }
                        byte mode = byte.Parse(args[1]);
                        var info = HidPandaPadDevice.FindConfigurationInterface(out _) ?? throw new InvalidOperationException("PandaPad not found.");
                        using var device = HidPandaPadDevice.Open(info);
                        device.Send(PacketBuilder.Lighting((LightingMode)mode));
                        Console.WriteLine($"sent B0 18 {mode:X2} (not saved)");
                        return 0;
                    }
                    case "idle-test":
                    {
                        // Reproduces the app's conditions: open + ping, stay idle while polling the
                        // device like the app does, then write the 'identify' map WITHOUT commit (volatile).
                        if (!yes) { Console.WriteLine("Refusing without --yes (volatile key map write)."); return 3; }
                        int seconds = int.Parse(args[1]);
                        bool poll = args.Contains("--poll");
                        bool wake = args.Contains("--wake");
                        var info = HidPandaPadDevice.FindConfigurationInterface(out _) ?? throw new InvalidOperationException("PandaPad not found.");
                        using var device = HidPandaPadDevice.Open(info);
                        var end = DateTime.Now.AddSeconds(seconds);
                        while (DateTime.Now < end)
                        {
                            if (poll) HidPandaPadDevice.FindConfigurationInterface(out _);
                            Thread.Sleep(poll ? 3000 : 500);
                        }
                        var packets = PacketBuilder.ForProfile(Scenarios["identify"], includeLighting: false, commit: false).ToList();
                        if (wake)
                        {
                            device.Send(PacketBuilder.Ping());
                            Thread.Sleep(50);
                        }
                        var r = ConfigurationTransfer.Run(device, packets);
                        Console.WriteLine($"idle {seconds}s poll={poll} wake={wake}: {r.PacketsSent}/{r.PacketsTotal} sent, success={r.Success} (not committed)");
                        return r.Success ? 0 : 1;
                    }
                    case "dry-run": return Write(args.ElementAtOrDefault(1), dryRun: true, commit: !noCommit);
                    case "write":
                        if (!yes)
                        {
                            Console.WriteLine("Refusing: 'write' overwrites the keyboard's key mapping (it cannot be read back). Add --yes to proceed.");
                            return 3;
                        }
                        return Write(args.ElementAtOrDefault(1), dryRun: false, commit: !noCommit);
                    default:
                        Console.WriteLine("PandaPad.Diag <command>");
                        Console.WriteLine("  list                         [read-only]        enumerate HID interfaces of 1189:8890");
                        Console.WriteLine("  probe                        [no config change] open MI_01, ping on report IDs 0/2/3, listen for replies");
                        Console.WriteLine("  listen [file] [--all]        [read-only]        log raw input events coming from the PandaPad");
                        Console.WriteLine("  dry-run <scenario>           [read-only]        print the packets a scenario would send");
                        Console.WriteLine("  write <scenario> --yes       [OVERWRITES MAPPING] send a scenario; --no-commit skips the flash commit");
                        Console.WriteLine("  scenarios: " + string.Join(", ", Scenarios.Keys));
                        return 0;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ERROR: " + ex.Message);
                return 1;
            }
        }

        // ------------------------------------------------------------------ scenarios
        private const byte F13 = 0x68;

        private static Profile P(string name, LightingMode light, params (InputId, InputAction)[] bindings) =>
            new(Guid.Empty, name, bindings.ToDictionary(b => b.Item1, b => new Binding(b.Item2)), light);

        private static readonly Dictionary<string, Profile> Scenarios = new()
        {
            // Every input gets a unique, side-effect-free function key: identifies key numbers.
            ["identify"] = P("identify", LightingMode.Reactive,
                (InputId.Key1, KeySequenceAction.Single(Modifiers.None, F13)),
                (InputId.Key2, KeySequenceAction.Single(Modifiers.None, F13 + 1)),
                (InputId.Key3, KeySequenceAction.Single(Modifiers.None, F13 + 2)),
                (InputId.Key4, KeySequenceAction.Single(Modifiers.None, F13 + 3)),
                (InputId.Key5, KeySequenceAction.Single(Modifiers.None, F13 + 4)),
                (InputId.Key6, KeySequenceAction.Single(Modifiers.None, F13 + 5)),
                (InputId.KnobLeft, KeySequenceAction.Single(Modifiers.None, F13 + 6)),
                (InputId.KnobPress, KeySequenceAction.Single(Modifiers.None, F13 + 7)),
                (InputId.KnobRight, KeySequenceAction.Single(Modifiers.None, F13 + 8))),

            // Exercises every action family with harmless payloads.
            ["features"] = P("features", LightingMode.Cycle,
                (InputId.Key1, KeySequenceAction.Single(Modifiers.LeftCtrl | Modifiers.LeftShift, F13)),             // modifier combination
                (InputId.Key2, new KeySequenceAction(Enumerable.Range(0, 5).Select(i => new KeyStroke(Modifiers.None, (byte)(F13 + i))))), // 5-step sequence
                (InputId.Key3, new MediaAction(0x0192)),                                                            // 16-bit consumer usage (AL Calculator)
                (InputId.Key4, MouseAction.Scroll(1, Modifiers.LeftCtrl)),                                          // mouse wheel + modifier
                (InputId.Key5, MouseAction.Move(40, 0)),                                                            // relative mouse movement
                (InputId.Key6, KeySequenceAction.Single(Modifiers.RightAlt | Modifiers.RightCtrl, F13 + 5)),        // right-hand modifiers
                (InputId.KnobLeft, new MediaAction(0x00EA)),                                                        // volume down
                (InputId.KnobPress, MouseAction.Click(MouseButtons.Middle)),                                        // mouse button
                (InputId.KnobRight, new MediaAction(0x00E9))),                                                      // volume up

            ["led-off"] = P("led-off", LightingMode.Off),

            // The mapping found on the keyboard before testing (captured read-only on 2026-12-03).
            ["restore"] = P("restore", LightingMode.Reactive,
                (InputId.Key1, KeySequenceAction.Single(Modifiers.None, 0x1D)), // US 'Z' position = 'Y' on German layout
                (InputId.Key2, KeySequenceAction.Single(Modifiers.None, 0x0C)), // I
                (InputId.Key3, KeySequenceAction.Single(Modifiers.None, 0x13)), // P
                (InputId.Key4, KeySequenceAction.Single(Modifiers.None, 0x13)), // P
                (InputId.Key5, KeySequenceAction.Single(Modifiers.None, 0x0C)), // I
                (InputId.Key6, KeySequenceAction.Single(Modifiers.None, 0x08)), // E
                (InputId.KnobLeft, new MediaAction(0x00EA)),
                (InputId.KnobPress, new MediaAction(0x00CD)),
                (InputId.KnobRight, new MediaAction(0x00E9))),
        };

        private static int Write(string? scenario, bool dryRun, bool commit)
        {
            if (scenario == null || !Scenarios.TryGetValue(scenario, out var profile))
            {
                Console.WriteLine("Unknown scenario. Available: " + string.Join(", ", Scenarios.Keys));
                return 2;
            }

            var packets = scenario == "led-off"
                ? PacketBuilder.PersistentLighting(LightingMode.Off).ToList()
                : PacketBuilder.ForProfile(profile, includeLighting: false, commit: commit).ToList();
            if (scenario != "led-off" && commit)
                packets.AddRange(PacketBuilder.PersistentLighting(profile.Lighting));

            Console.WriteLine($"Scenario '{scenario}': {packets.Count} packets{(commit ? " (ends with flash commit)" : " (NO flash commit)")}");
            foreach (var p in packets)
                Console.WriteLine("  " + p);
            if (dryRun)
                return 0;

            var info = HidPandaPadDevice.FindConfigurationInterface(out _) ?? throw new InvalidOperationException("PandaPad configuration interface not found.");
            using var device = HidPandaPadDevice.Open(info);
            var result = ConfigurationTransfer.Run(device, packets);
            foreach (var line in result.Log)
                Console.WriteLine(line);
            Console.WriteLine(result.Success ? $"OK: {result.PacketsSent}/{result.PacketsTotal} packets sent, commit={result.CommitSent}" : "FAILED: " + result.Error?.Message);
            return result.Success ? 0 : 1;
        }

        // ------------------------------------------------------------------ read-only commands
        private static int List()
        {
            var all = HidEnumerator.Enumerate(DeviceLimits.VendorId, DeviceLimits.ProductId);
            Console.WriteLine($"{all.Count} HID interface(s) for 1189:8890");
            foreach (var i in all)
            {
                Console.WriteLine();
                Console.WriteLine("  " + i.DevicePath);
                Console.WriteLine(i.OpenError != 0 ? $"    query handle failed: error {i.OpenError}" : $"    {i}");
            }
            var cfg = HidPandaPadDevice.FindConfigurationInterface(out _);
            Console.WriteLine();
            Console.WriteLine(cfg == null ? "Configuration interface: not found" : "Configuration interface: " + cfg.DevicePath);
            return 0;
        }

        private static int Probe()
        {
            var candidate = HidPandaPadDevice.FindConfigurationInterface(out _);
            if (candidate == null)
            {
                Console.WriteLine("No vendor-defined MI_01 interface found.");
                return 2;
            }
            Console.WriteLine("Using " + candidate.DevicePath);
            Console.WriteLine("  " + candidate);
            using var conn = HidConnection.Open(candidate);
            var pending = conn.TryRead(150);
            Console.WriteLine(pending == null ? "  no pending input report" : "  pending input: " + Hex(pending));
            foreach (byte reportId in new byte[] { 0, 2, 3 })
            {
                try
                {
                    conn.Write(PacketBuilder.Ping().ToReport(candidate.OutputReportLength, reportId));
                    Console.WriteLine($"  report ID {reportId}: write OK");
                    var answer = conn.TryRead(400);
                    Console.WriteLine(answer == null ? "    no input report within 400 ms" : "    input: " + Hex(answer));
                }
                catch (HidException ex)
                {
                    Console.WriteLine($"  report ID {reportId}: {ex.Message}");
                }
            }
            return 0;
        }

        private static int Listen(string? file, bool all)
        {
            TextWriter output = file != null ? new SyncWriter(Console.Out, new StreamWriter(file, append: true)) : Console.Out;
            output.WriteLine($"# listen started {DateTime.Now:yyyy-MM-dd HH:mm:ss} (read-only). Stop with Ctrl+C or by deleting '{file}.run'.");
            using var listener = new Listener(output, all);
            string? sentinel = file != null ? file + ".run" : null;
            if (sentinel != null)
                File.WriteAllText(sentinel, "delete this file to stop listening");
            var timer = new System.Windows.Forms.Timer { Interval = 250 };
            timer.Tick += (_, _) =>
            {
                if (sentinel != null && !File.Exists(sentinel))
                    Application.ExitThread();
            };
            timer.Start();
            Application.Run();
            output.WriteLine("# listen stopped");
            output.Flush();
            return 0;
        }

        private static string Hex(byte[] data) => string.Join(" ", data.Take(16).Select(b => b.ToString("X2"))) + (data.Length > 16 ? $" … ({data.Length} bytes)" : "");

        private sealed class SyncWriter : TextWriter
        {
            private readonly TextWriter _a, _b;
            public SyncWriter(TextWriter a, TextWriter b) { _a = a; _b = b; }
            public override System.Text.Encoding Encoding => _a.Encoding;
            public override void Write(char value) { _a.Write(value); _b.Write(value); }
            public override void WriteLine(string? value) { _a.WriteLine(value); _b.WriteLine(value); }
            public override void Flush() { _a.Flush(); _b.Flush(); }
        }
    }
}

using System.Linq;
using PandaPad.Core.Device;
using PandaPad.Core.Model;
using PandaPad.Core.Protocol;
using Xunit;

namespace PandaPad.Core.Tests
{
    /// <summary>Byte-exact checks against packets verified on the real keyboard (docs/HARDWARE.md).</summary>
    public class PacketBuilderTests
    {
        private static string[] Hex(System.Collections.Generic.IEnumerable<Packet> packets) => packets.Select(p => p.Hex).ToArray();

        [Fact]
        public void Shortcut_has_header_then_chord()
        {
            var packets = PacketBuilder.ForInput(InputId.Key1, KeySequenceAction.Single(Modifiers.LeftCtrl | Modifiers.LeftShift, 0x16));
            Assert.Equal(new[] { "01 11 01 00 03 00 00 00", "01 11 01 01 03 16 00 00" }, Hex(packets));
        }

        [Fact]
        public void Five_step_sequence_uses_sequence_numbers_0_to_5()
        {
            var seq = new KeySequenceAction(Enumerable.Range(0, 5).Select(i => new KeyStroke(Modifiers.None, (byte)(0x68 + i))));
            var packets = PacketBuilder.ForInput(InputId.Key2, seq);
            Assert.Equal(6, packets.Count);
            Assert.Equal("02 11 05 00 00 00 00 00", packets[0].Hex);
            Assert.Equal("02 11 05 05 00 6C 00 00", packets[5].Hex);
        }

        [Fact]
        public void Too_long_sequence_is_rejected()
        {
            var seq = new KeySequenceAction(Enumerable.Repeat(new KeyStroke(Modifiers.None, 4), 6));
            Assert.Throws<System.ArgumentException>(() => PacketBuilder.ForInput(InputId.Key1, seq));
        }

        [Fact]
        public void Unassigned_input_sends_header_only()
        {
            Assert.Equal(new[] { "0E 11 01 00 00 00 00 00" }, Hex(PacketBuilder.ForInput(InputId.KnobPress, NoAction.Instance)));
        }

        [Fact]
        public void Media_uses_16_bit_little_endian_usage()
        {
            Assert.Equal("0D 12 EA 00 00 00 00 00", PacketBuilder.ForInput(InputId.KnobLeft, new MediaAction(0xEA)).Single().Hex);
            Assert.Equal("03 12 92 01 00 00 00 00", PacketBuilder.ForInput(InputId.Key3, new MediaAction(0x192)).Single().Hex);
        }

        [Fact]
        public void Mouse_layout_is_buttons_dx_dy_wheel_modifiers()
        {
            Assert.Equal("04 13 00 00 00 01 01 00", PacketBuilder.ForInput(InputId.Key4, MouseAction.Scroll(1, Modifiers.LeftCtrl)).Single().Hex);
            Assert.Equal("05 13 00 28 00 00 00 00", PacketBuilder.ForInput(InputId.Key5, MouseAction.Move(40, 0)).Single().Hex);
            Assert.Equal("01 13 00 00 00 FF 00 00", PacketBuilder.ForInput(InputId.Key1, MouseAction.Scroll(-1)).Single().Hex);
            Assert.Equal("0E 13 04 00 00 00 00 00", PacketBuilder.ForInput(InputId.KnobPress, MouseAction.Click(MouseButtons.Middle)).Single().Hex);
        }

        [Fact]
        public void Profile_transfer_rewrites_all_inputs_and_commits_once_at_end_of_keymap()
        {
            var profile = Profile.CreateBlank("t").With(InputId.Key1, new Binding(KeySequenceAction.Single(Modifiers.None, 0x04)));
            var packets = PacketBuilder.ForProfile(profile, includeLighting: true);

            // 9 inputs: key1 has 2 packets, others 1 header each = 10, + commit + 3 lighting packets
            Assert.Equal(14, packets.Count);
            Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 13, 14, 15 }, packets.Take(10).Select(p => p.Payload[0]).Distinct().ToArray());
            Assert.Equal("AA AA 00 00 00 00 00 00", packets[10].Hex);
            Assert.Equal(new[] { "A1 01 00 00 00 00 00 00", "B0 18 00 00 00 00 00 00", "AA A1 00 00 00 00 00 00" }, Hex(packets.Skip(11)));
            Assert.Equal(2, packets.Count(p => p.IsCommit));
        }

        [Fact]
        public void Redundant_pass_repeats_the_key_map_before_a_single_commit()
        {
            var profile = Profile.CreateBlank("t").With(InputId.Key1, new Binding(KeySequenceAction.Single(Modifiers.None, 0x04)));
            var once = PacketBuilder.ForProfile(profile, includeLighting: false, keyMapPasses: 1);
            var twice = PacketBuilder.ForProfile(profile, includeLighting: false, keyMapPasses: 2);
            Assert.Equal(once.Count * 2 - 1, twice.Count);
            Assert.Single(twice, p => p.IsCommit);
            Assert.True(twice.Last().IsCommit);
            var sim = new SimulatedPandaPadDevice();
            Assert.True(ConfigurationTransfer.Run(sim, twice).Success);
            Assert.Equal(profile[InputId.Key1].Action, sim.Committed[InputId.Key1]);
            Assert.Equal(NoAction.Instance, sim.Committed[InputId.Key2]);
        }

        [Fact]
        public void Without_commit_nothing_persistent_is_sent()
        {
            var packets = PacketBuilder.ForProfile(Profile.CreateBlank("t"), includeLighting: true, commit: false);
            Assert.DoesNotContain(packets, p => p.IsCommit);
            Assert.Equal("B0 18 00 00 00 00 00 00", packets.Last().Hex);
        }

        [Fact]
        public void Report_is_report_id_3_plus_payload_padded_to_65_bytes()
        {
            var report = PacketBuilder.Commit().ToReport(65);
            Assert.Equal(65, report.Length);
            Assert.Equal(new byte[] { 3, 0xAA, 0xAA, 0 }, report.Take(4).ToArray());
            Assert.All(report.Skip(9), b => Assert.Equal(0, b));
        }

        [Fact]
        public void Simulator_round_trips_a_profile_through_the_packets()
        {
            var profile = Profile.CreateBlank("t")
                .With(InputId.Key1, new Binding(new KeySequenceAction(new KeyStroke(Modifiers.LeftCtrl, 0x06), new KeyStroke(Modifiers.None, 0x19))))
                .With(InputId.Key2, new Binding(new MediaAction(0x192)))
                .With(InputId.KnobLeft, new Binding(MouseAction.Scroll(-1, Modifiers.LeftCtrl)))
                .WithLighting(LightingMode.Cycle);
            var sim = new SimulatedPandaPadDevice();
            var result = ConfigurationTransfer.Run(sim, PacketBuilder.ForProfile(profile));
            Assert.True(result.Success);
            foreach (var input in Inputs.All)
                Assert.Equal(profile[input].Action, sim.Committed[input]);
            Assert.Equal(LightingMode.Cycle, sim.CommittedLighting);
        }

        [Fact]
        public void Interrupted_transfer_never_reaches_commit()
        {
            var sim = new SimulatedPandaPadDevice { FailAfterPackets = 4 };
            var result = ConfigurationTransfer.Run(sim, PacketBuilder.ForProfile(Profile.CreateBlank("t")));
            Assert.False(result.Success);
            Assert.False(result.CommitSent);
            Assert.Equal(0, sim.CommitCount);
            Assert.Empty(sim.Committed);
        }
    
        [Fact]
        public void Open_app_sends_ctrl_alt_f13_plus_input_index()
        {
            // Key1 → Ctrl+Alt+F13 (0x68), KnobRight (9th input) → Ctrl+Alt+F21 (0x70)
            Assert.Equal(new[] { "01 11 01 00 05 00 00 00", "01 11 01 01 05 68 00 00" },
                Hex(PacketBuilder.ForInput(InputId.Key1, new LaunchAppAction(@"C:\Windows
otepad.exe"))));
            Assert.Equal("0F 11 01 01 05 70 00 00", PacketBuilder.ForInput(InputId.KnobRight, new LaunchAppAction("x")).Last().Hex);
            Assert.Equal(0x7C, AppHotkeys.VirtualKey(InputId.Key1));
            Assert.Equal(0x84, AppHotkeys.VirtualKey(InputId.KnobRight));
            Assert.Equal(9, Inputs.All.Select(i => AppHotkeys.For(i).Usage).Distinct().Count());
        }
    }
}

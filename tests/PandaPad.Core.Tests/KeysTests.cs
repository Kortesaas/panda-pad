using System.Linq;
using PandaPad.Core.Keys;
using PandaPad.Core.Model;
using Xunit;

namespace PandaPad.Core.Tests
{
    public class KeysTests
    {
        [Fact]
        public void German_layout_swaps_y_and_z()
        {
            Assert.Equal("Z", KeyCatalog.Label(0x1D, KeyLayout.US, UiLanguage.English));
            Assert.Equal("Y", KeyCatalog.Label(0x1D, KeyLayout.German, UiLanguage.German));
            // The original PandaPad mapping: 1D 0C 13 13 0C 08 types "yippie" on a German PC.
            var seq = new KeySequenceAction(new byte[] { 0x1D, 0x0C, 0x13, 0x13, 0x0C }.Select(u => new KeyStroke(Modifiers.None, u)));
            Assert.Equal("yippi", ActionText.AsText(seq, KeyLayout.German));
            Assert.Equal("zippi", ActionText.AsText(seq, KeyLayout.US));
        }

        [Fact]
        public void Named_keys_are_localized()
        {
            Assert.Equal("Entf", KeyCatalog.Label(0x4C, KeyLayout.German, UiLanguage.German));
            Assert.Equal("Delete", KeyCatalog.Label(0x4C, KeyLayout.German, UiLanguage.English));
            Assert.Equal("Strg + Umschalt + S", KeyCatalog.ChordLabel(new KeyStroke(Modifiers.LeftCtrl | Modifiers.LeftShift, 0x16), KeyLayout.German, UiLanguage.German));
            Assert.Equal("Ctrl + Shift + S", KeyCatalog.ChordLabel(new KeyStroke(Modifiers.LeftCtrl | Modifiers.LeftShift, 0x16), KeyLayout.US, UiLanguage.English));
        }

        [Theory]
        [InlineData('@', KeyLayout.German, Modifiers.RightAlt, 0x14)]
        [InlineData('@', KeyLayout.US, Modifiers.LeftShift, 0x1F)]
        [InlineData('z', KeyLayout.German, Modifiers.None, 0x1C)]
        [InlineData('ß', KeyLayout.German, Modifiers.None, 0x2D)]
        [InlineData('?', KeyLayout.German, Modifiers.LeftShift, 0x2D)]
        [InlineData('#', KeyLayout.German, Modifiers.None, 0x32)]
        [InlineData('€', KeyLayout.German, Modifiers.RightAlt, 0x08)]
        public void Characters_map_to_layout_specific_chords(char c, KeyLayout layout, Modifiers mods, byte usage)
        {
            var chord = KeyCatalog.ChordFor(c, layout);
            Assert.NotNull(chord);
            Assert.Equal(mods, chord!.Value.Modifiers);
            Assert.Equal(usage, chord.Value.Usage);
            Assert.Equal(c.ToString(), KeyCatalog.TypedText(usage, mods, layout));
        }

        [Fact]
        public void Typed_text_is_null_for_real_shortcuts()
        {
            Assert.Null(KeyCatalog.TypedText(0x06, Modifiers.LeftCtrl, KeyLayout.US));
            Assert.Null(KeyCatalog.TypedText(0x3A, Modifiers.None, KeyLayout.US)); // F1
        }

        [Theory]
        [InlineData(0x2C, false, 0x1D)] // German Y key position
        [InlineData(0x15, false, 0x1C)] // German Z key position
        [InlineData(0x4B, true, 0x50)]  // left arrow
        [InlineData(0x1D, true, 0xE4)]  // right ctrl
        [InlineData(0x56, false, 0x64)] // ISO < key
        [InlineData(0x64, false, 0x68)] // F13
        public void Scan_codes_translate_to_usages(int scan, bool extended, byte usage)
        {
            Assert.Equal(usage, ScanCodes.ToUsage(scan, extended));
        }

        [Fact]
        public void Every_starter_route_builds_for_both_layouts()
        {
            foreach (var starter in StarterRoutes.All)
            foreach (var layout in new[] { KeyLayout.US, KeyLayout.German })
            {
                var profile = starter.Create(layout, UiLanguage.English);
                Assert.True(Validation.ProfileValidator.CanWrite(Validation.ProfileValidator.Validate(profile)), starter.Id);
            }
            // Ctrl+Z (undo) must use the key labelled Z on each layout.
            var de = StarterRoutes.All.First(s => s.Id == "everyday").Create(KeyLayout.German, UiLanguage.German);
            Assert.Equal(0x1C, ((KeySequenceAction)de[InputId.Key3].Action).Steps[0].Usage);
            var us = StarterRoutes.All.First(s => s.Id == "everyday").Create(KeyLayout.US, UiLanguage.English);
            Assert.Equal(0x1D, ((KeySequenceAction)us[InputId.Key3].Action).Steps[0].Usage);
        }

        [Fact]
        public void Yippie_default_reproduces_the_original_keyboard_setup_on_german_layout()
        {
            var p = StarterRoutes.All.First().Create(KeyLayout.German, UiLanguage.German);
            Assert.Equal("Yippie", p.Name);
            // Captured from the keyboard before testing: usages 1D 0C 13 13 0C 08, knob Vol- / Play-Pause / Vol+.
            var usages = new[] { InputId.Key1, InputId.Key2, InputId.Key3, InputId.Key4, InputId.Key5, InputId.Key6 }
                .Select(i => ((KeySequenceAction)p[i].Action).Steps.Single()).ToList();
            Assert.All(usages, s => Assert.Equal(Modifiers.None, s.Modifiers));
            Assert.Equal(new byte[] { 0x1D, 0x0C, 0x13, 0x13, 0x0C, 0x08 }, usages.Select(s => s.Usage).ToArray());
            Assert.Equal(new MediaAction(0xEA), p[InputId.KnobLeft].Action);
            Assert.Equal(new MediaAction(0xCD), p[InputId.KnobPress].Action);
            Assert.Equal(new MediaAction(0xE9), p[InputId.KnobRight].Action);
            // On a US layout the same route types y as well (usage 0x1C there).
            var us = StarterRoutes.All.First().Create(KeyLayout.US, UiLanguage.English);
            Assert.Equal(0x1C, ((KeySequenceAction)us[InputId.Key1].Action).Steps[0].Usage);
        }

        [Fact]
        public void Media_and_mouse_get_friendly_names()
        {
            Assert.Equal("Volume up", ActionText.Short(new MediaAction(0xE9), KeyLayout.US, UiLanguage.English));
            Assert.Equal("Lauter", ActionText.Short(new MediaAction(0xE9), KeyLayout.German, UiLanguage.German));
            Assert.StartsWith("Zoom in", ActionText.Short(MouseAction.Scroll(1, Modifiers.LeftCtrl), KeyLayout.US, UiLanguage.English));
        }
    }
}

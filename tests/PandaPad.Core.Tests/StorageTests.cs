using System;
using System.IO;
using System.Linq;
using PandaPad.Core.Model;
using PandaPad.Core.Storage;
using PandaPad.Core.Validation;
using Xunit;

namespace PandaPad.Core.Tests
{
    public sealed class StorageTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "PandaPadTests", Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }

        private static Profile Sample() => Profile.CreateBlank("Climb \"night\" ✓")
            .With(InputId.Key1, new Binding(new KeySequenceAction(new KeyStroke(Modifiers.LeftCtrl, 0x06), new KeyStroke(Modifiers.RightAlt, 0x14)), "Copy"))
            .With(InputId.Key3, new Binding(new MediaAction(0x192)))
            .With(InputId.KnobLeft, new Binding(MouseAction.Scroll(-1, Modifiers.LeftCtrl)))
            .With(InputId.KnobPress, new Binding(new MouseAction(MouseButtons.Left, -5, 7)))
            .With(InputId.Key6, new Binding(new LaunchAppAction(@"C:\Windows\System32
otepad.exe")))
            .WithLighting(LightingMode.Cycle);

        [Fact]
        public void Route_round_trips_through_json()
        {
            var p = Sample();
            var back = ProfileSerializer.Deserialize(ProfileSerializer.Serialize(p));
            Assert.Equal(p.Id, back.Id);
            Assert.True(p.SameContent(back));
            Assert.Equal(ProfileSerializer.ConfigurationFingerprint(p), ProfileSerializer.ConfigurationFingerprint(back));
        }

        [Fact]
        public void Fingerprint_ignores_labels_and_name_but_not_actions()
        {
            var p = Sample();
            Assert.Equal(ProfileSerializer.ConfigurationFingerprint(p), ProfileSerializer.ConfigurationFingerprint(p.WithName("x").With(InputId.Key1, p[InputId.Key1].WithLabel("y"))));
            Assert.NotEqual(ProfileSerializer.ConfigurationFingerprint(p), ProfileSerializer.ConfigurationFingerprint(p.WithLighting(LightingMode.Off)));
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("{\"format\":\"other\"}")]
        [InlineData("{\"format\":\"pandapad-route\",\"version\":99}")]
        [InlineData("{\"format\":\"pandapad-route\",\"version\":1,\"inputs\":{\"key9\":{}}}")]
        [InlineData("{\"format\":\"pandapad-route\",\"version\":1,\"inputs\":{\"key1\":{\"action\":{\"type\":\"keys\",\"steps\":[{\"usage\":999}]}}}}")]
        public void Invalid_files_are_rejected_with_format_exception(string json)
        {
            Assert.Throws<FormatException>(() => ProfileSerializer.Deserialize(json));
        }

        [Fact]
        public void Store_saves_loads_deletes_and_skips_corrupt_files()
        {
            var store = new ProfileStore(_dir);
            var a = Sample();
            var b = Profile.CreateBlank("B");
            store.Save(a);
            store.Save(b);
            store.Save(a.WithName("A2"));
            File.WriteAllText(Path.Combine(_dir, "broken" + ProfileSerializer.FileExtension), "{oops");

            var loaded = store.LoadAll(out var problems);
            Assert.Equal(2, loaded.Count);
            Assert.Contains(loaded, p => p.Name == "A2");
            Assert.Single(problems);

            store.Delete(b.Id);
            Assert.Single(store.LoadAll(out _));
        }

        [Fact]
        public void Import_creates_a_new_identity_and_export_round_trips()
        {
            var a = Sample();
            string file = Path.Combine(_dir, "export" + ProfileSerializer.FileExtension);
            Directory.CreateDirectory(_dir);
            ProfileStore.Export(a, file);
            var imported = ProfileStore.Import(file);
            Assert.NotEqual(a.Id, imported.Id);
            Assert.True(a.SameConfiguration(imported));
        }

        [Fact]
        public void Settings_round_trip_including_device_snapshot_and_macros()
        {
            var s = new AppSettings
            {
                Theme = ThemePreference.System,
                Language = LanguagePreference.German,
                Layout = LayoutPreference.German,
                ActiveRouteId = Guid.NewGuid(),
                WelcomeSeen = true,
                Macros = { new SavedMacro { Name = "Hi", Steps = new[] { new KeyStroke(Modifiers.LeftShift, 0x0B), new KeyStroke(Modifiers.None, 0x0C) } } },
                Device = new DeviceRecord { RouteId = Guid.NewGuid(), RouteName = "R", Fingerprint = "abc", WrittenUtc = new DateTime(2026, 12, 24, 18, 0, 0, DateTimeKind.Utc), Snapshot = Sample() },
            };
            var back = AppSettings.FromJson(s.ToJson());
            Assert.Equal(ThemePreference.System, back.Theme);
            Assert.Equal(LanguagePreference.German, back.Language);
            Assert.Equal(s.ActiveRouteId, back.ActiveRouteId);
            Assert.Equal("Hi", back.Macros.Single().Name);
            Assert.Equal(2, back.Macros.Single().Steps.Count);
            Assert.Equal(s.Device.WrittenUtc, back.Device!.WrittenUtc);
            Assert.True(back.Device.Snapshot!.SameConfiguration(Sample()));
            Assert.Null(back.Device.PendingTransferUtc);
        }

        [Fact]
        public void Broken_settings_fall_back_to_defaults()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(AppSettings.PathIn(_dir), "{{{");
            var s = AppSettings.Load(_dir);
            Assert.Equal(ThemePreference.Dark, s.Theme);
            Assert.Equal(LanguagePreference.German, s.Language);
            Assert.True(File.Exists(AppSettings.PathIn(_dir) + ".broken"));
        }

        [Fact]
        public void Validator_flags_firmware_limits()
        {
            var tooLong = new KeySequenceAction(Enumerable.Repeat(new KeyStroke(Modifiers.None, 4), 6));
            var p = Profile.CreateBlank("v")
                .With(InputId.Key1, new Binding(tooLong))
                .With(InputId.Key2, new Binding(new KeySequenceAction(new KeyStroke(Modifiers.None, 0))))
                .With(InputId.Key3, new Binding(new MediaAction(0)))
                .With(InputId.Key4, new Binding(new MouseAction(MouseButtons.None)))
                .With(InputId.Key5, new Binding(new LaunchAppAction("")))
                .With(InputId.Key6, new Binding(new LaunchAppAction(@"C:\does
ot\exist.exe")));
            var issues = ProfileValidator.Validate(p);
            Assert.Contains(issues, i => i.Input == InputId.Key1 && i.Code == "sequenceTooLong");
            Assert.Contains(issues, i => i.Input == InputId.Key2 && i.Code == "stepEmpty");
            Assert.Contains(issues, i => i.Input == InputId.Key3 && i.Code == "mediaInvalid");
            Assert.Contains(issues, i => i.Input == InputId.Key4 && i.Code == "mouseEmpty");
            Assert.Contains(issues, i => i.Input == InputId.Key5 && i.Code == "appEmpty" && i.Severity == IssueSeverity.Error);
            Assert.Contains(issues, i => i.Input == InputId.Key6 && i.Code == "appMissing" && i.Severity == IssueSeverity.Warning);
            Assert.False(ProfileValidator.CanWrite(issues));
            Assert.True(ProfileValidator.CanWrite(ProfileValidator.Validate(Sample())));
        }

        [Fact]
        public void Json_handles_escapes_unicode_and_numbers()
        {
            var text = "{\"a\":\"\\u00e4\\n\\\"\",\"b\":[1,-2.5,true,null],\"c\":{}}";
            var o = (System.Collections.Generic.Dictionary<string, object?>)Json.Parse(text)!;
            Assert.Equal("ä\n\"", o["a"]);
            var back = Json.Parse(Json.Write(o));
            Assert.Equal(Json.Write(o), Json.Write(back));
        }
    }
}

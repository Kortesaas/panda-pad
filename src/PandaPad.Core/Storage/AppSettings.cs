using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using PandaPad.Core.Model;

namespace PandaPad.Core.Storage
{
    public enum ThemePreference { Dark, Light, System }
    public enum LanguagePreference { System, English, German }
    public enum LayoutPreference { System, US, German }

    /// <summary>A named, reusable key sequence ("macro") kept in the local library.</summary>
    public sealed class SavedMacro
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public string Name { get; init; } = "";
        public IReadOnlyList<KeyStroke> Steps { get; init; } = Array.Empty<KeyStroke>();
    }

    /// <summary>
    /// What this computer last wrote to the keyboard. This is the only knowledge
    /// PandaPad has about the device's contents: the keyboard cannot be read back.
    /// </summary>
    public sealed class DeviceRecord
    {
        public Guid RouteId { get; init; }
        public string RouteName { get; init; } = "";
        public string Fingerprint { get; init; } = "";
        public DateTime WrittenUtc { get; init; }

        /// <summary>The exact configuration that was written, kept so it can be shown and restored.</summary>
        public Profile? Snapshot { get; init; }

        /// <summary>Set while a transfer is running; non-null at startup means the last transfer was interrupted.</summary>
        public DateTime? PendingTransferUtc { get; init; }
    }

    /// <summary>Application settings, the macro library and the device record (settings.json).</summary>
    public sealed class AppSettings
    {
        public ThemePreference Theme { get; set; } = ThemePreference.Dark;
        public LanguagePreference Language { get; set; } = LanguagePreference.System;
        public LayoutPreference Layout { get; set; } = LayoutPreference.System;
        public Guid? ActiveRouteId { get; set; }
        public bool WelcomeSeen { get; set; }
        public bool ShowPressFeedback { get; set; } = true;
        public List<SavedMacro> Macros { get; set; } = new();
        public DeviceRecord? Device { get; set; }
        public double? WindowWidth { get; set; }
        public double? WindowHeight { get; set; }
        public bool WindowMaximized { get; set; }

        public static string PathIn(string root) => Path.Combine(root, "settings.json");

        public static AppSettings Load(string root)
        {
            string path = PathIn(root);
            if (!File.Exists(path))
                return new AppSettings();
            try
            {
                return FromJson(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception ex) when (ex is FormatException or IOException or InvalidCastException)
            {
                // Keep the broken file for inspection and start with defaults.
                try { File.Copy(path, path + ".broken", overwrite: true); } catch (IOException) { }
                return new AppSettings();
            }
        }

        public void Save(string root) => ProfileStore.AtomicWrite(PathIn(root), ToJson());

        public string ToJson()
        {
            var o = new Dictionary<string, object?>
            {
                ["version"] = 1,
                ["theme"] = Theme.ToString().ToLowerInvariant(),
                ["language"] = Language.ToString().ToLowerInvariant(),
                ["layout"] = Layout.ToString().ToLowerInvariant(),
                ["activeRoute"] = ActiveRouteId?.ToString("D"),
                ["welcomeSeen"] = WelcomeSeen,
                ["pressFeedback"] = ShowPressFeedback,
                ["window"] = new Dictionary<string, object?> { ["width"] = WindowWidth, ["height"] = WindowHeight, ["maximized"] = WindowMaximized },
                ["macros"] = Macros.Select(m => (object?)new Dictionary<string, object?>
                {
                    ["id"] = m.Id.ToString("D"),
                    ["name"] = m.Name,
                    ["action"] = ProfileSerializer.WriteAction(new KeySequenceAction(m.Steps)),
                }).ToList(),
            };
            if (Device != null)
            {
                o["device"] = new Dictionary<string, object?>
                {
                    ["routeId"] = Device.RouteId.ToString("D"),
                    ["routeName"] = Device.RouteName,
                    ["fingerprint"] = Device.Fingerprint,
                    ["written"] = Device.WrittenUtc.ToString("o", CultureInfo.InvariantCulture),
                    ["pendingTransfer"] = Device.PendingTransferUtc?.ToString("o", CultureInfo.InvariantCulture),
                    ["snapshot"] = Device.Snapshot != null ? Json.Parse(ProfileSerializer.Serialize(Device.Snapshot)) : null,
                };
            }
            return Json.Write(o);
        }

        public static AppSettings FromJson(string json)
        {
            var o = Json.AsObject(Json.Parse(json), "settings");
            var s = new AppSettings
            {
                Theme = Enum.TryParse<ThemePreference>(o.GetString("theme"), true, out var t) ? t : ThemePreference.Dark,
                Language = Enum.TryParse<LanguagePreference>(o.GetString("language"), true, out var l) ? l : LanguagePreference.System,
                Layout = Enum.TryParse<LayoutPreference>(o.GetString("layout"), true, out var k) ? k : LayoutPreference.System,
                ActiveRouteId = Guid.TryParse(o.GetString("activeRoute"), out var a) ? a : null,
                WelcomeSeen = o.GetBool("welcomeSeen") ?? false,
                ShowPressFeedback = o.GetBool("pressFeedback") ?? true,
            };
            if (o.TryGetValue("window", out var w) && w is Dictionary<string, object?> win)
            {
                s.WindowWidth = win.GetNumber("width");
                s.WindowHeight = win.GetNumber("height");
                s.WindowMaximized = win.GetBool("maximized") ?? false;
            }
            if (o.TryGetValue("macros", out var m) && m is List<object?> macros)
            {
                foreach (var item in macros.OfType<Dictionary<string, object?>>())
                {
                    try
                    {
                        var action = item.TryGetValue("action", out var act) && act is Dictionary<string, object?> ad ? ProfileSerializer.ReadAction(ad) : null;
                        if (action is KeySequenceAction seq)
                            s.Macros.Add(new SavedMacro { Id = Guid.TryParse(item.GetString("id"), out var id) ? id : Guid.NewGuid(), Name = item.GetString("name") ?? "Macro", Steps = seq.Steps });
                    }
                    catch (FormatException) { /* skip a single broken macro */ }
                }
            }
            if (o.TryGetValue("device", out var d) && d is Dictionary<string, object?> dev)
            {
                Profile? snapshot = null;
                if (dev.TryGetValue("snapshot", out var snap) && snap != null)
                {
                    try { snapshot = ProfileSerializer.Deserialize(Json.Write(snap)); }
                    catch (FormatException) { }
                }
                s.Device = new DeviceRecord
                {
                    RouteId = Guid.TryParse(dev.GetString("routeId"), out var rid) ? rid : Guid.Empty,
                    RouteName = dev.GetString("routeName") ?? "",
                    Fingerprint = dev.GetString("fingerprint") ?? "",
                    WrittenUtc = DateTime.TryParse(dev.GetString("written"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var wd) ? wd.ToUniversalTime() : DateTime.MinValue,
                    PendingTransferUtc = DateTime.TryParse(dev.GetString("pendingTransfer"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var pd) ? pd.ToUniversalTime() : null,
                    Snapshot = snapshot,
                };
            }
            return s;
        }
    }
}

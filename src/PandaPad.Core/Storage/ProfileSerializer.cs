using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PandaPad.Core.Model;

namespace PandaPad.Core.Storage
{
    /// <summary>
    /// Reads and writes Routes as JSON (*.pandaroute). The format is versioned and
    /// stores HID codes as numbers so files stay valid regardless of UI language or
    /// keyboard layout.
    /// </summary>
    public static class ProfileSerializer
    {
        public const string FormatName = "pandapad-route";
        public const int FormatVersion = 1;
        public const string FileExtension = ".pandaroute";

        public static string Serialize(Profile profile)
        {
            var inputs = new Dictionary<string, object?>();
            foreach (var input in Inputs.All)
            {
                var binding = profile[input];
                if (binding.IsEmpty && binding.Label == null)
                    continue;
                var entry = new Dictionary<string, object?> { ["action"] = WriteAction(binding.Action) };
                if (binding.Label != null)
                    entry["label"] = binding.Label;
                inputs[input.ToKey()] = entry;
            }

            var root = new Dictionary<string, object?>
            {
                ["format"] = FormatName,
                ["version"] = FormatVersion,
                ["id"] = profile.Id.ToString("D"),
                ["name"] = profile.Name,
                ["lighting"] = profile.Lighting.ToString().ToLowerInvariant(),
                ["created"] = profile.CreatedUtc.ToString("o", CultureInfo.InvariantCulture),
                ["modified"] = profile.ModifiedUtc.ToString("o", CultureInfo.InvariantCulture),
                ["inputs"] = inputs,
            };
            return Json.Write(root);
        }

        public static Dictionary<string, object?> WriteAction(InputAction action) => action switch
        {
            NoAction => new Dictionary<string, object?> { ["type"] = "none" },
            KeySequenceAction seq => new Dictionary<string, object?>
            {
                ["type"] = "keys",
                ["steps"] = seq.Steps.Select(s => (object?)new Dictionary<string, object?> { ["modifiers"] = (int)s.Modifiers, ["usage"] = (int)s.Usage }).ToList(),
            },
            MediaAction m => new Dictionary<string, object?> { ["type"] = "media", ["usage"] = (int)m.Usage },
            MouseAction m => new Dictionary<string, object?>
            {
                ["type"] = "mouse", ["buttons"] = (int)m.Buttons, ["dx"] = (int)m.DeltaX, ["dy"] = (int)m.DeltaY,
                ["wheel"] = (int)m.Wheel, ["modifiers"] = (int)m.Modifiers,
            },
            LaunchAppAction a => new Dictionary<string, object?> { ["type"] = "app", ["path"] = a.Path },
            _ => throw new NotSupportedException(action.GetType().Name),
        };

        /// <summary>Parse a route file. Throws <see cref="FormatException"/> with a readable message on invalid input.</summary>
        public static Profile Deserialize(string json)
        {
            object? parsed;
            try { parsed = Json.Parse(json); }
            catch (Json.JsonException ex) { throw new FormatException("The file is not valid JSON: " + ex.Message, ex); }

            var root = Json.AsObject(parsed, "root");
            if (root.GetString("format") != FormatName)
                throw new FormatException("This is not a PandaPad route file.");
            int version = root.GetInt("version", 0, 0, int.MaxValue);
            if (version < 1 || version > FormatVersion)
                throw new FormatException($"Unsupported route file version {version}.");

            Guid id = Guid.TryParse(root.GetString("id"), out var g) ? g : Guid.NewGuid();
            string name = root.GetString("name") ?? "Route";
            LightingMode lighting = ParseLighting(root.GetString("lighting"));
            DateTime created = ParseDate(root.GetString("created")) ?? DateTime.UtcNow;
            DateTime modified = ParseDate(root.GetString("modified")) ?? created;

            var bindings = new Dictionary<InputId, Binding>();
            if (root.TryGetValue("inputs", out var inputsObj) && inputsObj != null)
            {
                foreach (var kv in Json.AsObject(inputsObj, "inputs"))
                {
                    if (!Inputs.TryParse(kv.Key, out var input))
                        throw new FormatException($"Unknown input '{kv.Key}'.");
                    var entry = Json.AsObject(kv.Value, kv.Key);
                    var action = entry.TryGetValue("action", out var a) && a != null ? ReadAction(Json.AsObject(a, kv.Key + ".action")) : NoAction.Instance;
                    bindings[input] = new Binding(action, entry.GetString("label"));
                }
            }

            return new Profile(id, name, bindings, lighting, created, modified);
        }

        public static InputAction ReadAction(Dictionary<string, object?> o)
        {
            string type = o.GetString("type") ?? "none";
            switch (type)
            {
                case "none":
                    return NoAction.Instance;
                case "keys":
                {
                    if (!(o.TryGetValue("steps", out var s) && s is List<object?> list))
                        throw new FormatException("Key action without steps.");
                    var steps = list.Select(item =>
                    {
                        var step = Json.AsObject(item, "step");
                        return new KeyStroke((Modifiers)step.GetInt("modifiers", 0, 0, 255), (byte)step.GetInt("usage", 0, 0, 255));
                    }).ToList();
                    return new KeySequenceAction(steps);
                }
                case "media":
                    return new MediaAction((ushort)o.GetInt("usage", 0, 0, 0xFFFF));
                case "mouse":
                    return new MouseAction(
                        (MouseButtons)o.GetInt("buttons", 0, 0, 255),
                        (sbyte)o.GetInt("dx", 0, -127, 127),
                        (sbyte)o.GetInt("dy", 0, -127, 127),
                        (sbyte)o.GetInt("wheel", 0, -127, 127),
                        (Modifiers)o.GetInt("modifiers", 0, 0, 255));
                case "app":
                    return new LaunchAppAction(o.GetString("path") ?? "");
                default:
                    throw new FormatException($"Unknown action type '{type}'.");
            }
        }

        private static LightingMode ParseLighting(string? s) => s?.ToLowerInvariant() switch
        {
            "off" => LightingMode.Off,
            "cycle" => LightingMode.Cycle,
            "reactive" => LightingMode.Reactive,
            _ => LightingMode.Off,
        };

        private static DateTime? ParseDate(string? s) =>
            DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToUniversalTime() : null;

        /// <summary>Canonical fingerprint of what the device would contain (actions + lighting).</summary>
        public static string ConfigurationFingerprint(Profile p)
        {
            var parts = Inputs.All.Select(i => i.ToKey() + "=" + Json.Write(WriteAction(p[i].Action), indent: false)).ToList();
            parts.Add("lighting=" + p.Lighting);
            using var sha = System.Security.Cryptography.SHA256.Create();
            var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", parts)));
            return BitConverter.ToString(hash, 0, 12).Replace("-", "").ToLowerInvariant();
        }
    }
}

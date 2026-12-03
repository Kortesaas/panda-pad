using System;
using System.Collections.Generic;
using System.Linq;

namespace PandaPad.Core.Keys
{
    public enum UiLanguage { English, German }

    /// <summary>The host keyboard layout used to show what a HID usage will type.</summary>
    public enum KeyLayout { US, German }

    public enum KeyCategory { Letter, Digit, Symbol, Editing, Navigation, Function, Numpad, Modifier, System }

    /// <summary>A keyboard key the device can send (one HID usage on the keyboard page).</summary>
    public sealed class KeyInfo
    {
        public byte Usage { get; }
        public KeyCategory Category { get; }
        public string EnglishName { get; }
        public string GermanName { get; }

        /// <summary>For printable keys the label comes from the layout table instead.</summary>
        public bool IsPrintable { get; }

        public KeyInfo(byte usage, KeyCategory category, string englishName, string? germanName = null, bool printable = false)
        {
            Usage = usage;
            Category = category;
            EnglishName = englishName;
            GermanName = germanName ?? englishName;
            IsPrintable = printable;
        }
    }

    /// <summary>
    /// Catalog of HID keyboard usages with names in English and German and the
    /// characters they produce on US and German (QWERTZ) layouts. The device sends
    /// positional usages, so labels must always be derived through a layout.
    /// </summary>
    public static class KeyCatalog
    {
        private static readonly Dictionary<byte, KeyInfo> ByUsage = new();

        // (normal, shifted, altgr) per layout for printable usages.
        private static readonly Dictionary<byte, (string n, string s, string? a)> Us = new();
        private static readonly Dictionary<byte, (string n, string s, string? a)> De = new();

        public static IReadOnlyCollection<KeyInfo> All => ByUsage.Values;

        static KeyCatalog()
        {
            // Letters
            for (int i = 0; i < 26; i++)
            {
                byte usage = (byte)(0x04 + i);
                char c = (char)('a' + i);
                Add(usage, KeyCategory.Letter, c.ToString().ToUpperInvariant(), printable: true);
                Us[usage] = (c.ToString(), char.ToUpperInvariant(c).ToString(), null);
                De[usage] = (c.ToString(), char.ToUpperInvariant(c).ToString(), null);
            }
            // QWERTZ: Y and Z swap positions.
            De[0x1C] = ("z", "Z", null);
            De[0x1D] = ("y", "Y", null);
            De[0x14] = ("q", "Q", "@");
            De[0x08] = ("e", "E", "€");
            De[0x10] = ("m", "M", "µ");

            // Digit row
            string usShift = "!@#$%^&*()";
            string deShift = "!\"§$%&/()=";
            string?[] deAltGr = { null, "²", "³", null, null, null, "{", "[", "]", "}" };
            for (int i = 0; i < 10; i++)
            {
                byte usage = (byte)(0x1E + i);
                string digit = i == 9 ? "0" : (i + 1).ToString();
                Add(usage, KeyCategory.Digit, digit, printable: true);
                Us[usage] = (digit, usShift[i].ToString(), null);
                De[usage] = (digit, deShift[i].ToString(), deAltGr[i]);
            }

            // Symbols (US label, German label)
            Symbol(0x2D, ("-", "_", null), ("ß", "?", "\\"));
            Symbol(0x2E, ("=", "+", null), ("´", "`", null));
            Symbol(0x2F, ("[", "{", null), ("ü", "Ü", null));
            Symbol(0x30, ("]", "}", null), ("+", "*", "~"));
            Symbol(0x31, ("\\", "|", null), ("#", "'", null));
            Symbol(0x32, ("#", "~", null), ("#", "'", null));
            Symbol(0x33, (";", ":", null), ("ö", "Ö", null));
            Symbol(0x34, ("'", "\"", null), ("ä", "Ä", null));
            Symbol(0x35, ("`", "~", null), ("^", "°", null));
            Symbol(0x36, (",", "<", null), (",", ";", null));
            Symbol(0x37, (".", ">", null), (".", ":", null));
            Symbol(0x38, ("/", "?", null), ("-", "_", null));
            Symbol(0x64, ("\\", "|", null), ("<", ">", "|"));

            // Editing / whitespace
            Add(0x28, KeyCategory.Editing, "Enter", "Eingabe");
            Add(0x29, KeyCategory.Editing, "Esc", "Esc");
            Add(0x2A, KeyCategory.Editing, "Backspace", "Rücktaste");
            Add(0x2B, KeyCategory.Editing, "Tab", "Tab");
            Add(0x2C, KeyCategory.Editing, "Space", "Leertaste");
            Add(0x49, KeyCategory.Editing, "Insert", "Einfg");
            Add(0x4C, KeyCategory.Editing, "Delete", "Entf");
            Us[0x2C] = De[0x2C] = (" ", " ", null);

            // Navigation
            Add(0x4A, KeyCategory.Navigation, "Home", "Pos1");
            Add(0x4B, KeyCategory.Navigation, "Page Up", "Bild auf");
            Add(0x4D, KeyCategory.Navigation, "End", "Ende");
            Add(0x4E, KeyCategory.Navigation, "Page Down", "Bild ab");
            Add(0x4F, KeyCategory.Navigation, "→", "→");
            Add(0x50, KeyCategory.Navigation, "←", "←");
            Add(0x51, KeyCategory.Navigation, "↓", "↓");
            Add(0x52, KeyCategory.Navigation, "↑", "↑");

            // Function keys F1–F24
            for (int i = 0; i < 12; i++)
                Add((byte)(0x3A + i), KeyCategory.Function, "F" + (i + 1));
            for (int i = 0; i < 12; i++)
                Add((byte)(0x68 + i), KeyCategory.Function, "F" + (i + 13));

            // System
            Add(0x39, KeyCategory.System, "Caps Lock", "Feststell");
            Add(0x46, KeyCategory.System, "Print Screen", "Druck");
            Add(0x47, KeyCategory.System, "Scroll Lock", "Rollen");
            Add(0x48, KeyCategory.System, "Pause", "Pause");
            Add(0x53, KeyCategory.System, "Num Lock", "Num");
            Add(0x65, KeyCategory.System, "Menu", "Menü");

            // Numpad
            Add(0x54, KeyCategory.Numpad, "Num /", "Num /");
            Add(0x55, KeyCategory.Numpad, "Num *", "Num *");
            Add(0x56, KeyCategory.Numpad, "Num −", "Num −");
            Add(0x57, KeyCategory.Numpad, "Num +", "Num +");
            Add(0x58, KeyCategory.Numpad, "Num Enter", "Num Eingabe");
            for (int i = 0; i < 9; i++)
                Add((byte)(0x59 + i), KeyCategory.Numpad, "Num " + (i + 1));
            Add(0x62, KeyCategory.Numpad, "Num 0");
            Add(0x63, KeyCategory.Numpad, "Num .", "Num ,");

            // Modifier keys as stand-alone keys
            Add(0xE0, KeyCategory.Modifier, "Left Ctrl", "Strg links");
            Add(0xE1, KeyCategory.Modifier, "Left Shift", "Umschalt links");
            Add(0xE2, KeyCategory.Modifier, "Left Alt", "Alt links");
            Add(0xE3, KeyCategory.Modifier, "Left Win", "Win links");
            Add(0xE4, KeyCategory.Modifier, "Right Ctrl", "Strg rechts");
            Add(0xE5, KeyCategory.Modifier, "Right Shift", "Umschalt rechts");
            Add(0xE6, KeyCategory.Modifier, "Right Alt", "Alt Gr");
            Add(0xE7, KeyCategory.Modifier, "Right Win", "Win rechts");
        }

        private static void Add(byte usage, KeyCategory category, string en, string? de = null, bool printable = false) =>
            ByUsage[usage] = new KeyInfo(usage, category, en, de, printable);

        private static void Symbol(byte usage, (string, string, string?) us, (string, string, string?) de)
        {
            Add(usage, KeyCategory.Symbol, us.Item1, de.Item1, printable: true);
            Us[usage] = us;
            De[usage] = de;
        }

        public static KeyInfo? Get(byte usage) => ByUsage.TryGetValue(usage, out var k) ? k : null;

        public static bool IsKnown(byte usage) => ByUsage.ContainsKey(usage);

        /// <summary>The label of a key cap for the given layout and UI language.</summary>
        public static string Label(byte usage, KeyLayout layout, UiLanguage language)
        {
            var info = Get(usage);
            if (info == null)
                return $"0x{usage:X2}";
            if (info.IsPrintable)
            {
                var table = layout == KeyLayout.German ? De : Us;
                if (table.TryGetValue(usage, out var chars))
                    return info.Category == KeyCategory.Letter ? chars.n.ToUpperInvariant() : chars.n;
            }
            return language == UiLanguage.German ? info.GermanName : info.EnglishName;
        }

        /// <summary>What a chord types as text on the given layout, or null if it is not plain text.</summary>
        public static string? TypedText(byte usage, Model.Modifiers modifiers, KeyLayout layout)
        {
            var table = layout == KeyLayout.German ? De : Us;
            if (!table.TryGetValue(usage, out var chars))
                return null;
            bool shift = Model.ModifierExtensions.HasShift(modifiers);
            bool altGr = Model.ModifierExtensions.HasAltGr(modifiers) ||
                         (Model.ModifierExtensions.HasCtrl(modifiers) && Model.ModifierExtensions.HasAlt(modifiers));
            var rest = modifiers & ~(Model.Modifiers.LeftShift | Model.Modifiers.RightShift | Model.Modifiers.RightAlt);
            if (altGr)
            {
                rest &= ~(Model.Modifiers.LeftCtrl | Model.Modifiers.LeftAlt);
                if (rest != Model.Modifiers.None || shift)
                    return null;
                return chars.a;
            }
            if (rest != Model.Modifiers.None)
                return null;
            return shift ? chars.s : chars.n;
        }

        /// <summary>
        /// Find a chord that types <paramref name="c"/> on the layout, for "type text" sequences.
        /// AltGr is encoded as Right Alt, which Windows interprets as AltGr on layouts that have it.
        /// </summary>
        public static Model.KeyStroke? ChordFor(char c, KeyLayout layout)
        {
            var table = layout == KeyLayout.German ? De : Us;
            string s = c.ToString();
            foreach (var kv in table.OrderBy(k => k.Key == 0x31 ? 1 : 0)) // prefer 0x32 for '#' on ISO
            {
                if (kv.Value.n == s)
                    return new Model.KeyStroke(Model.Modifiers.None, kv.Key);
            }
            foreach (var kv in table)
            {
                if (kv.Value.s == s)
                    return new Model.KeyStroke(Model.Modifiers.LeftShift, kv.Key);
            }
            foreach (var kv in table)
            {
                if (kv.Value.a == s)
                    return new Model.KeyStroke(Model.Modifiers.RightAlt, kv.Key);
            }
            if (c == '\n')
                return new Model.KeyStroke(Model.Modifiers.None, 0x28);
            if (c == '\t')
                return new Model.KeyStroke(Model.Modifiers.None, 0x2B);
            return null;
        }

        /// <summary>Localized modifier names in canonical order (Ctrl, Shift, Alt, AltGr, Win).</summary>
        public static IEnumerable<string> ModifierNames(Model.Modifiers m, UiLanguage language)
        {
            bool de = language == UiLanguage.German;
            if (Model.ModifierExtensions.HasCtrl(m)) yield return de ? "Strg" : "Ctrl";
            if (Model.ModifierExtensions.HasShift(m)) yield return de ? "Umschalt" : "Shift";
            if (Model.ModifierExtensions.HasAlt(m)) yield return "Alt";
            if (Model.ModifierExtensions.HasAltGr(m)) yield return "Alt Gr";
            if (Model.ModifierExtensions.HasWin(m)) yield return "Win";
        }

        /// <summary>"Ctrl + Shift + S" / "Strg + Umschalt + S".</summary>
        public static string ChordLabel(Model.KeyStroke stroke, KeyLayout layout, UiLanguage language)
        {
            var parts = ModifierNames(stroke.Modifiers, language).ToList();
            if (stroke.Usage != 0)
                parts.Add(Label(stroke.Usage, layout, language));
            return parts.Count == 0 ? "—" : string.Join(" + ", parts);
        }
    }
}

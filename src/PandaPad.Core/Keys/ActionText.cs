using System.Linq;
using PandaPad.Core.Model;

namespace PandaPad.Core.Keys
{
    /// <summary>Human-readable text for actions, used on the keyboard visual and in lists.</summary>
    public static class ActionText
    {
        /// <summary>Compact label that fits on a key (e.g. "Ctrl + C", "Vol +", "„hey“").</summary>
        public static string Short(InputAction action, KeyLayout layout, UiLanguage lang)
        {
            bool de = lang == UiLanguage.German;
            switch (action)
            {
                case NoAction:
                    return "";
                case KeySequenceAction seq when seq.Steps.Count == 1:
                    return KeyCatalog.ChordLabel(seq.Steps[0], layout, lang);
                case KeySequenceAction seq:
                {
                    string? text = AsText(seq, layout);
                    if (text != null && text.Trim().Length > 0)
                        return de ? $"„{text}“" : $"“{text}”";
                    return string.Join(" › ", seq.Steps.Select(s => KeyCatalog.ChordLabel(s, layout, lang)));
                }
                case MediaAction media:
                    return ActionCatalog.FindMedia(media.Usage)?.Name(lang) ?? (de ? $"Medien 0x{media.Usage:X3}" : $"Media 0x{media.Usage:X3}");
                case MouseAction mouse:
                    return ActionCatalog.FindMouse(mouse)?.Name(lang) ?? DescribeMouse(mouse, lang);
                case LaunchAppAction app:
                    return app.DisplayName;
                default:
                    return "?";
            }
        }

        /// <summary>Kind name ("Shortcut", "Sequence", "Media", "Mouse", "Unassigned").</summary>
        public static string KindName(InputAction action, UiLanguage lang)
        {
            bool de = lang == UiLanguage.German;
            return action switch
            {
                NoAction => de ? "Nicht belegt" : "Unassigned",
                KeySequenceAction { Steps.Count: 1 } => de ? "Tastenkürzel" : "Shortcut",
                KeySequenceAction => de ? "Tastenfolge" : "Sequence",
                MediaAction => de ? "Medien & System" : "Media & system",
                MouseAction => de ? "Maus" : "Mouse",
                LaunchAppAction => de ? "Programm öffnen" : "Open app",
                _ => "",
            };
        }

        /// <summary>If every step types a character, return the text (for "type text" sequences).</summary>
        public static string? AsText(KeySequenceAction seq, KeyLayout layout)
        {
            var chars = seq.Steps.Select(s => KeyCatalog.TypedText(s.Usage, s.Modifiers, layout)).ToList();
            return chars.All(c => c != null) ? string.Concat(chars) : null;
        }

        private static string DescribeMouse(MouseAction m, UiLanguage lang)
        {
            bool de = lang == UiLanguage.German;
            var parts = KeyCatalog.ModifierNames(m.Modifiers, lang).ToList();
            if (m.Buttons != MouseButtons.None)
                parts.Add((de ? "Klick " : "Click ") + m.Buttons);
            if (m.Wheel != 0)
                parts.Add((de ? "Scrollen " : "Scroll ") + (m.Wheel > 0 ? "+" : "") + m.Wheel);
            if (m.DeltaX != 0 || m.DeltaY != 0)
                parts.Add((de ? "Bewegen " : "Move ") + $"{m.DeltaX}, {m.DeltaY}");
            return parts.Count == 0 ? (de ? "Maus" : "Mouse") : string.Join(" + ", parts);
        }
    }
}

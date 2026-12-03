using System;
using System.Collections.Generic;
using PandaPad.Core.Keys;

namespace PandaPad.Core.Model
{
    /// <summary>A template for new Routes. Built for a keyboard layout so shortcuts like Ctrl+Z hit the right key.</summary>
    public sealed class StarterRoute
    {
        public string Id { get; }
        public string English { get; }
        public string German { get; }
        public string EnglishBlurb { get; }
        public string GermanBlurb { get; }
        private readonly Func<KeyLayout, UiLanguage, Dictionary<InputId, Binding>> _build;
        public LightingMode Lighting { get; }

        public StarterRoute(string id, string en, string de, string enBlurb, string deBlurb, LightingMode lighting, Func<KeyLayout, UiLanguage, Dictionary<InputId, Binding>> build)
        {
            Id = id; English = en; German = de; EnglishBlurb = enBlurb; GermanBlurb = deBlurb; Lighting = lighting; _build = build;
        }

        public string Name(UiLanguage l) => l == UiLanguage.German ? German : English;
        public string Blurb(UiLanguage l) => l == UiLanguage.German ? GermanBlurb : EnglishBlurb;

        public Profile Create(KeyLayout layout, UiLanguage language, string? name = null) =>
            new(Guid.NewGuid(), name ?? Name(language), _build(layout, language), Lighting);
    }

    public static class StarterRoutes
    {
        private static Binding Chord(KeyLayout layout, Modifiers mods, char key, string label) =>
            new(KeySequenceAction.Single(mods, KeyCatalog.ChordFor(key, layout)!.Value.Usage), label);

        private static Binding Chord(Modifiers mods, byte usage, string label) => new(KeySequenceAction.Single(mods, usage), label);
        private static Binding Media(ushort usage, string? label = null) => new(new MediaAction(usage), label);
        private static Binding Letter(KeyLayout layout, char c) => new(new KeySequenceAction(KeyCatalog.ChordFor(c, layout)!.Value));
        private static Binding Mouse(MouseAction action, string? label = null) => new(action, label);

        private static string T(UiLanguage l, string en, string de) => l == UiLanguage.German ? de : en;

        private const Modifiers Ctrl = Modifiers.LeftCtrl;
        private const Modifiers Shift = Modifiers.LeftShift;
        private const Modifiers Alt = Modifiers.LeftAlt;
        private const Modifiers Win = Modifiers.LeftWin;

        public static readonly IReadOnlyList<StarterRoute> All = new[]
        {
            // Default route: the keyboard's original setup. Each hold types one letter of "yippie"
            // (layout-aware, so it types correctly on QWERTZ and QWERTY); the knob controls playback volume.
            new StarterRoute("yippie", "Yippie", "Yippie",
                "Holds type y-i-p-p-i-e, knob controls volume and play/pause.",
                "Griffe tippen y-i-p-p-i-e, Drehknopf steuert Lautstärke und Wiedergabe.",
                LightingMode.Reactive,
                (k, l) => new Dictionary<InputId, Binding>
                {
                    [InputId.Key1] = Letter(k, 'y'),
                    [InputId.Key2] = Letter(k, 'i'),
                    [InputId.Key3] = Letter(k, 'p'),
                    [InputId.Key4] = Letter(k, 'p'),
                    [InputId.Key5] = Letter(k, 'i'),
                    [InputId.Key6] = Letter(k, 'e'),
                    [InputId.KnobLeft] = Media(0x00EA),
                    [InputId.KnobPress] = Media(0x00CD),
                    [InputId.KnobRight] = Media(0x00E9),
                }),

            new StarterRoute("everyday", "Everyday", "Alltag",
                "Copy, paste, undo, screenshots — volume on the knob.",
                "Kopieren, Einfügen, Rückgängig, Screenshots — Lautstärke am Drehknopf.",
                LightingMode.Reactive,
                (k, l) => new Dictionary<InputId, Binding>
                {
                    [InputId.Key1] = Chord(k, Ctrl, 'c', T(l, "Copy", "Kopieren")),
                    [InputId.Key2] = Chord(k, Ctrl, 'v', T(l, "Paste", "Einfügen")),
                    [InputId.Key3] = Chord(k, Ctrl, 'z', T(l, "Undo", "Rückgängig")),
                    [InputId.Key4] = Chord(k, Win | Shift, 's', T(l, "Snip", "Ausschnitt")),
                    [InputId.Key5] = Chord(k, Win, 'd', T(l, "Desktop", "Desktop")),
                    [InputId.Key6] = Chord(k, Win, 'l', T(l, "Lock", "Sperren")),
                    [InputId.KnobLeft] = Media(0x00EA),
                    [InputId.KnobPress] = Media(0x00E2),
                    [InputId.KnobRight] = Media(0x00E9),
                }),

            new StarterRoute("productivity", "Productivity", "Produktiv",
                "Windows, desktops and zoom for focused work.",
                "Fenster, Desktops und Zoom für konzentriertes Arbeiten.",
                LightingMode.Reactive,
                (k, l) => new Dictionary<InputId, Binding>
                {
                    [InputId.Key1] = Chord(Win, 0x2B, T(l, "Task view", "Taskansicht")),
                    [InputId.Key2] = Chord(k, Win, 'e', T(l, "Explorer", "Explorer")),
                    [InputId.Key3] = Chord(k, Win, 'v', T(l, "Clipboard", "Zwischenablage")),
                    [InputId.Key4] = Chord(Ctrl | Win, 0x50, T(l, "Desktop ←", "Desktop ←")),
                    [InputId.Key5] = Chord(k, Win, '.', T(l, "Emoji", "Emoji")),
                    [InputId.Key6] = Chord(Ctrl | Win, 0x4F, T(l, "Desktop →", "Desktop →")),
                    [InputId.KnobLeft] = Mouse(MouseAction.Scroll(-1, Ctrl)),
                    [InputId.KnobPress] = Chord(k, Ctrl, '0', T(l, "Reset zoom", "Zoom zurück")),
                    [InputId.KnobRight] = Mouse(MouseAction.Scroll(1, Ctrl)),
                }),

            new StarterRoute("multimedia", "Multimedia", "Multimedia",
                "Music and video controls, volume on the knob.",
                "Musik- und Videosteuerung, Lautstärke am Drehknopf.",
                LightingMode.Cycle,
                (k, l) => new Dictionary<InputId, Binding>
                {
                    [InputId.Key1] = Media(0x00B6),
                    [InputId.Key2] = Media(0x00CD),
                    [InputId.Key3] = Media(0x00B5),
                    [InputId.Key4] = Media(0x0224),
                    [InputId.Key5] = Media(0x00E2),
                    [InputId.Key6] = Media(0x0225),
                    [InputId.KnobLeft] = Media(0x00EA),
                    [InputId.KnobPress] = Media(0x00CD),
                    [InputId.KnobRight] = Media(0x00E9),
                }),

            new StarterRoute("gaming", "Gaming", "Gaming",
                "Voice chat, Game Bar captures and volume.",
                "Voice-Chat, Game-Bar-Aufnahmen und Lautstärke.",
                LightingMode.Reactive,
                (k, l) => new Dictionary<InputId, Binding>
                {
                    [InputId.Key1] = Chord(k, Ctrl | Shift, 'm', T(l, "Mic", "Mikro")),
                    [InputId.Key2] = Chord(k, Ctrl | Shift, 'd', T(l, "Deafen", "Ton aus")),
                    [InputId.Key3] = Chord(k, Win, 'g', "Game Bar"),
                    [InputId.Key4] = Chord(Win | Alt, 0x46, T(l, "Screenshot", "Screenshot")),
                    [InputId.Key5] = Chord(k, Win | Alt, 'r', T(l, "Record", "Aufnahme")),
                    [InputId.Key6] = Chord(k, Win | Alt, 'g', T(l, "Clip last 30 s", "Letzte 30 s")),
                    [InputId.KnobLeft] = Media(0x00EA),
                    [InputId.KnobPress] = Media(0x00E2),
                    [InputId.KnobRight] = Media(0x00E9),
                }),

            new StarterRoute("blank", "Blank", "Leer",
                "Start from nothing.",
                "Von Grund auf neu.",
                LightingMode.Reactive,
                (k, l) => new Dictionary<InputId, Binding>()),
        };
    }
}

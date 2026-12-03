using System.Collections.Generic;
using System.Linq;
using PandaPad.Core.Model;

namespace PandaPad.Core.Keys
{
    /// <summary>A consumer-control function the keyboard can send.</summary>
    public sealed class MediaInfo
    {
        public ushort Usage { get; }
        public string Id { get; }
        public string English { get; }
        public string German { get; }
        public string Group { get; }

        /// <summary>True when this exact usage was triggered on the real hardware.</summary>
        public bool HardwareVerified { get; }

        public MediaInfo(ushort usage, string id, string en, string de, string group, bool verified = false)
        {
            Usage = usage; Id = id; English = en; German = de; Group = group; HardwareVerified = verified;
        }

        public string Name(UiLanguage l) => l == UiLanguage.German ? German : English;
    }

    /// <summary>Ready-made mouse actions.</summary>
    public sealed class MousePreset
    {
        public string Id { get; }
        public string English { get; }
        public string German { get; }
        public MouseAction Action { get; }

        public MousePreset(string id, string en, string de, MouseAction action)
        {
            Id = id; English = en; German = de; Action = action;
        }

        public string Name(UiLanguage l) => l == UiLanguage.German ? German : English;
    }

    /// <summary>
    /// Media/system functions and mouse presets offered in the action picker. All consumer
    /// usages are standard HID usage page 0x0C codes; the device transmits any 16-bit usage
    /// (verified with 0x0192). Windows handles every function listed here natively,
    /// without PandaPad running.
    /// </summary>
    public static class ActionCatalog
    {
        public static readonly IReadOnlyList<MediaInfo> Media = new[]
        {
            new MediaInfo(0x00CD, "playPause", "Play / Pause", "Wiedergabe / Pause", "playback", verified: true),
            new MediaInfo(0x00B5, "next", "Next track", "Nächster Titel", "playback"),
            new MediaInfo(0x00B6, "previous", "Previous track", "Vorheriger Titel", "playback"),
            new MediaInfo(0x00B7, "stop", "Stop", "Stopp", "playback"),
            new MediaInfo(0x00E9, "volumeUp", "Volume up", "Lauter", "volume", verified: true),
            new MediaInfo(0x00EA, "volumeDown", "Volume down", "Leiser", "volume", verified: true),
            new MediaInfo(0x00E2, "mute", "Mute", "Stumm", "volume"),
            new MediaInfo(0x006F, "brightnessUp", "Screen brighter", "Bildschirm heller", "system"),
            new MediaInfo(0x0070, "brightnessDown", "Screen darker", "Bildschirm dunkler", "system"),
            new MediaInfo(0x0192, "calculator", "Calculator", "Rechner", "apps", verified: true),
            new MediaInfo(0x0194, "explorer", "File Explorer", "Explorer", "apps"),
            new MediaInfo(0x018A, "mail", "Mail", "E-Mail", "apps"),
            new MediaInfo(0x0183, "mediaPlayer", "Media player", "Mediaplayer", "apps"),
            new MediaInfo(0x0223, "browserHome", "Browser home", "Browser-Startseite", "browser"),
            new MediaInfo(0x0224, "browserBack", "Browser back", "Browser zurück", "browser"),
            new MediaInfo(0x0225, "browserForward", "Browser forward", "Browser vorwärts", "browser"),
            new MediaInfo(0x0227, "browserRefresh", "Browser refresh", "Browser neu laden", "browser"),
            new MediaInfo(0x0221, "search", "Search", "Suche", "browser"),
        };

        public static MediaInfo? FindMedia(ushort usage) => Media.FirstOrDefault(m => m.Usage == usage);

        public static readonly IReadOnlyList<MousePreset> Mouse = new[]
        {
            new MousePreset("left", "Left click", "Linksklick", MouseAction.Click(MouseButtons.Left)),
            new MousePreset("right", "Right click", "Rechtsklick", MouseAction.Click(MouseButtons.Right)),
            new MousePreset("middle", "Middle click", "Mittelklick", MouseAction.Click(MouseButtons.Middle)),
            new MousePreset("back", "Back button", "Zurück-Taste", MouseAction.Click(MouseButtons.Back)),
            new MousePreset("forward", "Forward button", "Vorwärts-Taste", MouseAction.Click(MouseButtons.Forward)),
            new MousePreset("scrollUp", "Scroll up", "Nach oben scrollen", MouseAction.Scroll(1)),
            new MousePreset("scrollDown", "Scroll down", "Nach unten scrollen", MouseAction.Scroll(-1)),
            new MousePreset("zoomIn", "Zoom in (Ctrl + scroll)", "Vergrößern (Strg + Scrollen)", MouseAction.Scroll(1, Modifiers.LeftCtrl)),
            new MousePreset("zoomOut", "Zoom out (Ctrl + scroll)", "Verkleinern (Strg + Scrollen)", MouseAction.Scroll(-1, Modifiers.LeftCtrl)),
            new MousePreset("scrollRight", "Scroll right (Shift + scroll)", "Nach rechts scrollen (Umschalt + Scrollen)", MouseAction.Scroll(-1, Modifiers.LeftShift)),
            new MousePreset("scrollLeft", "Scroll left (Shift + scroll)", "Nach links scrollen (Umschalt + Scrollen)", MouseAction.Scroll(1, Modifiers.LeftShift)),
        };

        public static MousePreset? FindMouse(MouseAction action) => Mouse.FirstOrDefault(m => m.Action.Equals(action));
    }
}

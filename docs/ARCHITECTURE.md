# Architecture and decisions

## Technology choice

**WPF on .NET Framework 4.8, x64, C# (latest language version).**

| Requirement | How it is met |
|---|---|
| No separately installed runtime | .NET Framework 4.8 is a built-in component of Windows 10 1903+ and Windows 11 |
| Single self-contained file | Core sources are compiled into the app; images and fonts are WPF resources; no NuGet runtime dependencies. Output is one ~0.8 MB `PandaPad.exe` |
| Native HID | Direct P/Invoke to `setupapi.dll`, `hid.dll`, `kernel32.dll`, so no driver or library is needed |
| UI quality, high DPI | WPF vector rendering, per-monitor-v2 DPI manifest, resolution-independent keyboard illustration |
| Fast start, low footprint | No runtime extraction (unlike self-contained .NET 8 single-file builds, ~70 MB) |

Alternatives considered:
* **.NET 8 WPF/Avalonia self-contained single-file**: works, but 60–150 MB and
  extracts native libraries on first start.
* **Tauri / Electron**: need WebView2 or bundle Chromium, which conflicts with the
  "no separate WebView runtime" requirement and the target size.
* **Rust + egui**: small binary, but less mature text input and layout. The toolchain
  available here was also outdated.

## Layers

```
PandaPad.Core
  Hardware/   HidEnumerator, HidConnection (overlapped WriteFile/ReadFile with timeouts), RawInput
  Protocol/   PacketBuilder: pure functions Profile → 8-byte packets
  Device/     IPandaPadDevice (real HID + simulator), ConfigurationTransfer, PressMatcher
  Model/      InputId, actions (keys, media, mouse), Binding, Profile (immutable), StarterRoutes
  Keys/       KeyCatalog (HID usages, DE/US layouts, localized names), ScanCodes, ActionCatalog, ActionText
  Validation/ ProfileValidator (firmware limits)
  Storage/    Json (minimal parser/writer), ProfileSerializer, ProfileStore, AppSettings
PandaPad (WPF)
  Services/   DeviceService (detection, hot-plug, transfers), KeyRecorder (LL hook), Theme/Layout services
  ViewModels/ MainViewModel (routes, undo/redo, sync state, apply), EditorViewModel
  Views/      KeyboardView (vector keyboard), editor/lighting panels, settings sheet, welcome
  Localization/ Loc + Strings (en/de)
  Themes/     colour tokens (Dark/Light), icons, control styles
```

`PacketBuilder` knows nothing about devices. `HidConnection` knows nothing about the
protocol. The UI never builds packets. Tests check exact packet bytes against the
captures verified on hardware.

## Configuration state model

The device cannot be read, so PandaPad keeps four states separate:

| State | Where |
|---|---|
| Edited route | In memory (`MainViewModel.Current`), with an undo/redo history |
| Saved route | `%APPDATA%\PandaPad\Routes\<id>.pandaroute`, auto-saved 0.5 s after each edit (atomic write) |
| Last written configuration | `settings.json → device` (route id, fingerprint, full snapshot, time) |
| Actual device contents | Unknown. Only *inferred* from the record above, never claimed otherwise |

The sync bar derives from these: unknown, applied, n changes not applied, another route
applied, last transfer incomplete. Connecting never writes. Switching routes never writes.
Only **Apply** writes.

## Transfer

1. Validate (errors block the transfer).
2. Mark the transfer as pending in `settings.json`.
3. Ping + 60 ms settle, then rewrite all 9 inputs (unassigned inputs are explicitly cleared),
   twice, 10 ms apart. The second pass is defensive and touches working memory only.
4. One key-map commit (`AA AA`). Optionally the lighting save (`A1 01`, `B0 18 m`, `AA A1`),
   only when the lighting changed, to limit flash writes.
5. Record the snapshot and clear the pending flag.

Every transfer is logged to `last-transfer.log` in the data folder. A failure stops immediately. Nothing reaches flash before step 4, so re-plugging
restores the previous configuration. A pending flag found at start-up is reported.

## Keyboard layouts

The keyboard sends positional HID usages. Recording uses scan codes from a low-level
hook (not virtual keys), so a German user pressing `Z` records usage `0x1C`, which
types `z` on their PC. Labels and the "Text" action convert through explicit German
and US tables (AltGr = Right Alt). Starter routes are generated per layout, so
"Undo" is `Ctrl` + the key labelled Z.

## Open app

The firmware only sends HID reports, so launching is done by Windows itself: `LaunchAppAction`
is written to the keyboard as the chord from `AppHotkeys.For(input)` (Ctrl + Alt + F13…F21, one
per input), and after a successful Apply `Services/AppShortcuts` rewrites every `.lnk` in
`Start Menu\Programs\PandaPad Apps` so there is one shortcut per *Open app* input, carrying
that hotkey (`IShellLink::SetHotkey`). Explorer registers Start menu shortcut hotkeys, so no
PandaPad process has to run. Verified on Windows 11 with synthetic input: the shortcut opens
its target, and the hotkey stops working once the shortcut is removed. Skipped with `--simulate`.

## Physical press feedback

While PandaPad is focused, it registers for Raw Input (foreground only). Events from
`1189:8890` interfaces are matched against the last written snapshot, and the matching
hold flashes. Nothing is intercepted or altered.

## Deviations from the original brief

| Requested | Outcome | Reason |
|---|---|---|
| Hardware layers | Not offered | Firmware has a single mapping store (documented by hid-macro-keypad) |
| Delays in macros | Not offered | Firmware plays chords at a fixed ~48 ms; the format has no delay field |
| Colour / per-key lighting | Not offered | Not in any known protocol; mode values 3–8 were probed (volatile) and do nothing |
| Reading existing configuration | Not possible | Device never answers on the configuration interface |
| Photo-real keyboard | Abstract top-down vector rendering | Chosen with the user during development: cleaner, theme-aware, DPI-independent |
| Christmas dedication, tagline, playful copy | Removed | User preference: a neutral, professional tool |
| Clean-VM verification | Partially | The packaged exe was run alone from an empty folder with an empty data directory. No separate clean Windows VM/Sandbox was available (Windows 11 Home) |

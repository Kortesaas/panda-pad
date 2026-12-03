# PandaPad

Configuration software for the PandaPad: a six-key, one-knob USB macro keyboard
(VID `1189`, PID `8890`) fitted with climbing holds.

PandaPad writes key assignments directly into the keyboard's own memory. The
keyboard then works on its own: with PandaPad closed, after unplugging, after a
restart and on any other computer.

`PandaPad.exe` is a single portable file. It needs no installation, no
administrator rights, no drivers and no internet connection.

## Using PandaPad

1. Plug in the keyboard.
2. Start `PandaPad.exe`.
3. Click a hold or a knob action (or press `1`–`9`).
4. Record a shortcut, or choose text, media or mouse actions.
5. Click **Apply** (`Ctrl+S`).
6. Close PandaPad.

| Feature | Notes |
|---|---|
| Keys and shortcuts | Any key with Ctrl / Shift / Alt / AltGr / Win, recorded from the PC keyboard or picked from a list |
| Sequences | Up to 5 chords per input, played ~48 ms apart (no custom delays: firmware limit) |
| Text | Up to 5 characters, converted for the German or US layout |
| Media and system | Play/pause, tracks, volume, mute, brightness, calculator, browser keys… |
| Mouse | Left/right/middle/back/forward click, scroll, Ctrl + scroll (zoom), Shift + scroll |
| Open app | Any program, file or folder. Works without PandaPad running, on the PC that applied the route (see below) |
| Knob | Turn left, press and turn right are independent; presets for volume, tracks, scroll, zoom, undo/redo, brightness |
| Lighting | Off (default), Reactive or Cycle (the modes the firmware offers) |
| Routes | Local profiles: create, duplicate, rename, reset to template, import/export (`.pandaroute`), delete. First start opens the default "Yippie" route (holds type y-i-p-p-i-e, knob Volume down / Play-Pause / Volume up, lighting off) |
| Macros | Save step sequences and reuse them on any input |
| Undo / redo | `Ctrl+Z` / `Ctrl+Y` |
| Languages | German (default) and English; key labels follow the German or US layout |
| Themes | Dark (default), Light, follow Windows |

Keyboard shortcuts: `1`–`6` holds, `7`/`8`/`9` knob left/press/right, `R` record,
`Del` clear, `Ctrl+C`/`Ctrl+V` copy/paste an assignment, `Ctrl+L` toggle lighting,
`Ctrl+,` settings, `F1` about.

### What the keyboard can and cannot do

The feature set follows what was verified on the real hardware
([docs/HARDWARE.md](docs/HARDWARE.md)). In short:

* The keyboard **cannot be read back.** PandaPad remembers what *this computer* last
  wrote and shows that. It never claims to know the keyboard's contents otherwise.
* There are **no onboard layers**. Routes are stored on the PC, and the keyboard holds one at a time.
* LED colours and per-key lighting are **not controllable**. The firmware picks colours.
* The keyboard **cannot start programs itself.** For *Open app*, the input sends a reserved
  chord (Ctrl + Alt + F13 for the yellow hold … F21 for knob right) and Apply creates a Start
  menu shortcut with that Windows hotkey in `Start Menu\Programs\PandaPad Apps`. Windows opens
  the program even when PandaPad is closed (Windows takes about 3 seconds), but only on the PC where the route was applied;
  on another PC the input just sends the chord.
* Writes take effect immediately but are only stored permanently by a final commit, so an
  interrupted transfer is undone by re-plugging the keyboard.

### Data

Routes and settings are stored in `%APPDATA%\PandaPad` (`Routes\*.pandaroute`,
`settings.json`). Nothing is sent anywhere.

## Requirements

* Windows 10 (version 1903 or newer) or Windows 11, x64.
* .NET Framework 4.8. It is part of these Windows versions, so nothing needs to be installed.

## Repository layout

```
src/PandaPad.Core      hardware (HID), protocol, model, validation, storage (no UI)
src/PandaPad           WPF application; compiles the Core sources into one exe
src/PandaPad.Diag      developer diagnostics console (not shipped)
tests/PandaPad.Core.Tests  unit tests (protocol bytes, storage, layouts, localization)
tools/assets           scripts that generate the emblem, icon and keyboard geometry
tools/build            release build script
tools/dev              screenshot / QA helpers
docs                   hardware findings, architecture
reference              original reference photos (local only, git-ignored)
```

## Development

Prerequisites: .NET SDK 7 or newer and the .NET Framework 4.8 targeting pack
(included with Visual Studio or the ".NET Framework 4.8 Developer Pack").

```bash
dotnet build PandaPad.sln
```

```bash
dotnet test tests/PandaPad.Core.Tests
```

```bash
src/PandaPad/bin/Debug/net48/PandaPad.exe --simulate
```

`--simulate` uses an in-memory keyboard. It is clearly labelled in the UI and never
touches hardware. `--data <folder>` uses a separate data folder.

### Release build

```bash
powershell -ExecutionPolicy Bypass -File tools/build/build.ps1
```

Runs the tests, builds Release and writes `dist/PandaPad.exe` plus a SHA-256 file.

### Regenerating assets

```bash
py -3.10 -m venv tools/assets/.venv
```

```bash
tools/assets/.venv/Scripts/python.exe -m pip install -r tools/assets/requirements.txt
```

```bash
tools/assets/.venv/Scripts/python.exe -I tools/assets/build_emblem.py
```

```bash
tools/assets/.venv/Scripts/python.exe -I tools/assets/build_keyboard.py
```

The emblem script reads `reference/panda-profile-picture.png` (local only). The
generated files in `src/PandaPad/Assets` and `src/PandaPad/Views/KeyboardArt.g.cs`
are committed, so normal builds don't need the references.

### Hardware diagnostics

See [docs/HARDWARE.md](docs/HARDWARE.md#diagnostic-workflow). Commands that change the
keyboard's configuration refuse to run without `--yes`.

## Supported hardware

Only the 6-key, 1-knob keypad with USB ID `1189:8890` (CH57x-based "MINI keyboard",
report ID 3 firmware). Other keyboards with vendor ID `1189` are detected and reported
as unsupported.

## Credits

See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

# PandaPad hardware findings

Everything PandaPad does with the keyboard is based on this document. It
separates **verified** facts (tested on the actual PandaPad on 2026-12-03) from
**documented** facts (taken from reference projects, not tested here) and
**unknown or unsupported** features.

Tools: `src/PandaPad.Diag` (see "Diagnostic workflow" below). Raw logs of the
validation session were kept locally in `hardware-logs/` (not committed).

## Device

| Item | Value | Status |
|---|---|---|
| USB VID / PID | `1189:8890` | verified |
| Firmware chip | WCH CH57x family (per references) | documented |
| Product / manufacturer strings | none (empty) | verified |
| Interfaces | MI_00 keyboard (usage 01/06, in 9), MI_01 vendor (FF00/01, in 65 / out 65), MI_02 keyboard + consumer (in 12 / in 3), MI_03 mouse (in 5) | verified |
| Configuration interface | MI_01, vendor usage page `FF00`, 65-byte output reports | verified |
| Report ID | `3`. Report IDs 0 and 2 are rejected with `ERROR_INVALID_PARAMETER` (87) | verified |
| Transport | `WriteFile` on the interrupt OUT endpoint. No driver, no admin rights required | verified |
| Readback | **None.** The device never sends an input report on MI_01, even after a ping | verified |
| Physical layout | 6 keys (2 × 3) + 1 rotary encoder with push switch. The knob has no LED | verified |

## Packet format (8-byte payload after the report ID)

| Bytes | Meaning |
|---|---|
| `[0]` | key number, or a command (`A1`, `AA`, `B0`) |
| `[1]` | `(layer << 4) \| type`. Layer is always 1 here; type 1 = keyboard, 2 = consumer, 3 = mouse, 8 = lighting |

### Key numbers (verified)

```
 ┌────┬────┬────┐
 │ 1  │ 2  │ 3  │     knob:  13 = rotate counter-clockwise
 ├────┼────┼────┤            14 = press
 │ 4  │ 5  │ 6  │            15 = rotate clockwise
 └────┴────┴────┘
```
1 = yellow, 2 = green, 3 = orange, 4 = blue, 5 = red, 6 = purple.

### Keyboard (type 1): verified

A sequence of N chords takes N + 1 packets. Sequence 0 is a header (modifier of the
first chord, key code 0). Chords follow as sequences 1..N.

```
[key] 11 [N] 00 [mods1] 00 00 00
[key] 11 [N] 01 [mods1] [usage1] 00 00
…
[key] 11 [N] [N] [modsN] [usageN] 00 00
```

* **Max 5 chords** per input (sequences 0..5). Verified with a 5-step sequence.
  The chords are played about **48 ms apart**. There is no configurable delay.
* Modifiers use the standard HID bitmask: `01` LCtrl, `02` LShift, `04` LAlt, `08` LWin,
  `10` RCtrl, `20` RShift, `40` RAlt/AltGr, `80` RWin. Verified: LCtrl+LShift and RCtrl+RAlt.
* Key codes are **HID usage IDs** (positional). The character a key produces depends
  on the *host's* keyboard layout. Example from the original mapping: usage `0x1D`
  ("Z" position on US) types **y** on a German layout.
* **Clearing a key:** send only the header with N = 1 (`[key] 11 01 00 00 00 00 00`).
  This is documented by hid-macro-keypad; PandaPad uses it for unassigned inputs.

### Consumer control (type 2): verified

`[key] 12 [usage lo] [usage hi] 00 00 00 00`. The usage is a full **16-bit** HID
consumer usage. Verified: `0x0192` (AL Calculator) launched Calculator, plus `0xE9`,
`0xEA`, `0xCD`. Windows receives these on MI_02 COL02 as a 3-byte report
`02 lo hi`.

### Mouse (type 3): verified

`[key] 13 [buttons] [dx] [dy] [wheel] [mods] 00`. dx, dy and wheel are signed bytes.

* Buttons: verified middle (`04`). Left `01` and right `02` are documented.
* Wheel ±: verified (+1 = one notch, 120 units in Windows).
* Movement: verified (dx = 40 moved the pointer 40 counts once per press).
* **Modifier while scrolling:** verified (Ctrl + wheel → zoom).

### Lighting (type 8): verified

| Mode | Behaviour on this unit |
|---|---|
| 0 | off |
| 1 | **reactive**: the pressed hold fades in and keeps animating until another hold is pressed. The firmware picks the colours |
| 2 | **cycle**: all keys animate on their own |
| 3–8 | no effect (probed without saving, 2026-12-03) |

There is **no colour selection and no per-LED control** in any known protocol (vendor
tool, hid-macro-keypad, ch57x-keyboard-tool, webhid configurator). PandaPad exposes only
these three modes.

### Commands

| Payload | Meaning | Status |
|---|---|---|
| `00 00 …` | ping. The vendor tool uses it to detect the report ID; the device ignores it | verified harmless |
| `AA AA …` | **commit key map to flash** | verified |
| `A1 01 …` then `B0 18 m …` then `AA A1 …` | set lighting mode and **save lighting** | verified (AA AA alone does *not* keep the lighting mode across a replug) |
| `A1 n …` | layer select. On this device it only matters before the lighting save | documented |

## Persistence and recovery: verified

* Writes take effect **immediately**, before any commit.
* **Uncommitted changes are lost when the keyboard is unplugged.** It then returns to the
  last committed configuration.
* After `AA AA` the key map survives a replug. After `AA A1` the lighting mode does too.
* Consequence for PandaPad: every transfer rewrites all 9 inputs and commits **once at the
  end**. If a transfer is interrupted (cable pulled, error), nothing reaches flash and
  re-plugging restores the previous configuration.
* PandaPad writes flash at most twice per "Apply" (key map + lighting). The lighting save
  is skipped when the mode is known to be unchanged.

## Hardware layers: not supported

hid-macro-keypad reports that this firmware has a single shared mapping store and ignores
layer switching. PandaPad therefore has no hardware layers: different setups are local
**Routes** (profiles), and one Route at a time lives on the keyboard.

## What the keyboard does when PandaPad is closed

Everything. All functions above are executed by the keyboard firmware itself. PandaPad
does not need to run, and the configuration works on any computer. Note that letters and
symbols follow the layout of the computer the keyboard is plugged into.

## Original configuration (before testing)

Captured read-only by watching the keyboard's input: holds 1–6 = usages `1D 0C 13 13 0C 08`
("yippie" on a German layout), knob = Volume down / Play-Pause / Volume up. This mapping
was restored after testing, with lighting mode 1 (Reactive).

## Diagnostic workflow

```bash
dotnet build src/PandaPad.Diag
src/PandaPad.Diag/bin/Debug/net48/PandaPad.Diag.exe list                 # read-only
src/PandaPad.Diag/bin/Debug/net48/PandaPad.Diag.exe probe                # ping only, no config change
src/PandaPad.Diag/bin/Debug/net48/PandaPad.Diag.exe listen log.txt       # read-only: log what the keyboard sends
src/PandaPad.Diag/bin/Debug/net48/PandaPad.Diag.exe dry-run features     # print packets, send nothing
src/PandaPad.Diag/bin/Debug/net48/PandaPad.Diag.exe write identify --yes --no-commit   # OVERWRITES mapping (volatile)
```

To capture an unknown existing mapping before overwriting it, run `listen` and press every
input once.

## Validation record (2026-12-03)

| Check | Result |
|---|---|
| Enumeration, interface selection | ✔ MI_01 / FF00 / 65 bytes |
| Report ID probe | ✔ only 3 accepted, no reply |
| All 6 keys + 3 knob actions | ✔ numbering 1–6, 13/14/15 |
| Shortcut with modifiers | ✔ Ctrl+Shift+F13, RCtrl+AltGr+F18 |
| 5-chord sequence | ✔ ~48 ms per chord |
| Consumer keys (8- and 16-bit) | ✔ Vol±, Play/Pause, Calculator |
| Mouse buttons, wheel, wheel + modifier, movement | ✔ |
| Lighting modes 0/1/2 + persistence | ✔ (needs AA A1) |
| Uncommitted changes revert on replug | ✔ |
| Committed changes survive replug | ✔ |
| Hardware layers | ✘ not supported (single store) |
| Configuration readback | ✘ not supported |
| Per-key colour / colour selection | ✘ not available |
| End-to-end via packaged `PandaPad.exe` (record → apply → press) | ✔ all 9 inputs matched the transfer log |

### Transfer hardening

The app's transfer starts with a ping and a 60 ms pause, paces packets 10 ms apart and
sends the key map twice before the single `AA AA` commit. Writes before the commit only
change working memory, so the extra pass costs no flash wear. It is purely defensive
(the keyboard cannot be read back to verify a transfer). Each transfer is logged to
`%APPDATA%\PandaPad\last-transfer.log`.

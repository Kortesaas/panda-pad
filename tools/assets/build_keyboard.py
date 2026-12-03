"""
Generate the geometry for PandaPad's top-down, abstract keyboard illustration.

The climbing-hold silhouettes, pockets and dimples were traced from the photo of
the real keyboard (reference/keyboard-photo.webp, photo pixel coordinates). This
script smooths each outline, normalises it around its own centre, scales all
holds by one common factor (so their relative sizes stay true to the real
holds) and centres each one on its key position in a clean top-down layout.

The app draws everything as vectors (src/PandaPad/Views/KeyboardView.cs), so the
only output is src/PandaPad/Views/KeyboardArt.g.cs. A PNG preview is written to
tools/assets/out/ for review.

Run:  tools/assets/.venv/Scripts/python.exe -I tools/assets/build_keyboard.py
"""
import math
import os

import numpy as np
from PIL import Image, ImageDraw

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
CS_OUT = os.path.join(ROOT, "src", "PandaPad", "Views", "KeyboardArt.g.cs")
PREVIEW = os.path.join(ROOT, "tools", "assets", "out", "keyboard_preview.png")

# ---------------------------------------------------------------- design layout
CANVAS = (1240, 640)
PLATE = (40, 40, 1160, 560, 56)          # x, y, w, h, corner radius
BASE = 206                                # black switch base (key cap) size
BASE_RADIUS = 30
COLS = [190, 440, 690]                    # key centres
ROWS = [195, 445]
KNOB = (985, 320, 136)                    # centre x, y, radius
SCREWS = [(78, 78), (1162, 78), (78, 562), (1162, 562)]
SCALE = 0.80                              # photo px -> design units for the holds

# ---------------------------------------------------------------- traced photo data
HOLDS = [
    dict(id=1, name="yellow", color=(240, 186, 40),
         pts=[(92, 238), (128, 214), (198, 194), (268, 189), (312, 200), (352, 226), (392, 266), (408, 305), (398, 345),
              (366, 380), (318, 404), (268, 414), (222, 410), (192, 392), (172, 356), (154, 318), (124, 284), (96, 258)],
         bolt=(205, 266), pockets=[], dimples=[]),
    dict(id=2, name="green", color=(48, 168, 58),
         pts=[(430, 170), (468, 142), (540, 134), (602, 140), (632, 162), (642, 204), (636, 262), (630, 330), (642, 384),
              (626, 420), (588, 432), (520, 434), (470, 426), (450, 398), (456, 330), (446, 252), (430, 204)],
         bolt=(526, 300), pockets=[(536, 194, 60, 32, 0.08)], dimples=[]),
    dict(id=3, name="orange", color=(232, 106, 36),
         pts=[(710, 282), (730, 232), (790, 202), (880, 186), (962, 196), (1012, 226), (1028, 272), (1016, 322),
              (986, 358), (930, 388), (870, 408), (810, 422), (774, 432), (748, 410), (728, 362)],
         bolt=(836, 296), pockets=[], dimples=[]),
    dict(id=4, name="blue", color=(38, 92, 214),
         pts=[(58, 668), (98, 600), (150, 536), (202, 506), (262, 510), (332, 546), (376, 588), (392, 632), (372, 668),
              (322, 692), (240, 706), (160, 712), (90, 702)],
         bolt=(196, 602), pockets=[], dimples=[]),
    dict(id=5, name="red", color=(228, 48, 42),
         pts=[(420, 536), (480, 520), (570, 514), (650, 516), (682, 540), (686, 586), (672, 640), (652, 690), (630, 726),
              (590, 732), (520, 730), (470, 722), (454, 682), (444, 620), (426, 566)],
         bolt=(542, 578), pockets=[(542, 662, 60, 24, 0.0)], dimples=[]),
    dict(id=6, name="purple", color=(178, 66, 200),
         pts=[(690, 602), (706, 560), (760, 526), (830, 510), (910, 512), (982, 530), (1022, 572), (1026, 616), (1000, 662),
              (950, 696), (880, 714), (800, 714), (740, 692), (706, 652)],
         bolt=(846, 586), pockets=[],
         dimples=[(748, 598, 24), (790, 548, 16), (958, 586, 22), (912, 548, 14), (868, 680, 14), (930, 672, 12), (800, 672, 12), (980, 628, 10)]),
]


def smooth_closed(pts, samples=10):
    out = []
    n = len(pts)
    for i in range(n):
        p0, p1, p2, p3 = pts[(i - 1) % n], pts[i], pts[(i + 1) % n], pts[(i + 2) % n]
        for t in np.linspace(0, 1, samples, endpoint=False):
            t2, t3 = t * t, t * t * t
            x = 0.5 * ((2 * p1[0]) + (-p0[0] + p2[0]) * t + (2 * p0[0] - 5 * p1[0] + 4 * p2[0] - p3[0]) * t2 + (-p0[0] + 3 * p1[0] - 3 * p2[0] + p3[0]) * t3)
            y = 0.5 * ((2 * p1[1]) + (-p0[1] + p2[1]) * t + (2 * p0[1] - 5 * p1[1] + 4 * p2[1] - p3[1]) * t2 + (-p0[1] + 3 * p1[1] - 3 * p2[1] + p3[1]) * t3)
            out.append((x, y))
    return out


def centroid(poly):
    a = cx = cy = 0.0
    for (x0, y0), (x1, y1) in zip(poly, poly[1:] + poly[:1]):
        c = x0 * y1 - x1 * y0
        a += c
        cx += (x0 + x1) * c
        cy += (y0 + y1) * c
    a *= 0.5
    return cx / (6 * a), cy / (6 * a)


def build():
    holds = []
    for spec in HOLDS:
        k = spec["id"] - 1
        target = (COLS[k % 3], ROWS[k // 3])
        poly = smooth_closed(spec["pts"])
        c = centroid(poly)

        def tf(x, y):
            return target[0] + (x - c[0]) * SCALE, target[1] + (y - c[1]) * SCALE

        outline = [tf(x, y) for x, y in poly]
        pockets = [(*tf(px, py), rx * SCALE, ry * SCALE, math.degrees(a)) for px, py, rx, ry, a in spec["pockets"]]
        dimples = [(*tf(px, py), r * SCALE) for px, py, r in spec["dimples"]]
        holds.append(dict(spec=spec, outline=outline, pockets=pockets, dimples=dimples, bolt=tf(*spec["bolt"]), center=target))
    return holds


def preview(holds):
    s = 1
    im = Image.new("RGB", CANVAS, (16, 19, 28))
    d = ImageDraw.Draw(im)
    x, y, w, h, r = PLATE
    d.rounded_rectangle([x, y, x + w, y + h], r, fill=(44, 48, 62))
    for cx in COLS:
        for cy in ROWS:
            d.rounded_rectangle([cx - BASE / 2, cy - BASE / 2, cx + BASE / 2, cy + BASE / 2], BASE_RADIUS, fill=(22, 24, 30))
    kx, ky, kr = KNOB
    d.ellipse([kx - kr, ky - kr, kx + kr, ky + kr], fill=(24, 25, 30))
    for hd in holds:
        d.polygon(hd["outline"], fill=hd["spec"]["color"])
        for px, py, rx, ry, _ in hd["pockets"]:
            d.ellipse([px - rx, py - ry, px + rx, py + ry], fill=tuple(int(c * 0.55) for c in hd["spec"]["color"]))
        for px, py, rr in hd["dimples"]:
            d.ellipse([px - rr, py - rr, px + rr, py + rr], fill=tuple(int(c * 0.7) for c in hd["spec"]["color"]))
        bx, by = hd["bolt"]
        d.ellipse([bx - 13, by - 13, bx + 13, by + 13], fill=(190, 194, 204))
    for sx, sy in SCREWS:
        d.ellipse([sx - 9, sy - 9, sx + 9, sy + 9], fill=(150, 140, 110))
    os.makedirs(os.path.dirname(PREVIEW), exist_ok=True)
    im.save(PREVIEW)


def path(pts):
    return "M " + " L ".join(f"{x:.1f},{y:.1f}" for x, y in pts) + " Z"


def write_cs(holds):
    px, py, pw, ph, pr = PLATE
    kx, ky, kr = KNOB
    L = [
        "// <auto-generated> by tools/assets/build_keyboard.py - do not edit by hand. </auto-generated>",
        "using System.Windows;",
        "",
        "namespace PandaPad.Views",
        "{",
        "    /// <summary>Top-down keyboard geometry in design units. Hold outlines traced from the photo of the real PandaPad.</summary>",
        "    internal static class KeyboardArt",
        "    {",
        f"        public const double CanvasWidth = {CANVAS[0]};",
        f"        public const double CanvasHeight = {CANVAS[1]};",
        f"        public static readonly Rect Plate = new({px}, {py}, {pw}, {ph});",
        f"        public const double PlateRadius = {pr};",
        f"        public const double BaseSize = {BASE};",
        f"        public const double BaseRadius = {BASE_RADIUS};",
        f"        public static readonly Point KnobCenter = new({kx}, {ky});",
        f"        public const double KnobRadius = {kr};",
        f"        public static readonly Point[] Screws = {{ {', '.join(f'new({x}, {y})' for x, y in SCREWS)} }};",
        "        public static readonly HoldArt[] Holds =",
        "        {",
    ]
    for hd in holds:
        sp = hd["spec"]
        color = "0x{:02X}{:02X}{:02X}".format(*sp["color"])
        pockets = ", ".join(f"new ArtEllipse({x:.1f}, {y:.1f}, {rx:.1f}, {ry:.1f}, {a:.1f})" for x, y, rx, ry, a in hd["pockets"])
        dimples = ", ".join(f"new ArtEllipse({x:.1f}, {y:.1f}, {r:.1f}, {r * 0.86:.1f}, 0)" for x, y, r in hd["dimples"])
        L.append(f"            new HoldArt({sp['id']}, \"{sp['name']}\", {color}, new Point({hd['center'][0]}, {hd['center'][1]}), "
                 f"new Point({hd['bolt'][0]:.1f}, {hd['bolt'][1]:.1f}),")
        L.append(f"                \"{path(hd['outline'])}\",")
        L.append(f"                new ArtEllipse[] {{ {pockets} }}, new ArtEllipse[] {{ {dimples} }}),")
    L += [
        "        };",
        "    }",
        "",
        "    internal readonly struct ArtEllipse",
        "    {",
        "        public readonly double X, Y, RadiusX, RadiusY, Angle;",
        "        public ArtEllipse(double x, double y, double rx, double ry, double angle) { X = x; Y = y; RadiusX = rx; RadiusY = ry; Angle = angle; }",
        "    }",
        "",
        "    internal sealed class HoldArt",
        "    {",
        "        public int Key { get; }",
        "        public string Name { get; }",
        "        public uint Color { get; }",
        "        public Point Center { get; }",
        "        public Point Bolt { get; }",
        "        public string Outline { get; }",
        "        public ArtEllipse[] Pockets { get; }",
        "        public ArtEllipse[] Dimples { get; }",
        "        public HoldArt(int key, string name, uint color, Point center, Point bolt, string outline, ArtEllipse[] pockets, ArtEllipse[] dimples)",
        "        {",
        "            Key = key; Name = name; Color = color; Center = center; Bolt = bolt; Outline = outline; Pockets = pockets; Dimples = dimples;",
        "        }",
        "    }",
        "}",
        "",
    ]
    os.makedirs(os.path.dirname(CS_OUT), exist_ok=True)
    with open(CS_OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(L))


if __name__ == "__main__":
    h = build()
    preview(h)
    write_cs(h)
    print("ok")

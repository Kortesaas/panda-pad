"""
Extract the panda emblem from the recipient's profile picture and rebuild it as a
clean, flat, high-resolution asset.

    reference/panda-profile-picture.png  ->  tools/assets/out/emblem_*.png (+ debug)

Pipeline
  1. Find the bright electric-blue outline band and close small gaps.
  2. Flood-fill from the face centre to get everything inside the band.
  3. Classify interior pixels into the emblem's flat palette
     (white, grey half, navy ink) - this removes the glow speckles and the
     duplicate, blurred background panda.
  4. Smooth the label map at 4x (soft one-hot -> blur -> argmax) for crisp,
     vector-like edges, then re-draw the outline band synthetically.

Run:  tools/assets/.venv/Scripts/python.exe -I tools/assets/build_emblem.py
"""
import os
import sys

import numpy as np
from PIL import Image, ImageFilter
from scipy import ndimage as ndi

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
SRC = os.path.join(ROOT, "reference", "panda-profile-picture.png")
OUT = os.path.join(ROOT, "tools", "assets", "out")

# Flat palette of the emblem (sampled from the source, then cleaned up)
WHITE = np.array([246, 248, 252])
GREY = np.array([160, 163, 176])
INK = np.array([10, 14, 46])        # deep navy "black"
BAND = np.array([36, 75, 255])      # Electric Blue #244BFF
BAND_HI = np.array([54, 191, 255])  # Ice Blue #36BFFF (thin inner highlight)

SCALE = 4


def load():
    im = Image.open(SRC).convert("RGB")
    return np.asarray(im).astype(np.float32)


def band_mask(a):
    r, g, b = a[..., 0], a[..., 1], a[..., 2]
    # bright, saturated blue: the emblem outline (and some background lines)
    return (b > 200) & (r < 110) & (g < 175) & (b - r > 120)


def interior_mask(a):
    band = band_mask(a)
    band_closed = ndi.binary_closing(band, structure=np.ones((5, 5)), iterations=2)
    free = ~band_closed
    labels, _ = ndi.label(free)
    seed = labels[300, 380]  # centre of the face
    inside = labels == seed
    inside = ndi.binary_fill_holes(inside)
    # remove thin leaks: opening, then keep the largest component
    inside = ndi.binary_opening(inside, structure=np.ones((3, 3)), iterations=2)
    lab, n = ndi.label(inside)
    if n > 1:
        sizes = ndi.sum(inside, lab, range(1, n + 1))
        inside = lab == (1 + int(np.argmax(sizes)))
    return inside, band_closed


def classify(a, inside):
    lum = a.mean(axis=2)
    sat = a.max(axis=2) - a.min(axis=2)
    labels = np.zeros(lum.shape, np.uint8)  # 0 = outside
    ink = (lum < 70) | ((lum < 110) & (sat > 60))
    white = (lum > 215)
    grey = ~ink & ~white
    labels[inside & ink] = 1
    labels[inside & grey] = 2
    labels[inside & white] = 3
    # Grey is only real in large areas (the shaded right half, inner ears). Thin grey
    # rims are anti-aliasing between ink and white: reassign them by brightness.
    grey_core = ndi.binary_opening(labels == 2, structure=np.ones((7, 7)))
    grey_keep = ndi.binary_dilation(grey_core, structure=np.ones((3, 3)), iterations=2) & (labels == 2)
    rim = (labels == 2) & ~grey_keep
    labels[rim & (lum < 150)] = 1
    labels[rim & (lum >= 150)] = 3
    # median-filter labels inside to kill glow speckles
    filt = ndi.median_filter(labels, size=5)
    labels = np.where(inside, np.maximum(filt, 1), 0).astype(np.uint8)
    return labels


def smooth_labels(labels, scale=SCALE, sigma=2.0):
    h, w = labels.shape
    planes = []
    for k in range(4):
        p = Image.fromarray(((labels == k) * 255).astype(np.uint8))
        p = p.resize((w * scale, h * scale), Image.BICUBIC).filter(ImageFilter.GaussianBlur(sigma * scale / 2))
        planes.append(np.asarray(p).astype(np.float32))
    stack = np.stack(planes, axis=0)
    return np.argmax(stack, axis=0).astype(np.uint8)


def render(hi, band_px=26, hi_px=5, crop_pad=40):
    inside = hi > 0
    # Smooth silhouette for the band so the outline is calm, keeping the fur spikes.
    soft = ndi.gaussian_filter(inside.astype(np.float32), 5.0)
    inside_smooth = soft > 0.5
    hi = np.where(inside_smooth & (hi == 0), 1, np.where(inside_smooth, hi, 0)).astype(np.uint8)
    inside = inside_smooth
    # Make room for the band, then grow the silhouette by a distance threshold.
    pad = band_px + crop_pad
    hi = np.pad(hi, pad)
    inside = np.pad(inside, pad)
    dist_out = ndi.distance_transform_edt(~inside)  # distance from silhouette, outside
    outer = dist_out <= band_px
    outer = ndi.gaussian_filter(outer.astype(np.float32), max(2.0, band_px * 0.35)) > 0.5

    h, w = hi.shape
    rgb = np.zeros((h, w, 3), np.float32)
    alpha = np.zeros((h, w), np.float32)

    # band with an inner ice-blue highlight line
    band = outer & ~inside
    t = np.clip(dist_out / band_px, 0, 1)
    rgb[band] = BAND
    # soft inner highlight line (smooth profile instead of a hard stripe)
    centre = band_px * 0.36
    prof = np.clip(1.0 - np.abs(dist_out - centre) / max(hi_px * 0.9, 1e-6), 0, 1) if hi_px > 0 else np.zeros_like(dist_out)
    prof = np.where(band, prof, 0)[..., None]
    rgb = rgb * (1 - prof * 0.75) + (BAND_HI * 0.75) * prof * 1.0 + rgb * 0
    alpha[outer] = 1.0

    rgb[hi == 1] = INK
    rgb[hi == 2] = GREY
    rgb[hi == 3] = WHITE

    # thin ink keyline between face and band
    edge = inside & (ndi.distance_transform_edt(inside) < 7)
    rgb[edge & (hi != 1)] = INK

    img = np.dstack([rgb, alpha * 255]).astype(np.uint8)
    pil = Image.fromarray(img, "RGBA")
    # anti-aliasing: render at 4x then downscale happens in export
    bbox = pil.getbbox()
    x0, y0, x1, y1 = bbox
    pil = pil.crop((max(0, x0 - crop_pad), max(0, y0 - crop_pad), min(w, x1 + crop_pad), min(h, y1 + crop_pad)))
    return pil


def square(pil, size):
    w, h = pil.size
    side = max(w, h)
    canvas = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    canvas.paste(pil, ((side - w) // 2, (side - h) // 2))
    return canvas.resize((size, size), Image.LANCZOS)


APP_ASSETS = os.path.join(ROOT, "src", "PandaPad", "Assets", "Brand")


def export_app_assets(hi):
    os.makedirs(APP_ASSETS, exist_ok=True)
    master = render(hi)
    square(master, 768).save(os.path.join(APP_ASSETS, "panda-emblem.png"), optimize=True)
    # Icon: a heavier outline survives down-scaling to 16-32 px.
    bold = render(hi, band_px=150, hi_px=0)
    medium = render(hi, band_px=80, hi_px=10)
    frames = []
    for size in (256, 128, 64, 48, 40, 32, 24, 20, 16):
        src = master if size >= 128 else (medium if size >= 48 else bold)
        frame = square(src, size)
        if size <= 32:
            frame = frame.filter(ImageFilter.UnsharpMask(radius=0.6, percent=60, threshold=0))
        frames.append(frame)
    frames[0].save(os.path.join(APP_ASSETS, "PandaPad.ico"), format="ICO",
                   sizes=[f.size for f in frames], append_images=frames[1:])
    print("exported", APP_ASSETS)


def main():
    os.makedirs(OUT, exist_ok=True)
    a = load()
    inside, band = interior_mask(a)
    Image.fromarray((inside * 255).astype(np.uint8)).save(os.path.join(OUT, "debug_inside.png"))
    Image.fromarray((band * 255).astype(np.uint8)).save(os.path.join(OUT, "debug_band.png"))
    labels = classify(a, inside)
    dbg = np.array([[0, 0, 0], INK, GREY, WHITE], np.uint8)[labels]
    Image.fromarray(dbg).save(os.path.join(OUT, "debug_labels.png"))
    hi = smooth_labels(labels)
    emblem = render(hi)
    emblem.save(os.path.join(OUT, "emblem_master.png"))
    square(emblem, 1024).save(os.path.join(OUT, "emblem_1024.png"))
    print("emblem master", emblem.size)
    export_app_assets(hi)


if __name__ == "__main__":
    sys.exit(main())

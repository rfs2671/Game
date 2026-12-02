"""
Pack Poly Haven CC0 texture sets (1k Diffuse, nor_gl, arm) into the two maps the Resonance/Stone shader reads:

  <name>_c.png  RGB = albedo (sRGB, mean brightness normalised), A = ambient occlusion
  <name>_n.png  RG  = tangent normal XY (OpenGL convention), B = roughness, A = crack mask (linear data)

The crack mask marks the scan's real crevices (darker than their surroundings and occluded). The shader lights them
as glowing veins, so energised fault lines follow the actual cracks in the rock instead of being painted on.

Usage:  python -I Tools/art/pack_textures.py <download_dir>/textures Assets/Resonance/Resources/Textures
The download dir holds one folder per asset id, each with Diffuse.jpg, nor_gl.jpg and arm.jpg.
"""
import os
import sys

import numpy as np
from PIL import Image
from scipy.ndimage import find_objects, gaussian_filter, label

# asset id -> short name used by the game
SETS = {
    "rock_boulder_dry": "rock",
    "rock_face_03": "cliff",
    "concrete_layers_02": "concrete",
    "concrete_floor_worn_001": "floor",
}
SIZE = 1024
TARGET_MEAN = 0.5   # mean sRGB brightness after normalisation
KEEP_SAT = 0.55     # keep this much of the scan's colour; the shader tints toward the level palette


def load(path):
    return np.asarray(Image.open(path).convert("RGB").resize((SIZE, SIZE), Image.LANCZOS), dtype=np.float32) / 255.0


def find(folder, stem):
    for ext in (".jpg", ".png"):
        p = os.path.join(folder, stem + ext)
        if os.path.exists(p):
            return p
    raise FileNotFoundError(os.path.join(folder, stem))


def main(src, dst):
    os.makedirs(dst, exist_ok=True)
    for asset, name in SETS.items():
        folder = os.path.join(src, asset)
        alb = load(find(folder, "Diffuse"))
        nor = load(find(folder, "nor_gl"))
        arm = load(find(folder, "arm"))

        lum = alb @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)
        alb = lum[..., None] + (alb - lum[..., None]) * KEEP_SAT
        alb = np.clip(alb * (TARGET_MEAN / max(1e-4, float(lum.mean()))), 0.0, 1.0)

        cracks = crack_mask(lum, arm[..., 0])
        c = np.dstack([alb, arm[..., 0]])
        n = np.dstack([nor[..., 0], nor[..., 1], arm[..., 1], cracks])
        Image.fromarray((c * 255 + 0.5).astype(np.uint8), "RGBA").save(os.path.join(dst, name + "_c.png"), optimize=True)
        Image.fromarray((n * 255 + 0.5).astype(np.uint8), "RGBA").save(os.path.join(dst, name + "_n.png"), optimize=True)
        print(f"{asset:26s} -> {name}_c.png / {name}_n.png   lum mean {lum.mean():.3f}  rough mean {arm[..., 1].mean():.2f}"
              f"  ao mean {arm[..., 0].mean():.2f}  cracks {100 * (cracks > 0.5).mean():.1f}%")


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3 - 2 * t)


def crack_mask(lum, ao, target=0.045, min_len=28, min_area=60):
    """Network of the scan's real crevices: locally darker than the surroundings and occluded, kept only where the
    dark region is a long connected line (cracks), not a pore or a blotch. Tileable (wrap)."""
    local = lum - gaussian_filter(lum, 4.0, mode="wrap")
    cavity = gaussian_filter(1.0 - ao, 0.8, mode="wrap")
    score = np.clip(-local, 0, None) + cavity * 0.6
    hi = float(np.quantile(score, 1.0 - target))
    lo = float(np.quantile(score, 1.0 - target * 2.0))
    soft = smoothstep(lo, hi, score)
    lab, count = label(soft > 0.35)
    keep = np.zeros(count + 1, dtype=bool)
    for i, sl in enumerate(find_objects(lab), start=1):
        if sl is None:
            continue
        h, w = sl[0].stop - sl[0].start, sl[1].stop - sl[1].start
        area = int((lab[sl] == i).sum())
        span = max(h, w)
        # long and thin: spans far relative to its area (a filled blob of the same span would be span^2)
        if span >= min_len and area >= min_area and area < span * span * 0.35:
            keep[i] = True
    m = soft * keep[lab]
    return np.clip(gaussian_filter(m, 0.8, mode="wrap") * 1.2, 0, 1).astype(np.float32)


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])

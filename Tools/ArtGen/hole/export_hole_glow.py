"""Export HoleGlow.png: soft light in the ice hole's water, taken from the background art itself, tinted in Unity
to mark the hole as a night target (GameLayout target choice: green while it can be picked, red once picked).

The water is the dark blue surface inside the hole of GameGround.png (1920x1080, 100 px per reference unit,
reference origin at the image centre). The crop is centred on GameLayout.FishingWater, so the sprite's centre
pivot sits on it. The mask is found at SCALE x the background's resolution (smooth edge), eased off near the
water's edge and brightest in the middle, so it reads as light from under the water, not a drawn line.
Usage: export_hole_glow.py <GameGround.png> <out png>
"""
import sys
import numpy as np
from PIL import Image
from scipy import ndimage as nd

WATER = (1.975, -0.195)   # GameLayout.FishingWater (reference units)
HALF = (64, 40)           # crop half size, background px
SCALE = 4                 # output px per background px: 400 px per reference unit
EDGE = 3.0                # background px over which the light fades in from the water's edge

src, out = sys.argv[1], sys.argv[2]
im = Image.open(src).convert("RGB")
cx = im.width / 2 + WATER[0] * 100
cy = im.height / 2 - WATER[1] * 100
box = (round(cx - HALF[0]), round(cy - HALF[1]), round(cx + HALF[0]), round(cy + HALF[1]))
crop = im.crop(box).resize(((box[2] - box[0]) * SCALE, (box[3] - box[1]) * SCALE), Image.LANCZOS)
rgb = np.asarray(crop).astype(float) / 255
r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
# Water: deep blue (low red, darker than the ice walls and snow around it).
water = np.clip((0.42 - r) / 0.12, 0, 1) * np.clip((0.78 - g) / 0.12, 0, 1)
# A round opening (5 background px) cuts the thin necks to blue patches on the hole's walls.
k = 5 * SCALE
disk = np.hypot(*np.mgrid[-k:k + 1, -k:k + 1]) <= k
solid = nd.binary_opening(water > 0.5, structure=disk)
# Keep only the water region under the crop's centre (no stray blue specks elsewhere).
labels, _ = nd.label(solid)
centre = labels[labels.shape[0] // 2, labels.shape[1] // 2]
assert centre > 0, "crop centre is not on the water"
solid = labels == centre
solid = nd.binary_fill_holes(solid)
# Fade in from the edge, then brightest in the middle (elliptic falloff over the water's own extent).
inside = nd.distance_transform_edt(solid)
edge = np.clip(inside / (EDGE * SCALE), 0, 1)
ys, xs = np.nonzero(solid)
my, mx = ys.mean(), xs.mean()
ry, rx = (ys.max() - ys.min()) / 2, (xs.max() - xs.min()) / 2
yy, xx = np.mgrid[0:solid.shape[0], 0:solid.shape[1]]
rad = np.sqrt(((xx - mx) / rx) ** 2 + ((yy - my) / ry) ** 2)
core = 0.3 + 0.7 * np.clip(1 - rad, 0, 1) ** 0.8
alpha = nd.gaussian_filter(edge * core, SCALE * 0.6)
rgba = np.zeros(alpha.shape + (4,), np.uint8)
rgba[..., :3] = 255
rgba[..., 3] = np.round(np.clip(alpha, 0, 1) * 255).astype(np.uint8)
Image.fromarray(rgba, "RGBA").save(out)
print("hole glow", out, rgba.shape[1], "x", rgba.shape[0], "px per unit", 100 * SCALE,
      "water extent (units) %.3f x %.3f" % (2 * rx / SCALE / 100, 2 * ry / SCALE / 100),
      "centroid offset (units) %.3f %.3f" % ((mx / SCALE - HALF[0]) / 100, -(my / SCALE - HALF[1]) / 100))

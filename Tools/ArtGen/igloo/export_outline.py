"""Export IglooOutline.png: the igloo's outer outline as a white band (1254 canvas, same pivot and scale as
Igloo.png), tinted in Unity to mark night targets (GameLayout.SetIglooMark).

The band follows the closed igloo's silhouette (body plus the closed door, so the doorway gets no line of its
own): it covers the art's own ink outline (INNER px inside the edge) and grows OUTER px outward, so the
coloured line reads at game size. Usage: export_outline.py <work dir> <out png>
"""
import os, sys, subprocess
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import igloo as g
import numpy as np
from PIL import Image
from scipy import ndimage as nd

INNER = 8.0   # the art's ink outline is OUTLINE_W (7) px wide
OUTER = 10.0  # extra width outside the silhouette

work, out = sys.argv[1], sys.argv[2]
svg_path = os.path.join(work, "closed.svg")
png_path = os.path.join(work, "closed.png")
open(svg_path, "w").write(g.build(0.0))
subprocess.run(["magick", "-background", "none", svg_path, png_path], check=True)
alpha = np.array(Image.open(png_path).convert("RGBA"))[..., 3].astype(float) / 255
solid = alpha >= 0.5
labels, _ = nd.label(~solid)
edge = np.unique(np.concatenate([labels[0], labels[-1], labels[:, 0], labels[:, -1]]))
outside = np.isin(labels, edge[edge > 0])
# Distance into the igloo from the outside, and out from the igloo; 1 px soft edges on both sides.
d_in = nd.distance_transform_edt(~outside)
d_out = nd.distance_transform_edt(outside)
band = np.where(outside, np.clip(OUTER + 0.5 - d_out, 0, 1), np.clip(INNER + 0.5 - d_in, 0, 1))
rgba = np.zeros(alpha.shape + (4,), np.uint8)
rgba[..., :3] = 255
rgba[..., 3] = np.round(band * 255).astype(np.uint8)
Image.fromarray(rgba, "RGBA").save(out)
print("outline", out, rgba.shape[1], "x", rgba.shape[0], "band px", INNER, "+", OUTER)

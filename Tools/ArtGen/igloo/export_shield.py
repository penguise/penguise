"""Export the Shieldbearer's shield cue (preview_shield.py) for Unity as a flipbook drawn over the igloo: the
bubble rising from the ground, its sweeps of light and the badge, on a transparent background, for a 4 s
stay at FPS. The igloo's brace (a 3% squat) is left out.

Quarter of the igloo canvas (imported at 75 pixels per unit, the igloo's 300 / 4), pivot on the igloo's
base pivot, so the flipbook sits unscaled on the igloo's origin. Writes <out>/IglooShield_<n>.png (left to
right, top row first, numbered across the sheets) and prints the cell size, frame count and pivot.

usage: python -I export_shield.py <work> <out>"""
import json, math, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import preview_heal as ph
import preview_shield as sh
from PIL import Image

SCALE = 0.25
FPS = 20
STAY = 4.0
MAX_SHEET = 2048


def main():
    work, out = sys.argv[1], sys.argv[2]
    os.makedirs(work, exist_ok=True)
    os.makedirs(out, exist_ok=True)
    sh.S = SCALE                                        # the layers read the module's scale
    tl = sh.times(STAY)
    badge = ph.svg_png(sh.badge_svg(), os.path.join(work, "shield_badge.png"), 192)
    full = ph.svg_png(sh.bubble_svg(), os.path.join(work, "shield_bubble.png"))
    size = (int(sh.W * SCALE), int(sh.W * SCALE))
    full = full.resize(size, Image.LANCZOS)
    n = int(STAY * FPS)
    frames = []
    for k in range(n):
        t = k / FPS
        im = Image.new("RGBA", size)
        for lay in (sh.bubble_layer(full, size, t, tl), sh.badge_layer(badge, size, t, tl)):
            if lay is not None:
                im.alpha_composite(lay)
        frames.append(im)
    boxes = [f.getbbox() for f in frames if f.getbbox()]
    x0 = min(b[0] for b in boxes) - 2
    y0 = min(b[1] for b in boxes) - 2
    x1 = max(b[2] for b in boxes) + 2
    y1 = max(b[3] for b in boxes) + 2
    w, h = x1 - x0, y1 - y0
    cols, rows = MAX_SHEET // w, MAX_SHEET // h
    per = cols * rows
    sheets = math.ceil(n / per)
    for s in range(sheets):
        count = min(per, n - s * per)
        im = Image.new("RGBA", (min(count, cols) * w, math.ceil(count / cols) * h))
        for j in range(count):
            im.paste(frames[s * per + j].crop((x0, y0, x1, y1)), ((j % cols) * w, (j // cols) * h))
        im.save(os.path.join(out, f"IglooShield_{s}.png"))
    px, py = sh.PIVOT[0] * SCALE, sh.PIVOT[1] * SCALE
    info = dict(cell=[w, h], cols=cols, frames=n, sheets=sheets, fps=FPS,
                pivot=[round((px - x0) / w, 6), round((y1 - py) / h, 6)])
    print(json.dumps(info))


if __name__ == "__main__":
    main()

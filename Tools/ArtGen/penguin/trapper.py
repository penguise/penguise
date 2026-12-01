"""Trapper (Tuzakçı: a banana peel at the chosen door, visitors slip home) action preview on the idle rig (idle.IdlePose): one clip, not in the game yet.

  trapper  one shot (LENGTH s), starts and ends at rest: a sly look back and forth (half-lidded eyes, low
        brows), it bends down, a banana peel pops into its far flipper (the one in front), hanging by the
        stem; it lowers it and lets go, the peel flops open on the ground; it straightens up, puffs its
        chest and snickers (three small bounces, eyes squeezed), then settles. The peel stays on the ground.

Rig limit: the far flipper turns out at most ~16 deg; the peel hangs from its tip.

usage: python -I trapper.py <work> [color]
Writes <work>/frames/*.svg|png, trapper.gif and trapper_sheet.png.
"""
import math, os, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import outfit
import run as R
import idle as I
import watchman as B
import lookout as S
from PIL import Image, ImageDraw

FPS = 20
LENGTH = 3.8


def smooth(x): return R.smootherstep(R.clamp01(x))


class Channels(S.Channels):
    def __init__(self):
        super().__init__()
        self.sly = 0.0         # brows low and flat
        self.peel = 0.0        # 0 hidden, 1 shown (pop in)
        self.drop = 0.0        # 0 hanging from the flipper, 1 lying on the ground
        self.splat = 0.0       # flop of the peel as it lands (0..1..0)


# ---- clip --------------------------------------------------------------------------------------------
SLY, BEND, SHOW, DROP, LAND, UP, SNICKER, CALM = 0.25, 0.95, 1.1, 1.45, 1.75, 1.85, 2.4, 3.2   # s
BEND_LEAN = 16


def trapper(t):
    c = Channels()
    I.breathe(t, c)
    sly = smooth((t - SLY) / 0.12) * (1 - smooth((t - CALM) / 0.12))
    c.sly = sly
    c.squint = 0.38 * sly
    # a shifty look: back over the shoulder, then forward
    c.look = I.keys(t, [(SLY, 0.0), (0.45, -1.0), (0.7, -1.0), (0.85, 1.0), (UP, 1.0), (UP + 0.3, 0.0)])
    c.head_dx += I.keys(t, [(SLY, 0.0), (0.45, -5.0), (0.7, -5.0), (0.85, 0.0)])
    # bend down to put the peel in front, then straighten
    bend = smooth((t - BEND) / 0.4) * (1 - smooth((t - UP) / 0.45))
    c.lean += BEND_LEAN * bend
    c.nod += 12 * bend
    c.stretch += -0.03 * bend
    c.root_y += 8 * bend
    c.far = 16 * smooth((t - BEND) / 0.3) * (1 - smooth((t - LAND) / 0.3))
    c.peel = smooth((t - SHOW) / 0.15)
    c.drop = smooth((t - DROP) / (LAND - DROP))
    c.splat = I.bump(t, LAND - 0.02, LAND + 0.3)
    # smug: chest out, three snickers with the eyes squeezed shut
    smug = I.envelope(t, SNICKER - 0.25, CALM + 0.2, 0.25)
    c.lean += -3 * smug
    c.stretch += 0.015 * smug
    for k in range(3):
        a = SNICKER + 0.2 * k
        h = I.bump(t, a, a + 0.2)
        c.root_y += -7 * h
        c.nod += 3 * h
    c.squint = max(c.squint, 0.8 * I.envelope(t, SNICKER - 0.05, SNICKER + 0.65, 0.08))
    c.blink = I.blink_at(t, CALM + 0.25)
    return c


def pose(t):
    h = 1 / 240
    return B.Pose(trapper(t), (trapper(t + h).wing - trapper(t - h).wing) / (2 * h))


# ---- drawing -----------------------------------------------------------------------------------------
# sly brows: both low and nearly flat over half-lidded eyes; the far one inside the head's outline
SLY_BROWS = [((560, 226), (628, 232)), ((668, 230), (708, 222))]
GROUND = (1000, 995)           # where the peel lands (its middle)
YELLOW, PALE, BROWN = "#FFD23F", "#FFF1B8", "#6D4C2E"


def brows(p, c):
    if c.sly <= 0.02:
        return ""
    return "".join(
        f'<path d="M{x0:.1f} {y0:.1f} L{x1:.1f} {y1:.1f}" fill="none" stroke="#1C0F0F" stroke-width="13" '
        f'opacity="{c.sly:.2f}"/>'
        for (x0, y0), (x1, y1) in ((p.body(*a), p.body(*b)) for a, b in SLY_BROWS))


def flap(ax, ay, tx, ty, cx, cy, back=False):
    """One drooping flap from the top of the peel (a, under the stem) arching out (c) and down to its tip (t):
    a tongue that widens past the top and narrows to a rounded, brown-tipped end."""
    n = 18
    left, right = [], []
    for i in range(n + 1):
        t = i / n
        x = (1 - t) ** 2 * ax + 2 * (1 - t) * t * cx + t * t * tx
        y = (1 - t) ** 2 * ay + 2 * (1 - t) * t * cy + t * t * ty
        dx = 2 * (1 - t) * (cx - ax) + 2 * t * (tx - cx)
        dy = 2 * (1 - t) * (cy - ay) + 2 * t * (ty - cy)
        m = math.hypot(dx, dy) or 1.0
        w = 9 + 18 * max(0.0, math.sin(math.pi * min(t, 1.0))) ** 0.6
        left.append((x - dy / m * w, y + dx / m * w))
        right.append((x + dy / m * w, y - dx / m * w))
    pts = left + right[::-1]
    d = "M" + " L".join(f"{x:.1f} {y:.1f}" for x, y in pts) + " Z"
    mid = []
    for i in range(3, n - 2):
        t = i / n
        mid.append(((1 - t) ** 2 * ax + 2 * (1 - t) * t * cx + t * t * tx,
                    (1 - t) ** 2 * ay + 2 * (1 - t) * t * cy + t * t * ty))
    stripe = "M" + " L".join(f"{x:.1f} {y:.1f}" for x, y in mid)
    return (f'<path d="{d}" fill="{PALE if back else YELLOW}"/>'
            + ('' if back else f'<path d="{stripe}" stroke="{PALE}" stroke-width="7" fill="none"/>')
            + f'<circle cx="{tx:.1f}" cy="{ty:.1f}" r="7" fill="{BROWN}" stroke="none"/>')


def peel(p, c):
    """A cartoon banana peel: a stem on top and four flaps drooping around it. Held by the stem it hangs
    with the flaps close; on the ground the flaps spread out and rest on the snow."""
    if c.peel <= 0.01:
        return ""
    gx, gy = p.wing_fn("wing-far")(*B.WING_TIP)
    k = c.drop
    # top of the peel (under the stem): below the grip while hanging, then down to the ground (small arc)
    hx, hy = gx + 4, gy + 46
    lx, ly = GROUND[0], GROUND[1] - 62
    ax = hx + (lx - hx) * k + 16 * math.sin(math.pi * k)
    ay = hy + (ly - hy) * k
    spr = (0.42 + 0.58 * k) * (1 + 0.1 * c.splat)
    drop = 112 * (1 - k) + 62 * k - 6 * c.splat        # how far the tips hang below the top
    return peel_shape(ax, ay, spr, drop, 0.4 + 0.6 * c.peel)


def peel_shape(ax, ay, spr, drop, s=1.0, spin=0.0):
    """The peel drawn from the top of its middle (a, under the stem): flap spread, tip drop, scale, spin."""
    out = [f'<g transform="translate({ax:.1f} {ay:.1f}) rotate({spin:.1f}) scale({s:.3f}) '
           f'translate({-ax:.1f} {-ay:.1f})">']
    # back flaps (inside showing), the stem, then the side and front flaps
    out.append(flap(ax, ay, ax - 34 * spr, ay + drop - 10, ax - 30 * spr, ay - 18, back=True))
    out.append(flap(ax, ay, ax + 40 * spr, ay + drop - 10, ax + 36 * spr, ay - 18, back=True))
    sx, sy = ax + 6, ay - 52
    out.append(f'<path d="M{ax:.1f} {ay:.1f} L{sx:.1f} {sy:.1f}" stroke="#111111" stroke-width="34" fill="none" '
               f'stroke-linecap="round"/>'
               f'<path d="M{ax:.1f} {ay:.1f} L{sx:.1f} {sy:.1f}" stroke="{YELLOW}" stroke-width="20" fill="none" '
               f'stroke-linecap="round"/>'
               f'<circle cx="{sx:.1f}" cy="{sy:.1f}" r="11" fill="{BROWN}" stroke-width="5"/>')
    out.append(flap(ax, ay, ax - 96 * spr, ay + drop, ax - 82 * spr, ay - 26))
    out.append(flap(ax, ay, ax + 100 * spr, ay + drop, ax + 86 * spr, ay - 26))
    out.append(flap(ax, ay, ax + 8 * spr, ay + drop + 8, ax + 4, ay + 24))
    out.append('</g>')
    return "".join(out)


def peel_flat(x, y, spin=0.0, s=1.0):
    """The peel lying on the ground with its tips at height y, centred on x (spun about its middle)."""
    ax, ay = x, y - 62
    if spin == 0.0:
        return peel_shape(ax, ay, 1.0, 62, s)
    cy = ay + 30                                  # spin about the peel's middle, not the stem's foot
    return (f'<g transform="rotate({spin:.1f} {ax:.1f} {cy:.1f})">' + peel_shape(ax, ay, 1.0, 62, s) + '</g>')


def scene(p, cloth, uid):
    c = p.c
    parts = []
    for name in ("foot-back", "foot-front"):
        dx, dy, toe = c.feet[name]
        ax, ay = R.ANKLE[name]
        parts.append(f'<g transform="translate({dx:.2f} {dy:.2f}) rotate({toe:.2f} {ax} {ay})">{R.PART[name]}</g>')
    far, near = p.wing_fn("wing-far"), p.wing_fn("wing-near")
    held = c.drop < 0.35
    if not held:
        parts.append(peel(p, c))                 # on (or nearly on) the ground: in front of the feet anyway
    parts.append(I.clip(f"fw{uid}", R.deform_d(outfit.far_wing_clip(), far), R.deform_group(R.PART["wing-far"], far)))
    parts.append(R.deform_group(R.PART["body"], p.body))
    parts.append(R.deform_group(R.PART["belly"], p.body))
    parts.append(R.deform_group(R.PART["wing-near"], near))
    parts.append(S.eyes(p, c, uid))
    parts.append(brows(p, c))
    parts.append(B.beak(p, c, uid))
    parts.append(R.deform_group(cloth["sleeve-far"], far))
    parts.append(R.deform_group(cloth["sweater"], I.skinned(p)))
    parts.append(I.clip(f"nw{uid}", R.deform_d(outfit.near_wing_clip(), near), R.deform_group(R.PART["wing-near"], near)))
    parts.append(R.deform_group(cloth["sleeve-near"], near))
    parts.append(R.deform_group(cloth["collar"], p.body))
    parts.append(R.deform_group(cloth["hat"], p.body))
    if held:
        parts.append(peel(p, c))                 # held out in front of the body
    shadow = '<ellipse cx="540" cy="1003" rx="235" ry="19" fill="#7FA4B8" opacity="0.45" stroke="none"/>'
    return shadow + "\n".join(parts)


def main():
    work = sys.argv[1]
    color = sys.argv[2] if len(sys.argv) > 2 else "#8E24AA"
    out = os.path.join(work, "frames")
    os.makedirs(out, exist_ok=True)
    for f in os.listdir(out):
        os.remove(os.path.join(out, f))
    cloth = outfit.parts(color)
    n = round(LENGTH * FPS)
    paths = []
    for k in range(n):
        path = os.path.join(out, f"trapper_{k:03d}.svg")
        open(path, "w").write(B.svg(scene(pose(k / FPS), cloth, f"t{k}")))
        paths.append(path)
    size = 512
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(lambda s: subprocess.run(["magick", s, "-resize", f"{size}x{size}", s[:-4] + ".png"], check=True),
                      paths))
    ims = [Image.open(p[:-4] + ".png").convert("RGB") for p in paths]
    frames = ims + [ims[-1]] * 14              # hold the end a moment (the peel stays)
    frames[0].save(os.path.join(work, "trapper.gif"), save_all=True, append_images=frames[1:],
                   duration=int(1000 / FPS), loop=0)
    ks = [round(i * (n - 1) / 15) for i in range(16)]
    th = size // 2
    sheet = Image.new("RGB", (th * 8, th * 2), "white")
    d = ImageDraw.Draw(sheet)
    for i, k in enumerate(ks):
        x, y = (i % 8) * th, (i // 8) * th
        sheet.paste(ims[k].resize((th, th)), (x, y))
        d.text((x + 3, y + 3), f"{k / FPS:.2f}s", fill=(0, 0, 0))
    sheet.save(os.path.join(work, "trapper_sheet.png"))
    print(n, "frames at", FPS, "fps")


if __name__ == "__main__":
    main()

"""Snow fort (an unused Shieldbearer shield idea; the game uses the igloo cue in igloo/preview_shield.py) preview on the idle rig (idle.IdlePose): one clip, not in the game.

  fort  one shot (LENGTH s): standing in its doorway, brows set, it builds a wall of snow blocks in
        front of itself: eight times it dips, scoops a block up in its far flipper (the one in front) and
        flicks it onto the wall, where it lands with a thud and a puff of snow (two rows of three, then
        two battlements with a gap between); it nods, satisfied, and ducks down out of sight behind the
        wall. The wall stays.

In the game the duck would be the run into its igloo; here it sinks behind the wall. Flippers stay
within the rig limit (the flick turns the far flipper out to ~24 deg).

usage: python -I shieldbearer_fort.py <work> [color]
Writes <work>/frames/*.svg|png, fort.gif and fort_sheet.png.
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


def smooth(x): return R.smootherstep(R.clamp01(x))


class Channels(S.Channels):
    def __init__(self):
        super().__init__()
        self.sink = 0.0        # px the penguin has ducked down behind the wall


# ---- wall --------------------------------------------------------------------------------------------
BW, BH = 212, 140              # block size, px
GROUND = 1000
# (centre x, bottom y, tilt deg) in the order they are thrown: bottom row, then the top row
ROW2, ROW3 = GROUND - BH + 6, GROUND - 2 * BH + 12
SLOTS = [(330, GROUND, -1.5), (545, GROUND, 1.5), (760, GROUND, -1.0),       # bottom row
         (332, ROW2, 1.0), (547, ROW2, -1.5), (762, ROW2, 1.5),               # middle row
         (340, ROW3, -2.0), (752, ROW3, 2.0)]                                 # battlements, a gap between
START, TOSS = 0.35, 0.42       # first scoop, time per block
SCOOP, FLICK, FLIGHT = 0.13, 0.08, 0.18  # parts of a toss: dip and scoop, flick, flight
BUILT = START + TOSS * len(SLOTS)
NOD, DUCK = BUILT + 0.15, BUILT + 0.6
SINK = 820                     # px down behind the wall (out of sight)
LENGTH = DUCK + 0.7


def toss_phase(t):
    """(index of the block being thrown, time into its toss) or (None, 0)."""
    k = math.floor((t - START) / TOSS)
    if t < START or k >= len(SLOTS):
        return None, 0.0
    return k, t - START - k * TOSS


def fort(t):
    c = Channels()
    I.breathe(t, c)
    focus = smooth((t - 0.1) / 0.12) * (1 - smooth((t - NOD) / 0.1))
    c.brows = 0.7 * focus
    c.squint = 0.15 * focus
    k, u = toss_phase(t)
    if k is not None:
        dip = I.bump(u, 0.0, SCOOP + FLICK)                 # dip down for the snow
        c.lean += 9 * dip
        c.nod += 7 * dip
        c.root_y += 6 * dip
        flick = I.bump(u, SCOOP - 0.04, SCOOP + FLICK + 0.08)
        c.far += 8 + 16 * flick                            # holds out a little, flicks up to ~24 deg
        c.lean += -3 * flick
        c.look = 0.6 * smooth((u - SCOOP) / 0.1)           # follows the block onto the wall
        land = I.bump(u, SCOOP + FLICK + FLIGHT - 0.02, SCOOP + FLICK + FLIGHT + 0.12)
        c.root_y += 3 * land                                # feels the thud
    else:
        c.far += 8 * (1 - smooth((t - BUILT) / 0.2)) * (t > START)
    # satisfied nod, then ducks down behind the wall
    c.nod += 9 * I.bump(t, NOD, NOD + 0.35)
    c.blink = I.blink_at(t, NOD + 0.05)
    d = smooth((t - DUCK) / 0.45)
    c.stretch += -0.05 * I.bump(t, DUCK - 0.12, DUCK + 0.15)  # crouches first
    c.wing += -9 * smooth((t - NOD - 0.2) / 0.25)            # tucks its flippers in to fit behind the wall
    c.sink = SINK * d * d
    return c


def pose(t):
    h = 1 / 240
    return B.Pose(fort(t), (fort(t + h).wing - fort(t - h).wing) / (2 * h))


# ---- drawing -----------------------------------------------------------------------------------------
def block(cx, by, tilt, sq=0.0, s=1.0):
    """A snow block standing on (cx, by): rounded, shaded underneath, a highlight on top; sq squashes it."""
    w, h = BW * s * (1 + 0.12 * sq), BH * s * (1 - 0.14 * sq)
    x, y = cx - w / 2, by - h
    return (f'<g transform="rotate({tilt:.2f} {cx:.1f} {by:.1f})">'
            f'<rect x="{x:.1f}" y="{y:.1f}" width="{w:.1f}" height="{h:.1f}" rx="{22 * s:.1f}" fill="#F5FAFE"/>'
            f'<path d="M{x + 14 * s:.1f} {by - 16 * s:.1f} L{x + w - 14 * s:.1f} {by - 16 * s:.1f}" stroke="#C9DCE8" '
            f'stroke-width="{12 * s:.1f}" fill="none"/>'
            f'<path d="M{x + 26 * s:.1f} {y + 22 * s:.1f} L{x + w * 0.45:.1f} {y + 22 * s:.1f}" stroke="#FFFFFF" '
            f'stroke-width="{9 * s:.1f}" fill="none"/>'
            f'<rect x="{x:.1f}" y="{y:.1f}" width="{w:.1f}" height="{h:.1f}" rx="{22 * s:.1f}" fill="none"/></g>')


def puff(cx, by, u):
    """A puff of snow kicked up where a block lands (u: 0 -> 1 over its life)."""
    if not 0 <= u <= 1:
        return ""
    out = []
    for i, (dx, dy, r) in enumerate(((-110, -20, 22), (-70, -55, 16), (105, -25, 20), (70, -60, 15), (0, -75, 13))):
        k = 0.35 + 0.65 * math.sin(math.pi * min(1.0, u * 1.4)) if u < 0.7 else (1 - u) / 0.3
        out.append(f'<circle cx="{cx + dx * (0.6 + 0.6 * u):.1f}" cy="{by + dy * (0.5 + 0.7 * u):.1f}" '
                   f'r="{r * (0.6 + 0.5 * u):.1f}" fill="#FFFFFF" stroke="#C9DCE8" stroke-width="5" '
                   f'opacity="{max(0.0, k):.2f}"/>')
    return "".join(out)


def wall(p, c, t):
    """Blocks already on the wall, the one in the air, and the landing puffs."""
    out = []
    k, u = toss_phase(t)
    done = len(SLOTS) if k is None and t >= START else (k or 0)
    land_t = SCOOP + FLICK + FLIGHT
    for i in range(len(SLOTS)):
        cx, by, tilt = SLOTS[i]
        landed_at = START + i * TOSS + land_t
        if t >= landed_at:
            sq = I.bump(t, landed_at - 0.01, landed_at + 0.16)
            out.append(block(cx, by, tilt, sq))
    # the block being scooped (in the flipper) or thrown (in the air)
    if k is not None and u < land_t:
        cx, by, tilt = SLOTS[k]
        gx, gy = p.wing_fn("wing-far")(*B.WING_TIP)
        if u < SCOOP + FLICK:
            s = 0.45 + 0.4 * smooth(u / SCOOP)              # packed as it is scooped up
            out.append(block(gx + 20, gy + 40, -10, 0.0, s))
        else:
            f = (u - SCOOP - FLICK) / FLIGHT
            x0, y0 = gx + 20, gy + 40
            x = x0 + (cx - x0) * f
            y = y0 + (by - y0) * f - 260 * math.sin(math.pi * f)
            out.append(block(x, y, -10 + (tilt + 10) * f + 360 * f * (k % 2 * 2 - 1) * 0, 0.0, 0.85 + 0.15 * f))
    for i in range(len(SLOTS)):
        cx, by, _ = SLOTS[i]
        landed_at = START + i * TOSS + land_t
        out.append(puff(cx, by, (t - landed_at) / 0.4))
    return "".join(out)


def scene(t, cloth, uid):
    p = pose(t)
    c = p.c
    parts = []
    for name in ("foot-back", "foot-front"):
        dx, dy, toe = c.feet[name]
        ax, ay = R.ANKLE[name]
        parts.append(f'<g transform="translate({dx:.2f} {dy:.2f}) rotate({toe:.2f} {ax} {ay})">{R.PART[name]}</g>')
    far, near = p.wing_fn("wing-far"), p.wing_fn("wing-near")
    parts.append(I.clip(f"fw{uid}", R.deform_d(outfit.far_wing_clip(), far), R.deform_group(R.PART["wing-far"], far)))
    parts.append(R.deform_group(R.PART["body"], p.body))
    parts.append(R.deform_group(R.PART["belly"], p.body))
    parts.append(R.deform_group(R.PART["wing-near"], near))
    parts.append(S.eyes(p, c, uid))
    parts.append(B.brows(p, c))
    parts.append(B.beak(p, c, uid))
    parts.append(R.deform_group(cloth["sleeve-far"], far))
    parts.append(R.deform_group(cloth["sweater"], I.skinned(p)))
    parts.append(I.clip(f"nw{uid}", R.deform_d(outfit.near_wing_clip(), near), R.deform_group(R.PART["wing-near"], near)))
    parts.append(R.deform_group(cloth["sleeve-near"], near))
    parts.append(R.deform_group(cloth["collar"], p.body))
    parts.append(R.deform_group(cloth["hat"], p.body))
    # ducking: it sinks, shown only above the ground (behind the wall it disappears into its doorway)
    top = ROW3 - BH                           # the wall's top
    left, right = SLOTS[0][0] - BW / 2 + 14, SLOTS[2][0] + BW / 2 - 14   # inside the blocks' rounded edges
    # while ducking, only what is above the wall's top or behind the wall shows (it goes down behind it)
    clip = (f'<rect x="-200" y="-400" width="1600" height="{GROUND + 400}"/>' if c.sink <= 0 else
            f'<rect x="-200" y="-400" width="1600" height="{top + 400}"/>'
            f'<rect x="{left:.1f}" y="{top}" width="{right - left:.1f}" height="{GROUND - top}"/>')
    body = (f'<clipPath id="g{uid}">{clip}</clipPath>'
            f'<g clip-path="url(#g{uid})"><g transform="translate(0 {c.sink:.1f})">{"".join(parts)}</g></g>')
    shadow = '<ellipse cx="560" cy="1003" rx="300" ry="20" fill="#7FA4B8" opacity="0.45" stroke="none"/>'
    # a dark doorway behind it (where it ducks into)
    door = (f'<path d="M300 {GROUND} L300 640 Q300 470 540 470 Q780 470 780 640 L780 {GROUND} Z" fill="#2B3A47" '
            f'opacity="0.0"/>')
    return shadow + door + body + wall(p, c, t)


VIEW = (-60, -190, 1340, 1340)


def main():
    work = sys.argv[1]
    color = sys.argv[2] if len(sys.argv) > 2 else "#3949AB"
    out = os.path.join(work, "frames")
    os.makedirs(out, exist_ok=True)
    for f in os.listdir(out):
        os.remove(os.path.join(out, f))
    cloth = outfit.parts(color)
    n = round(LENGTH * FPS)
    paths = []
    for k in range(n):
        path = os.path.join(out, f"fort_{k:03d}.svg")
        open(path, "w").write(B.svg(scene(k / FPS, cloth, f"f{k}")))
        paths.append(path)
    size = 512
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(lambda s: subprocess.run(["magick", s, "-resize", f"{size}x{size}", s[:-4] + ".png"], check=True),
                      paths))
    ims = [Image.open(p[:-4] + ".png").convert("RGB") for p in paths]
    frames = ims + [ims[-1]] * 14
    frames[0].save(os.path.join(work, "fort.gif"), save_all=True, append_images=frames[1:],
                   duration=int(1000 / FPS), loop=0)
    ks = [round(i * (n - 1) / 15) for i in range(16)]
    th = size // 2
    sheet = Image.new("RGB", (th * 8, th * 2), "white")
    d = ImageDraw.Draw(sheet)
    for i, k in enumerate(ks):
        x, y = (i % 8) * th, (i // 8) * th
        sheet.paste(ims[k].resize((th, th)), (x, y))
        d.text((x + 3, y + 3), f"{k / FPS:.2f}s", fill=(0, 0, 0))
    sheet.save(os.path.join(work, "fort_sheet.png"))
    print(n, "frames at", FPS, "fps")


if __name__ == "__main__":
    main()

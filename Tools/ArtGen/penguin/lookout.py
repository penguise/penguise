"""Lookout (Gözcü: sees who came to the watched igloo) action preview on the idle rig (idle.IdlePose):
one clip, not in the game yet.

  lookout  2 breaths, starts and ends hidden: it stands behind the watched igloo, at the dome's edge on the ice's
       side, and sidles out from behind it until half its body shows, leaning out with narrowed eyes and one
       brow raised; it watches the way visitors come, eyes going back and forth; something startles it and it
       ducks back behind the dome in a flash; after a pause it peeks out again, watches a little longer, then
       slips back out of sight

The igloo hides it by depth (the penguin stands behind the dome's base center), so the frames are the whole
penguin, transparent; its feet pivot is the peeking spot and the clip starts and ends HIDE px to its left.
The igloo (Igloo.png at 300 px/unit) is only the preview's foreground: the frames themselves are transparent.

usage: python -I lookout.py <work> [color]
Writes <work>/frames/*.svg|png, lookout.gif and lookout_sheet.png.
"""
import math, os, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import outfit
import run as R
import idle as I
import watchman as B
from PIL import Image, ImageDraw

FPS = 20
LENGTH = 2 * I.BREATH


def smooth(x): return R.smootherstep(R.clamp01(x))


class Channels(B.Channels):
    def __init__(self):
        super().__init__()
        self.look = 0.0        # eye direction, -1 back .. +1 forward
        self.suspicious = 0.0  # 0 none, 1 near brow low and flat, far brow raised
        self.tiptoe = 0.0      # 0 flat, 1 heels up
        self.side = 0.0        # px the whole penguin is moved sideways (feet included)


# ---- clip --------------------------------------------------------------------------------------------
# Where the feet stand at the peek in Igloo.png px (behind the dome, at its right edge; GameLayout mirrors it
# to the left edge for igloos whose ice is on the left), and how far left it stands hidden (canvas px).
STAND = (1110.0, 700.0)
HIDE = 330.0
TIPTOE_LIFT = 14                                      # px (foot(), kept for the heels)
# (start, end, from, to) of each sideways move: 0 hidden .. 1 peeking
MOVES = [(0.3, 1.05, 0.0, 1.0), (2.25, 2.43, 1.0, 0.0), (3.0, 3.55, 0.0, 1.0), (4.15, 4.6, 1.0, 0.0)]
STARTLE = 2.2                                         # s: it hears something and ducks back


def out_amount(t):
    v = 0.0
    for t0, t1, a, b in MOVES:
        if t >= t1:
            v = b
        elif t >= t0:
            return a + (b - a) * smooth((t - t0) / (t1 - t0))
    return v


def lookout(t):
    c = Channels()
    I.breathe(t, c)
    out = out_amount(t)
    h = 1 / 60
    moving = abs(out_amount(t + h) - out_amount(t - h)) / (2 * h)
    c.side = -HIDE * (1 - out)
    c.root_y += -6 * min(1.0, moving)                 # a light sidle
    c.lean += 10 * out
    c.head_dx += 30 * out
    c.nod += 2 * out
    watch = smooth((t - 0.2) / 0.4)
    startled = I.bump(t, STARTLE - 0.05, STARTLE + 0.5)
    c.suspicious = watch * (1 - startled)
    c.squint = (0.35 * watch) * (1 - startled)
    # eyes scan back and forth while it watches
    c.look = watch * (0.6 + 0.4 * math.sin(2 * math.pi * 0.9 * (t - 1.0))) * (1 - startled)
    c.blink = max(I.blink_at(t, 1.6), I.blink_at(t, 3.85))
    for name, phase in (("foot-back", 0.0), ("foot-front", 0.5)):
        lift = 10 * min(1.0, moving) * max(0.0, math.sin(2 * math.pi * (2.2 * t + phase)))
        c.feet[name] = (0.0, -lift, 0.0)
    return c


def pose(t):
    h = 1 / 240
    return B.Pose(lookout(t), (lookout(t + h).wing - lookout(t - h).wing) / (2 * h))


# ---- drawing -----------------------------------------------------------------------------------------
LOOK_PX = 5                    # eye shift at look = 1 (along the face)
# brows at rest (calm, hidden) -> suspicious: near brow low and flat over the narrowed eye, far brow raised
SUS_BROWS = [((562, 222), (628, 226)), ((666, 210), (708, 196))]


def eyes(p, c, uid):
    """Eyes shifted by look; squint and blink close them from the top."""
    out = []
    lid = max(c.squint, c.blink)
    for k, ((cx, cy), rx, ry) in enumerate(B.EYES):
        ex = cx + LOOK_PX * c.look
        x, y = p.body(ex, cy)
        ang = p.angle(p.height(cy))
        rx2, ry2 = rx * p.sx, ry * p.sy
        hx, hy = p.body(ex - rx * 0.3 + 3 * c.look, cy - ry * 0.47)
        clip = ""
        if lid > 0:
            top = y - ry2 + 2 * ry2 * min(lid, 0.93)
            clip = (f'<clipPath id="lid{uid}{k}"><rect x="{x - rx2 * 2:.1f}" y="{top:.1f}" width="{rx2 * 4:.1f}" '
                    f'height="{ry2 * 3:.1f}" transform="rotate({ang:.2f} {x:.1f} {y:.1f})"/></clipPath>')
        hl = "" if lid > 0.6 else (f'<ellipse cx="{hx:.1f}" cy="{max(hy, y - ry2 + 2 * ry2 * lid + 6):.1f}" '
                                   f'rx="{5 if k == 0 else 4}" ry="{7 if k == 0 else 6}" fill="#FFFFFF"/>')
        out.append(clip + f'<g{f" clip-path={chr(34)}url(#lid{uid}{k}){chr(34)}" if lid > 0 else ""}>'
                   f'<ellipse cx="{x:.1f}" cy="{y:.1f}" rx="{rx2:.1f}" ry="{ry2:.1f}" fill="#1C0F0F" '
                   f'transform="rotate({ang:.2f} {x:.1f} {y:.1f})"/>{hl}</g>')
    return "".join(out)


def brows(p, c):
    if c.suspicious <= 0.02:
        return ""
    out = []
    for a, b in SUS_BROWS:
        (x0, y0), (x1, y1) = p.body(*a), p.body(*b)
        out.append(f'<path d="M{x0:.1f} {y0:.1f} L{x1:.1f} {y1:.1f}" fill="none" stroke="#1C0F0F" '
                   f'stroke-width="12" opacity="{c.suspicious:.2f}"/>')
    return "".join(out)


def foot(name, k):
    """Heel up by k (0..1): the foot turns about its ball, which stays planted (the body rises with it)."""
    (ax, ay), (bx, by) = R.ANKLE[name], R.BALL[name]
    # angle that lifts the ankle by the body's rise, turning about the ball
    lift = TIPTOE_LIFT * k
    r = math.hypot(ax - bx, ay - by)
    a0 = math.atan2(ay - by, ax - bx)
    a1 = a0
    for _ in range(30):                     # solve the ankle's height above the ball for the lift
        ny = by + r * math.sin(a1)
        a1 -= (ny - (ay - lift)) / (r * math.cos(a1) + 1e-6) * 0.5
    turn = math.degrees(a1 - a0)
    nax, nay = bx + r * math.cos(a1), by + r * math.sin(a1)
    return nax - ax, nay - ay, turn


def scene(p, cloth, uid):
    c = p.c
    parts = []
    for name in ("foot-back", "foot-front"):
        dx, dy, toe = foot(name, c.tiptoe)
        fx, fy, ftoe = c.feet[name]
        ax, ay = R.ANKLE[name]
        parts.append(f'<g transform="translate({dx + fx:.2f} {dy + fy:.2f}) rotate({toe + ftoe:.2f} {ax} {ay})">'
                     f'{R.PART[name]}</g>')
    far, near = p.wing_fn("wing-far"), p.wing_fn("wing-near")
    parts.append(I.clip(f"fw{uid}", R.deform_d(outfit.far_wing_clip(), far), R.deform_group(R.PART["wing-far"], far)))
    parts.append(R.deform_group(R.PART["body"], p.body))
    parts.append(R.deform_group(R.PART["belly"], p.body))
    parts.append(R.deform_group(R.PART["wing-near"], near))
    parts.append(eyes(p, c, uid))
    parts.append(brows(p, c))
    parts.append(B.beak(p, c, uid))
    parts.append(R.deform_group(cloth["sleeve-far"], far))
    parts.append(R.deform_group(cloth["sweater"], I.skinned(p)))
    parts.append(I.clip(f"nw{uid}", R.deform_d(outfit.near_wing_clip(), near), R.deform_group(R.PART["wing-near"], near)))
    parts.append(R.deform_group(cloth["sleeve-near"], near))
    parts.append(R.deform_group(cloth["collar"], p.body))
    parts.append(R.deform_group(cloth["hat"], p.body))
    shadow = '<ellipse cx="540" cy="1003" rx="235" ry="19" fill="#7FA4B8" opacity="0.45" stroke="none"/>'
    return f'<g transform="translate({c.side:.1f} 0)">' + shadow + "\n".join(parts) + '</g>'


# ---- preview background: the watched igloo -------------------------------------------------------------
PROPS = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../../Assets/Sprites/Props"))
K = 1250 / 300
VIEW = (-1500, -500, 2500, 1900)


def svg(inner):
    x, y, w, h = VIEW
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="{x} {y} {w} {h}">'
            f'<g stroke="#111111" stroke-width="7" stroke-linejoin="round" stroke-linecap="round">{inner}</g></svg>')


def foreground(size):
    """The igloo and its closed door around the view (drawn over the penguin, which is behind it)."""
    x, y, w, h = VIEW
    x0, y0 = STAND[0] + (x - 512) / K, STAND[1] + (y - 1008) / K
    igloo = Image.open(os.path.join(PROPS, "Igloo.png")).convert("RGBA")
    door = Image.open(os.path.join(PROPS, "IglooDoorFront.png")).convert("RGBA")
    hx, hy = 0.775521 * 1254, (1 - 0.231698) * 1254
    igloo.alpha_composite(door, (round(hx - 0.9696435 * 214), round(hy - (1 - 0.1298808) * 343)))
    out_h = round(size * h / w)
    return igloo.resize((size, out_h), Image.LANCZOS, box=(x0, y0, x0 + w / K, y0 + h / K))


def main():
    work = sys.argv[1]
    color = sys.argv[2] if len(sys.argv) > 2 else "#43A047"
    out = os.path.join(work, "frames")
    os.makedirs(out, exist_ok=True)
    for f in os.listdir(out):
        os.remove(os.path.join(out, f))
    cloth = outfit.parts(color)
    n = round(LENGTH * FPS)
    paths = []
    for k in range(n):
        path = os.path.join(out, f"lookout_{k:03d}.svg")
        open(path, "w").write(svg(scene(pose(k / FPS), cloth, f"s{k}")))
        paths.append(path)
    fgd = foreground(600)
    bg = Image.new("RGBA", fgd.size, (238, 246, 251, 255))
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(lambda s: subprocess.run(["magick", "-background", "none", s, "-resize", f"{bg.width}x",
                                                s[:-4] + "_fg.png"], check=True), paths))
    ims = []
    for path in paths:
        im = bg.copy()
        im.alpha_composite(Image.open(path[:-4] + "_fg.png").convert("RGBA").resize(bg.size, Image.LANCZOS))
        im.alpha_composite(fgd)
        ims.append(im.convert("RGB"))
    frames = ims * 2
    frames[0].save(os.path.join(work, "lookout.gif"), save_all=True, append_images=frames[1:],
                   duration=int(1000 / FPS), loop=0)
    ks = [round(i * n / 16) for i in range(16)]
    tw, th = bg.width // 2, bg.height // 2
    sheet = Image.new("RGB", (tw * 8, th * 2), "white")
    d = ImageDraw.Draw(sheet)
    for i, k in enumerate(ks):
        x, y = (i % 8) * tw, (i // 8) * th
        sheet.paste(ims[k].resize((tw, th)), (x, y))
        d.text((x + 3, y + 3), f"{k / FPS:.2f}s", fill=(0, 0, 0))
    sheet.save(os.path.join(work, "lookout_sheet.png"))
    print(n, "frames at", FPS, "fps")


if __name__ == "__main__":
    main()

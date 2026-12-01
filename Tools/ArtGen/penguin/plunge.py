"""Voted-out plunge preview on the idle rig (idle.IdlePose): one clip, not in the game yet.

  plunge  the player voted out jumps into the ice hole: standing beside the hole it looks down at the
          water, trembling, and gulps; it takes a deep breath with its eyes shut, crouches and jumps up
          and over in an arc, flippers a little out, then drops feet first, straight as a pencil, into
          the middle of the hole; a crown of drops and a splash column go up, rings spread over the
          water, a few bubbles come up and pop, and the water calms (the clip ends on the empty hole)

The scene is the game's own hole: GameGround.png cropped around it and scaled to the canvas (12.5 canvas
px per background px), with the penguin on GameLayout's fishing stand point (0.72 units left of the
water). The penguin is drawn whole and moved as one group; over the water it is clipped at the water's
centre line. Flippers stay within ~25 deg out.

usage: python -I plunge.py <work> [color]
Writes <work>/frames/*.svg|png, plunge.gif and plunge_sheet.png.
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
import cleaner as C

FPS = 20


def smooth(x): return R.smootherstep(R.clamp01(x))


class Channels(S.Channels):
    def __init__(self):
        super().__init__()
        self.worry = 0.0       # 0 none, 1 worried brows (inner ends up)
        self.x = 0.0           # whole penguin, px
        self.y = 0.0           # whole penguin, px (+ down)


# ---- the hole: the game's own (GameGround.png at the game's scale) -------------------------------------
# One background px is 12.5 canvas px (100 vs 1250 px/unit). The penguin stands where GameLayout's
# FishingStandPoint puts it: FishingStand (0.72 units = 900 canvas px) left of FishingWater, feet level
# with the water's centre; canvas x 512 is the feet pivot.
GROUND_PNG = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                           "../../../Assets/Sprites/Backgrounds/GameGround.png"))
BG_SCALE = 12.5
WATER_BG = (1157.5, 559.5)     # FishingWater (1.975, -0.195) in background px (1920 x 1080, centred)
STAND_X, FEET_Y = 512.0, 1000.0
HOLE = (STAND_X + 900.0, FEET_Y)                     # water centre, canvas px
WATER_RX, WATER_RY = 530.0, 280.0                    # the water's ellipse (84 x 45 background px)
WATER_LINE = HOLE[1]                                 # over the water the penguin is clipped below this
VISIBLE_WATER = (HOLE[0], HOLE[1] + 40, 500.0, 220.0)   # open water under the back wall (rings, bubbles)


def to_bg(x, y):
    return WATER_BG[0] + (x - HOLE[0]) / BG_SCALE, WATER_BG[1] + (y - HOLE[1]) / BG_SCALE


# ---- clip --------------------------------------------------------------------------------------------
LOOK, BREATH_IN, CROUCH, JUMP = 0.25, 1.35, 1.95, 2.3      # s
APEX = 260.0                   # px above the start
ENTRY_DY = 0.0                 # feet reach the water level with the start
FLIGHT = 0.72                  # s, take-off to the feet touching the water
G = ((math.sqrt(2 * APEX) + math.sqrt(2 * (APEX + ENTRY_DY))) / FLIGHT) ** 2   # px/s^2
V0 = math.sqrt(2 * G * APEX)
ENTRY = JUMP + FLIGHT
GONE = ENTRY + 0.55            # fully under
LENGTH = ENTRY + 3.0


def plunge(t):
    c = Channels()
    I.breathe(t, c)
    # nervous look down at the water: worried brows, wide eyes, trembling
    look = smooth((t - LOOK) / 0.4)
    c.look = look
    c.worry = look
    c.nod += 9 * look * (1 - smooth((t - BREATH_IN) / 0.3))
    tremble = I.envelope(t, LOOK + 0.2, BREATH_IN, 0.15)
    c.head_dx += 2.6 * math.sin(2 * math.pi * 11 * t) * tremble
    c.lean += 0.8 * math.sin(2 * math.pi * 9 * t + 1) * tremble
    gulp = I.bump(t, 0.95, 1.25)
    c.root_y += 6 * gulp
    c.nod += 4 * gulp
    c.stretch += -0.02 * gulp
    # deep breath with eyes shut
    breath = I.bump(t, BREATH_IN, CROUCH + 0.1)
    c.stretch += 0.05 * breath
    c.head_dy += -6 * breath
    c.wing += 8 * breath
    c.squint = smooth((t - BREATH_IN - 0.1) / 0.15) * (1 - smooth((t - CROUCH + 0.05) / 0.15))
    # crouch, then spring
    crouch = smooth((t - CROUCH) / 0.25) * (1 - smooth((t - JUMP + 0.04) / 0.08))
    c.root_y += 26 * crouch
    c.stretch += -0.07 * crouch
    c.lean += 7 * crouch
    c.wing += -4 * crouch
    if t >= JUMP:
        u = t - JUMP
        k = min(1.0, u / FLIGHT)
        c.x = (HOLE[0] - STAND_X) * smooth(k * 1.08) if k < 1 else HOLE[0] - STAND_X
        c.y = -V0 * u + 0.5 * G * u * u
        air = 1 - smooth((t - JUMP - FLIGHT * 0.55) / (FLIGHT * 0.35))
        c.stretch += 0.06
        c.wing += 24 * smooth(u / 0.12) * air        # flippers out on the way up, in for the drop
        c.lean += -4 * smooth(u / 0.15) * air
        c.look = 1 - 2 * smooth((t - JUMP) / 0.3) * air
        c.worry = 1.0
    return c


def pose(t):
    h = 1 / 240
    return B.Pose(plunge(t), (plunge(t + h).wing - plunge(t - h).wing) / (2 * h))


# ---- drawing -----------------------------------------------------------------------------------------
WORRY_BROWS = [((562, 220), (624, 204)), ((668, 204), (712, 218))]   # inner ends up


def worry_brows(p, c):
    if c.worry <= 0.02:
        return ""
    out = []
    for a, b in WORRY_BROWS:
        (x0, y0), (x1, y1) = p.body(*a), p.body(*b)
        out.append(f'<path d="M{x0:.1f} {y0:.1f} L{x1:.1f} {y1:.1f}" fill="none" stroke="#1C0F0F" '
                   f'stroke-width="12" opacity="{c.worry:.2f}"/>')
    return "".join(out)


def penguin(p, cloth, uid):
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
    parts.append(worry_brows(p, c))
    parts.append(B.beak(p, c, uid))
    parts.append(R.deform_group(cloth["sleeve-far"], far))
    parts.append(R.deform_group(cloth["sweater"], I.skinned(p)))
    parts.append(I.clip(f"nw{uid}", R.deform_d(outfit.near_wing_clip(), near), R.deform_group(R.PART["wing-near"], near)))
    parts.append(R.deform_group(cloth["sleeve-near"], near))
    parts.append(R.deform_group(cloth["collar"], p.body))
    parts.append(R.deform_group(cloth["hat"], p.body))
    return "\n".join(parts)


def water_fx(t, uid):
    """Rings and bubbles on the water, clipped to the water surface."""
    if t < ENTRY:
        return ""
    hx, wy = HOLE
    out = []
    for k in range(3):
        u = (t - ENTRY - 0.25 * k) / 1.6
        if 0 <= u <= 1:
            rx = 90 + 420 * smooth(u ** 0.7)
            out.append(f'<ellipse cx="{hx}" cy="{wy}" rx="{rx:.1f}" ry="{rx * WATER_RY / WATER_RX:.1f}" fill="none" '
                       f'stroke="#D8F0FA" stroke-width="{10 * (1 - u) + 3:.1f}" opacity="{1 - u:.2f}"/>')
    for k, (dx, start) in enumerate(((-30, 0.9), (25, 1.25), (-5, 1.55), (40, 1.85))):
        u = (t - ENTRY - start) / 0.45
        if 0 <= u <= 1:
            r = 9 + 7 * smooth(u)
            if u < 0.8:
                out.append(f'<circle cx="{hx + dx:.1f}" cy="{wy - 4 - 10 * u:.1f}" r="{r:.1f}" fill="#7FC1DE" '
                           f'stroke="#D8F0FA" stroke-width="4"/>')
            else:
                v = (u - 0.8) / 0.2
                out.append(f'<ellipse cx="{hx + dx:.1f}" cy="{wy - 12:.1f}" rx="{r * (1 + v):.1f}" ry="{r * 0.4 * (1 + v):.1f}" '
                           f'fill="none" stroke="#D8F0FA" stroke-width="4" opacity="{1 - v:.2f}"/>')
    if not out:
        return ""
    vx, vy, vrx, vry = VISIBLE_WATER
    return (f'<clipPath id="wa{uid}"><ellipse cx="{vx}" cy="{vy}" rx="{vrx}" ry="{vry}"/></clipPath>'
            f'<g clip-path="url(#wa{uid})">{"".join(out)}</g>')


DROPS = [(-1.0, 0.55, 1.0), (-0.7, 0.85, 0.8), (-0.35, 1.0, 1.1), (0.35, 1.0, 1.1),
         (0.7, 0.85, 0.8), (1.0, 0.55, 1.0), (-0.85, 0.35, 0.7), (0.85, 0.35, 0.7)]   # (out, up, size)


def splash(t):
    """Crown of drops and a column of water thrown up as the penguin goes in."""
    if t < ENTRY:
        return ""
    hx, wy = HOLE
    u = t - ENTRY
    out = []
    # the column: a tall drop shape rising and falling back
    h = 430 * I.bump(u, 0.45, 1.35) ** 0.8   # once the penguin is under
    if h > 4:
        w = 80 + 30 * smooth((u - 0.45) / 0.5)
        out.append(f'<path d="M{hx - w:.1f} {wy:.1f} C{hx - w * 0.5:.1f} {wy - h * 0.6:.1f} {hx - 18:.1f} {wy - h:.1f} '
                   f'{hx:.1f} {wy - h:.1f} C{hx + 18:.1f} {wy - h:.1f} {hx + w * 0.5:.1f} {wy - h * 0.6:.1f} {hx + w:.1f} {wy:.1f} Z" '
                   f'fill="#BFE6F7" stroke-width="6"/>')
        out.append(f'<circle cx="{hx:.1f}" cy="{wy - h - 34:.1f}" r="{24 * min(1, h / 160):.1f}" fill="#BFE6F7" stroke-width="5"/>')
    # the crown
    for k, (dir_x, up, size) in enumerate(DROPS):
        side = 1 if dir_x >= 0 else -1
        x = hx + side * (215 + 90 * abs(dir_x)) + dir_x * 300 * u
        y = wy - 20 - (1000 * up * u - 0.5 * 2600 * u * u)
        if u < 0.05 or u > 0.9 or y > wy + 30:
            continue
        r = 22 * size * (1 - 0.3 * u)
        out.append(f'<ellipse cx="{x:.1f}" cy="{y:.1f}" rx="{r:.1f}" ry="{r * 1.25:.1f}" fill="#BFE6F7" stroke-width="5"/>')
    # a white burst on the surface right at entry
    v = u / 0.3
    if v < 1:
        out.append(f'<ellipse cx="{hx}" cy="{wy:.1f}" rx="{120 + 140 * v:.1f}" ry="{30 + 20 * v:.1f}" fill="#E8F7FF" '
                   f'stroke="none" opacity="{1 - v:.2f}"/>')
    return "".join(out)


VIEW = (110, -340, 2220, 1860)    # x, y, width, height: the jump's top and the whole hole


def svg(inner):
    """Transparent frame; main() lays it over the game's background."""
    x, y, w, h = VIEW
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="{x} {y} {w} {h}">'
            f'<g stroke="#111111" stroke-width="7" stroke-linejoin="round" stroke-linecap="round">{inner}</g></svg>')


def background(size):
    """The game's background around the hole, scaled up to the canvas and fitted to `size` px wide."""
    x, y, w, h = VIEW
    (bx0, by0), (bx1, by1) = to_bg(x, y), to_bg(x + w, y + h)
    im = Image.open(GROUND_PNG).convert("RGB")
    return im.resize((size, round(size * h / w)), Image.LANCZOS, box=(bx0, by0, bx1, by1))


def scene(t, cloth, uid):
    p = pose(t)
    c = p.c
    parts = [water_fx(t, uid)]
    # shadow under the penguin while it is over the ice, shrinking with height
    if c.x < HOLE[0] - STAND_X - WATER_RX * 0.8:
        lift = max(0.0, -c.y)
        parts.append(f'<ellipse cx="{540 + c.x:.1f}" cy="1003" rx="{235 - 0.35 * lift:.1f}" ry="{19 - 0.03 * lift:.1f}" '
                     f'fill="#5F8FAA" opacity="0.4" stroke="none"/>')
    if t < GONE:
        x, y, w, h = VIEW
        hx0, hx1 = HOLE[0] - WATER_RX, HOLE[0] + WATER_RX
        keep = (f'<rect x="{x}" y="{y}" width="{w}" height="{WATER_LINE - y:.1f}"/>'
                f'<rect x="{x}" y="{y}" width="{hx0 - x:.1f}" height="{h}"/>'
                f'<rect x="{hx1:.1f}" y="{y}" width="{x + w - hx1:.1f}" height="{h}"/>')
        parts.append(f'<clipPath id="wl{uid}">{keep}</clipPath>'
                     f'<g clip-path="url(#wl{uid})"><g transform="translate({c.x:.1f} {c.y:.1f})">'
                     f'{penguin(p, cloth, uid)}</g></g>')
    parts.append(splash(t))
    return "\n".join(parts)


def main():
    work = sys.argv[1]
    color = sys.argv[2] if len(sys.argv) > 2 else "#E53935"
    cloth = outfit.parts(color)
    size = 900
    out = os.path.join(work, "frames")
    os.makedirs(out, exist_ok=True)
    for f in os.listdir(out):
        os.remove(os.path.join(out, f))
    n = round(LENGTH * FPS)
    paths = []
    for k in range(n):
        path = os.path.join(out, f"plunge_{k:03d}.svg")
        open(path, "w").write(svg(scene(k / FPS, cloth, f"p{k}")))
        paths.append(path)
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(lambda s: subprocess.run(["magick", "-background", "none", s, "-resize", f"{size}x",
                                                s[:-4] + "_fg.png"], check=True), paths))
    bg = background(size).convert("RGBA")
    ims = []
    for s in paths:
        fg = Image.open(s[:-4] + "_fg.png").convert("RGBA").resize(bg.size, Image.LANCZOS)
        im = bg.copy()
        im.alpha_composite(fg)
        im = im.convert("RGB")
        im.save(s[:-4] + ".png")
        ims.append(im)
    C.save_gif(os.path.join(work, "plunge.gif"), ims, FPS)
    ks = [round(i * n / 16) for i in range(16)]
    tw, th = size // 3, bg.size[1] // 3
    sheet = Image.new("RGB", (tw * 8, th * 2), "white")
    d = ImageDraw.Draw(sheet)
    for i, k in enumerate(ks):
        x, y = (i % 8) * tw, (i // 8) * th
        sheet.paste(ims[k].resize((tw, th)), (x, y))
        d.text((x + 3, y + 3), f"{k / FPS:.2f}s", fill=(0, 0, 0))
    sheet.save(os.path.join(work, "plunge_sheet.png"))
    print(n, "frames at", FPS, "fps")


if __name__ == "__main__":
    main()

"""Framer (Suçlayıcı: the target shows as a traitor if knocked out or voted out) action preview on the idle rig (idle.IdlePose): one clip, not in the game yet.

  framer  2 breaths, starts and ends at rest (loops): standing in front of the target's igloo, left of its
         door, a bucket of yellow paint pops into its far flipper (the one in front), hanging by its bail; it
         narrows its eyes slyly, draws the bucket back a little and tips it mouth forward with a flick, so
         a gob of yellow paint flies up onto the closed door and splats there, drips running down; the bucket
         swings back and settles while it snickers, then the bucket goes away (the splat fades at the end
         only so the preview loops; the mark that stays on the igloo is the igloo's own cue)

Rig limit: the far flipper goes out at most ~26 deg; the tip is carried by the bucket turning on its
bail, not by the flipper. The igloo and its door are the game's sprites (Igloo.png, IglooDoorFront.png at
their 300 px/unit), only as the preview's background: the frames themselves are transparent.

usage: python -I framer.py <work> [color] [yellow|red|magenta|blue]
Writes <work>/frames/*.svg|png, framer.gif and framer_sheet.png.
"""
import math, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import outfit
import run as R
import idle as I
import watchman as B
import lookout as S
import cleaner as C
from PIL import Image

FPS = 20
LENGTH = 2 * I.BREATH


def smooth(x): return R.smootherstep(R.clamp01(x))


class Channels(S.Channels):
    def __init__(self):
        super().__init__()
        self.bucket = 0.0      # 0 hidden, 1 shown (pop in/out)
        self.swing = 0.0       # bucket turn about the grip, deg (+ = bottom forward)


# ---- clip --------------------------------------------------------------------------------------------
SHOW, SLY, BACK, FLING, RELEASE, SNICKER, HIDE, FADE = 0.3, 0.6, 1.35, 1.75, 1.93, 2.45, 3.95, 4.3   # s
FLIGHT = 0.28                  # s, the paint's flight to the door
LAND = RELEASE + FLIGHT


TIP = 85                       # deg, the bucket tipped mouth forward at the fling


def swing_angle(t):
    """Bucket turn (+ = mouth tipped forward): a wobble as it appears, a small draw back, a quick tip
    forward that throws the paint, a short hold, then back to hanging with a damped wobble."""
    if t <= SHOW:
        return 0.0
    a = 6 * math.sin(2 * math.pi * (t - SHOW) / 0.7) * math.exp(-(t - SHOW) * 3.0)
    tip = I.keys(t, [(BACK, 0.0), (FLING, -8.0), (FLING + 0.22, TIP), (FLING + 0.45, TIP - 6), (FLING + 0.85, 0.0)])
    if t > FLING + 0.85:
        u = t - FLING - 0.85
        a += -14 * math.sin(2 * math.pi * u / 0.6) * math.exp(-u * 4.0)
    return a + tip


def framer(t):
    c = Channels()
    I.breathe(t, c)
    c.bucket = smooth((t - SHOW) / 0.18) * (1 - smooth((t - HIDE) / 0.18))
    sly = smooth((t - SLY) / 0.35) * (1 - smooth((t - HIDE + 0.1) / 0.45))
    c.suspicious = sly
    c.squint = 0.4 * sly
    c.look = sly
    c.swing = swing_angle(t)
    hold = smooth((t - SHOW) / 0.3) * (1 - smooth((t - HIDE + 0.1) / 0.3))
    back = I.keys(t, [(BACK, 0.0), (FLING, 1.0), (FLING + 0.25, -1.0), (FLING + 0.7, 0.0)]) if t > BACK else 0.0
    c.far = 10 * hold - 4 * max(0.0, back) + 16 * max(0.0, -back)
    c.lean += -4 * max(0.0, back) + 8 * max(0.0, -back)
    c.head_dx += 10 * max(0.0, -back)
    # snicker: three quick beak opens with small head bobs
    for k in range(3):
        b = I.bump(t, SNICKER + 0.22 * k, SNICKER + 0.22 * k + 0.2)
        c.beak += 11 * b
        c.nod += -3 * b
        c.root_y += -3 * b
    c.squint += 0.25 * I.envelope(t, SNICKER, SNICKER + 0.7, 0.1)
    c.blink = max(I.blink_at(t, 0.12), I.blink_at(t, HIDE + 0.25))
    return c


def pose(t):
    h = 1 / 240
    return B.Pose(framer(t), (framer(t + h).wing - framer(t - h).wing) / (2 * h))


# ---- drawing -----------------------------------------------------------------------------------------
OUTLINE = "#111111"
SIZE = 1.35                    # bucket scale
PAINTS = {                     # paint, its shade, its highlight
    "red": ("#E53935", "#A31B1B", "#FF8A80"),
    "yellow": ("#FDD835", "#C49000", "#FFF59D"),
    "magenta": ("#E91E8C", "#9C0F5C", "#FF8AC8"),
    "blue": ("#1E88E5", "#0D47A1", "#90CAF9"),
}
PAINT, PAINT_DARK, PAINT_LIGHT = PAINTS["yellow"]
RIM_Y, BOTTOM_Y = 78, 175      # bucket, below the grip, px
RIM_W, BOTTOM_W = 56, 44       # half widths
def bucket_local():
    """The bucket in its own frame, hanging down from the grip at (0, 0) (the bail is drawn in the scene)."""
    rim = f'<ellipse cx="0" cy="{RIM_Y}" rx="{RIM_W}" ry="15"'
    body = (f'M{-RIM_W} {RIM_Y} L{-BOTTOM_W} {BOTTOM_Y - 10} C{-BOTTOM_W} {BOTTOM_Y + 6} {BOTTOM_W} {BOTTOM_Y + 6} '
            f'{BOTTOM_W} {BOTTOM_Y - 10} L{RIM_W} {RIM_Y} Z')
    drip = (f'M{-30} {RIM_Y + 6} C{-30} {RIM_Y + 30} {-20} {RIM_Y + 40} {-20} {RIM_Y + 52} '
            f'C{-20} {RIM_Y + 62} {-8} {RIM_Y + 62} {-8} {RIM_Y + 50} C{-8} {RIM_Y + 34} {10} {RIM_Y + 30} '
            f'{10} {RIM_Y + 20} C{14} {RIM_Y + 30} {24} {RIM_Y + 34} {24} {RIM_Y + 6} Z')
    return (f'<path d="{body}" fill="#B8C4CC" stroke="{OUTLINE}" stroke-width="7" stroke-linejoin="round"/>'
            f'<path d="M{-RIM_W + 12} {RIM_Y + 22} L{-BOTTOM_W + 8} {BOTTOM_Y - 14}" stroke="#E4ECF1" stroke-width="9" '
            f'stroke-linecap="round" fill="none"/>'
            f'<path d="{drip}" fill="{PAINT}" stroke="{OUTLINE}" stroke-width="5" stroke-linejoin="round"/>'
            f'{rim} fill="{PAINT}" stroke="{OUTLINE}" stroke-width="7"/>'
            f'<ellipse cx="-8" cy="{RIM_Y - 3}" rx="{RIM_W * 0.55:.0f}" ry="5" fill="{PAINT_LIGHT}"/>')


BUCKET = bucket_local()


def grip_point(p):
    return p.wing_fn("wing-far")(*B.WING_TIP)


def bucket_frame(p):
    """Grip, rim centre and scale of the bucket: as it tips, the rim swings up and forward under the grip."""
    c = p.c
    gx, gy = grip_point(p)
    s = (0.35 + 0.65 * c.bucket) * SIZE
    f = smooth(c.swing / TIP)
    return (gx, gy), (gx + 55 * f, gy + RIM_Y * s - 40 * f), s


def bucket(p, c):
    if c.bucket <= 0.01:
        return ""
    (gx, gy), (rx, ry), s = bucket_frame(p)
    op = min(1.0, c.bucket * 1.5)
    a = math.radians(c.swing)
    ears = []
    for side in (-1, 1):
        lx, ly = side * (RIM_W - 4) * s, -2 * s
        ears.append((rx + lx * math.cos(a) - ly * math.sin(a), ry + lx * math.sin(a) + ly * math.cos(a)))
    (x0, y0), (x1, y1) = ears
    cx, cy = 2 * gx - (x0 + x1) / 2, 2 * gy - (y0 + y1) / 2
    bail = f'M{x0:.1f} {y0:.1f} Q{cx:.1f} {cy:.1f} {x1:.1f} {y1:.1f}'
    return (f'<g opacity="{op:.2f}">'
            f'<g transform="translate({rx:.1f} {ry:.1f}) rotate({c.swing:.2f}) scale({s:.3f}) translate(0 {-RIM_Y})">'
            f'{BUCKET}</g>'
            f'<path d="{bail}" fill="none" stroke="{OUTLINE}" stroke-width="{16 * s:.1f}" stroke-linecap="round"/>'
            f'<path d="{bail}" fill="none" stroke="#9AA7B0" stroke-width="{7 * s:.1f}" stroke-linecap="round"/></g>')


def mouth(t):
    """The bucket's rim centre in the scene at time t."""
    return bucket_frame(pose(t))[1]


# ---- the target's door (the game's igloo art, for the preview's background only) ----------------------
# The igloo sprites are 300 px/unit, the penguin canvas 1250 px/unit. The penguin stands in front of the
# igloo, left of its door, its feet pivot (canvas 512, 1008) at IGLOO_FEET in Igloo.png px.
PROPS = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../../Assets/Sprites/Props"))
K = 1250 / 300
IGLOO_FEET = (540.0, 1075.0)
IGLOO_PIVOT = (0.5095694 * 1254, (1 - 0.16507177) * 1254)       # Igloo.png pivot, px from the top left
DOOR_HINGE = (0.775521 * 1254, (1 - 0.231698) * 1254)         # GameLayout.IglooDoorHinge (texture fraction, y up)
DOOR_PIVOT = (0.9696435 * 214, (1 - 0.1298808) * 343)          # IglooDoorFront.png pivot (the hinge)
VIEW = (40, -700, 2360, 1850)


def to_canvas(ix, iy):
    return 512 + (ix - IGLOO_FEET[0]) * K, 1008 + (iy - IGLOO_FEET[1]) * K


def to_igloo(x, y):
    return IGLOO_FEET[0] + (x - 512) / K, IGLOO_FEET[1] + (y - 1008) / K


DOOR_LEFT = DOOR_HINGE[0] - DOOR_PIVOT[0]
DOOR_TOP = DOOR_HINGE[1] - DOOR_PIVOT[1]
HIT = to_canvas(DOOR_LEFT + 107, DOOR_TOP + 225)                # the paint hits the door's lower middle
DOOR_BOTTOM = to_canvas(0, DOOR_TOP + 330)[1]                   # drips stop above the door's bottom edge


def background(size):
    """Snow, the igloo and its closed door around the view, fitted to `size` px wide."""
    igloo = Image.open(os.path.join(PROPS, "Igloo.png")).convert("RGBA")
    door = Image.open(os.path.join(PROPS, "IglooDoorFront.png")).convert("RGBA")
    igloo.alpha_composite(door, (round(DOOR_LEFT), round(DOOR_TOP)))
    x, y, w, h = VIEW
    (ix0, iy0), (ix1, iy1) = to_igloo(x, y), to_igloo(x + w, y + h)
    out_h = round(size * h / w)
    crop = igloo.resize((size, out_h), Image.LANCZOS, box=(ix0, iy0, ix1, iy1))
    bg = Image.new("RGBA", (size, out_h), (238, 246, 251, 255))
    bg.alpha_composite(crop)
    return bg


def svg(inner):
    """Transparent frame; main() lays it over the background."""
    x, y, w, h = VIEW
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="{x} {y} {w} {h}">'
            f'<g stroke="#111111" stroke-width="7" stroke-linejoin="round" stroke-linecap="round">{inner}</g></svg>')


def splat_shape(cx, cy, r, squash, seed):
    pts = []
    for k in range(28):
        f = 2 * math.pi * k / 28
        rr = r * (1 + 0.16 * math.sin(5 * f + seed) + 0.09 * math.sin(9 * f + 2 * seed))
        pts.append((cx + rr * math.cos(f) * squash, cy + rr * math.sin(f)))
    d = f"M{(pts[0][0] + pts[-1][0]) / 2:.1f} {(pts[0][1] + pts[-1][1]) / 2:.1f} "
    for a, b in zip(pts, pts[1:] + pts[:1]):
        mx, my = (a[0] + b[0]) / 2, (a[1] + b[1]) / 2
        d += f"Q{a[0]:.1f} {a[1]:.1f} {mx:.1f} {my:.1f} "
    return d + "Z"


SPLAT_R = 150
SQUASH = 0.9                   # the door faces the camera, turned a little
DRIPS = [(-0.55, 0.0, 190, 15), (-0.1, 0.15, 290, 19), (0.3, 0.05, 150, 13), (0.62, 0.3, 230, 14)]   # x, delay, length, width
FLECKS = [(-120, -60), (-40, -140), (60, -110), (140, -40), (-170, 20)]   # px/s*0.01 outward bounce


def paint(t):
    parts = []
    hx, hy = HIT
    if RELEASE <= t < LAND:
        u = (t - RELEASE) / FLIGHT
        mx, my = mouth(RELEASE)
        x = mx + (hx - mx) * u
        y = my + (hy - my) * u - 170 * 4 * u * (1 - u)
        vx = hx - mx
        vy = (hy - my) - 170 * 4 * (1 - 2 * u)
        ang = math.degrees(math.atan2(vy, vx))
        stretch = 1 + 0.6 * math.sin(math.pi * u)
        parts.append(f'<g transform="translate({x:.1f} {y:.1f}) rotate({ang:.1f})">'
                     f'<ellipse cx="0" cy="0" rx="{46 * stretch:.1f}" ry="{32 / stretch ** 0.5:.1f}" fill="{PAINT}" '
                     f'stroke="{OUTLINE}" stroke-width="7"/>'
                     f'<circle cx="{-62 * stretch:.1f}" cy="6" r="12" fill="{PAINT}" stroke="{OUTLINE}" stroke-width="5"/>'
                     f'<circle cx="{-92 * stretch:.1f}" cy="-4" r="8" fill="{PAINT}" stroke="{OUTLINE}" stroke-width="4"/>'
                     f'<ellipse cx="10" cy="-10" rx="13" ry="6" fill="{PAINT_LIGHT}"/></g>')
    if t >= LAND:
        fade = 1 - smooth((t - FADE) / 0.45)
        if fade > 0.01:
            grow = 1.12 * smooth((t - LAND) / 0.12) - 0.12 * smooth((t - LAND - 0.12) / 0.2)
            r = SPLAT_R * grow
            g = [f'<g opacity="{fade:.2f}">']
            # drips run down the door from the splat's lower edge, slowing
            for dx, delay, length, w in DRIPS:
                k = smooth((t - LAND - 0.15 - delay) / 1.4) ** 0.7
                if k <= 0:
                    continue
                x0 = hx + dx * SPLAT_R * SQUASH
                top = hy + SPLAT_R * 0.55
                bottom = min(top + length * k, DOOR_BOTTOM - 20)
                g.append(f'<path d="M{x0 - w:.1f} {top:.1f} L{x0 - w * 0.8:.1f} {bottom:.1f} '
                         f'C{x0 - w * 0.8:.1f} {bottom + w * 1.6:.1f} {x0 + w * 0.8:.1f} {bottom + w * 1.6:.1f} '
                         f'{x0 + w * 0.8:.1f} {bottom:.1f} L{x0 + w:.1f} {top:.1f} Z" fill="{PAINT}" stroke="{OUTLINE}" '
                         f'stroke-width="6"/>')
            g.append(f'<path d="{splat_shape(hx, hy, r, SQUASH, 1.3)}" fill="{PAINT}" stroke="{OUTLINE}" stroke-width="7"/>')
            g.append(f'<path d="{splat_shape(hx + 10, hy + 12, r * 0.5, SQUASH, 2.1)}" fill="{PAINT_DARK}" opacity="0.3" '
                     f'stroke="none"/>')
            g.append(f'<ellipse cx="{hx - r * 0.35:.1f}" cy="{hy - r * 0.4:.1f}" rx="{r * 0.22:.1f}" ry="{r * 0.12:.1f}" '
                     f'fill="{PAINT_LIGHT}" stroke="none" transform="rotate(-30 {hx - r * 0.35:.1f} {hy - r * 0.4:.1f})"/>')
            for k, (dx, dy) in enumerate(((-1.25, -0.6, ), (1.2, -0.75), (1.35, 0.35), (-1.3, 0.55), (0.2, -1.3))):
                rr = (16 if k % 2 else 11) * min(1.0, grow)
                g.append(f'<circle cx="{hx + dx * SPLAT_R * SQUASH:.1f}" cy="{hy + dy * SPLAT_R:.1f}" r="{rr:.1f}" '
                         f'fill="{PAINT}" stroke="{OUTLINE}" stroke-width="4"/>')
            g.append('</g>')
            parts.append("".join(g))
        # flecks bounce off the door and fall
        v = t - LAND
        if 0 <= v <= 0.5:
            for fx, fy in FLECKS:
                x = hx + fx * 2.2 * v
                y = hy + fy * 2.2 * v + 0.5 * 5000 * v * v
                parts.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="{9 - 8 * v:.1f}" fill="{PAINT}" stroke="{OUTLINE}" '
                             f'stroke-width="3.5" opacity="{1 - smooth((v - 0.3) / 0.2):.2f}"/>')
    return "".join(parts)


def scene(p, cloth, uid, t):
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
    parts.append(S.brows(p, c))
    parts.append(B.beak(p, c, uid))
    parts.append(R.deform_group(cloth["sleeve-far"], far))
    parts.append(R.deform_group(cloth["sweater"], I.skinned(p)))
    parts.append(I.clip(f"nw{uid}", R.deform_d(outfit.near_wing_clip(), near), R.deform_group(R.PART["wing-near"], near)))
    parts.append(R.deform_group(cloth["sleeve-near"], near))
    parts.append(R.deform_group(cloth["collar"], p.body))
    parts.append(R.deform_group(cloth["hat"], p.body))
    parts.append(paint(t))
    parts.append(bucket(p, c))                      # in front of the body
    parts.append(C.grip(p, _Grip(c), cloth, uid))   # the flipper's tip over the bail
    shadow = '<ellipse cx="540" cy="1003" rx="235" ry="19" fill="#7FA4B8" opacity="0.45" stroke="none"/>'
    return shadow + "\n".join(parts)


class _Grip:
    """cleaner.grip checks c.broom; map the bucket's visibility onto it."""
    def __init__(self, c):
        self.broom = c.bucket


def main():
    work = sys.argv[1]
    color = sys.argv[2] if len(sys.argv) > 2 else "#8E24AA"
    global PAINT, PAINT_DARK, PAINT_LIGHT, BUCKET
    PAINT, PAINT_DARK, PAINT_LIGHT = PAINTS[sys.argv[3] if len(sys.argv) > 3 else "yellow"]
    BUCKET = bucket_local()
    cloth = outfit.parts(color)
    C.render_over(work, "framer", LENGTH, lambda t, k: svg(scene(pose(t), cloth, f"b{k}", t)), background(900))


if __name__ == "__main__":
    main()

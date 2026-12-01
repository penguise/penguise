"""Detective (Dedektif: sees two roles for the target, one of them true) action preview on the idle rig
(idle.IdlePose): one clip, not in the game yet.

  detective  2 breaths, starts and ends at rest: standing below the watched igloo's window (the window is
             higher than a penguin), brows knit, it crouches and hops up so its face reaches the window,
             peers in for a moment and drops back; a second, longer look; then a magnifying glass pops into
             its far flipper (the one in front), it bends its head over the glass, "hmm" (a small nod),
             and the glass goes away

Rig limit: the flipper never lifts the glass to the eye (it stays out ~14 deg), so the glass is held low and
the head bends to it; in the air the flippers go out at most ~22 deg and the feet dangle, toes down. The
igloo (Igloo.png at 300 px/unit) is only the preview's background: the frames themselves are transparent.

usage: python -I detective.py <work> [color]
Writes <work>/frames/*.svg|png, detective.gif and detective_sheet.png.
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
LENGTH = 2 * I.BREATH


def smooth(x): return R.smootherstep(R.clamp01(x))


class Channels(S.Channels):
    def __init__(self):
        super().__init__()
        self.glass = 0.0       # 0 hidden, 1 shown (pop in/out)
        self.aim = 0.0         # 0 glass held up beside the body, 1 tipped down over the ground
        self.scan = 0.0        # extra handle turn, deg
        self.hop = 0.0         # px the whole penguin is up (feet included)


# ---- clip --------------------------------------------------------------------------------------------
# Where the feet stand in Igloo.png px (in front of the dome, below the window; GameLayout's window stand)
# and how high the whole penguin goes at the top of a hop (canvas px): its eyes reach the window's glass.
STAND = (272.0, 975.0)
APEX = 370.0
# hops: (crouch start, take-off, top reached, leave the top, landing)
HOPS = [(0.3, 0.45, 0.71, 0.95, 1.17), (1.4, 1.55, 1.81, 2.3, 2.52)]
SHOW, HMM, HIDE = 2.85, 3.45, 4.2          # s: the glass pops in, the nod, the glass goes


def hop_height(t):
    """(lift 0..1, crouch 0..1, landing squash 0..1) at t."""
    for c0, up, top, down, land in HOPS:
        if c0 <= t < up:
            return 0.0, smooth((t - c0) / (up - c0)), 0.0
        if up <= t < top:
            u = (t - up) / (top - up)
            return 1 - (1 - u) ** 2, 1 - smooth(u / 0.4), 0.0
        if top <= t < down:
            return 1.0 - 0.03 * math.sin(math.pi * (t - top) / (down - top)), 0.0, 0.0
        if down <= t < land:
            u = (t - down) / (land - down)
            return 1 - u * u, 0.0, 0.0
        if land <= t < land + 0.2:
            return 0.0, 0.0, math.sin(math.pi * (t - land) / 0.2)
    return 0.0, 0.0, 0.0


def detective(t):
    c = Channels()
    I.breathe(t, c)
    lift, crouch, squash = hop_height(t)
    c.hop = APEX * lift
    c.root_y += 26 * crouch + 22 * squash
    c.stretch += -0.06 * (crouch + squash) + 0.07 * lift * (1 - lift) * 4 * (1 if crouch == 0 else 0)
    c.wing += 22 * smooth(lift / 0.5)
    dangle = 30 * smooth(lift / 0.6)
    for name in c.feet:
        c.feet[name] = (0.0, 0.0, dangle)
    peek = smooth((lift - 0.85) / 0.15)
    frown = smooth((t - 0.1) / 0.3) * (1 - smooth((t - HIDE - 0.1) / 0.4))
    c.brows = frown
    c.squint = 0.2 * frown + 0.25 * peek
    c.look = frown
    c.lean += 4 * peek
    c.head_dx += 10 * peek
    c.nod += -3 * peek
    # the glass: held low beside the body, the head bent over it
    c.glass = smooth((t - SHOW) / 0.18) * (1 - smooth((t - HIDE) / 0.18))
    c.far = 14 * smooth((t - SHOW + 0.05) / 0.25) * (1 - smooth((t - HIDE + 0.05) / 0.3))
    study = smooth((t - SHOW - 0.1) / 0.35) * (1 - smooth((t - HIDE + 0.15) / 0.4))
    c.nod += 12 * study + 5 * I.bump(t, HMM, HMM + 0.4)
    c.lean += 5 * study
    c.head_dx += 8 * study
    c.blink = max(I.blink_at(t, 1.3), I.blink_at(t, HMM + 0.55))
    return c


def pose(t):
    h = 1 / 240
    return B.Pose(detective(t), (detective(t + h).wing - detective(t - h).wing) / (2 * h))


# ---- drawing -----------------------------------------------------------------------------------------
LENS_R = 84
HANDLE = 105                   # handle length from the grip to the rim, px (fixed)
AIM_UP, AIM_DOWN = -62, 40     # handle angle, deg from horizontal (+ down): held up, tipped down


# knitted brows (inner ends low); the far one kept inside the head's outline
BROWS = [((560, 214), (626, 236)), ((668, 228), (706, 210))]


def brows(p, c):
    if c.brows <= 0.02:
        return ""
    out = []
    for a, b in BROWS:
        (x0, y0), (x1, y1) = p.body(*a), p.body(*b)
        out.append(f'<path d="M{x0:.1f} {y0:.1f} L{x1:.1f} {y1:.1f}" fill="none" stroke="#1C0F0F" '
                   f'stroke-width="13" opacity="{c.brows:.2f}"/>')
    return "".join(out)


def glass(p, c, uid):
    """A magnifying glass gripped at the far flipper's tip: wooden handle to a pale lens."""
    if c.glass <= 0.01:
        return ""
    gx, gy = p.wing_fn("wing-far")(*B.WING_TIP)
    a = math.radians(AIM_UP + (AIM_DOWN - AIM_UP) * c.aim + c.scan)
    ux, uy = math.cos(a), math.sin(a)
    r = LENS_R * (0.4 + 0.6 * c.glass)
    lx, ly = gx + ux * (HANDLE + r), gy + uy * (HANDLE + r)
    hx0, hy0 = gx - ux * 30, gy - uy * 30           # the handle's end pokes out below the grip
    hx1, hy1 = lx - ux * r, ly - uy * r
    op = min(1.0, c.glass * 1.5)
    return (f'<g opacity="{op:.2f}">'
           
            f'<path d="M{hx0:.1f} {hy0:.1f} L{hx1:.1f} {hy1:.1f}" stroke="#111111" stroke-width="28" fill="none"/>'
            f'<path d="M{hx0:.1f} {hy0:.1f} L{hx1:.1f} {hy1:.1f}" stroke="#8B5A2B" stroke-width="14" fill="none"/>'
            f'<circle cx="{lx:.1f}" cy="{ly:.1f}" r="{r:.1f}" fill="#D6F0FF" fill-opacity="0.22" '
            f'stroke="#111111" stroke-width="22"/>'
            f'<circle cx="{lx:.1f}" cy="{ly:.1f}" r="{r:.1f}" fill="none" stroke="#9AA7B0" stroke-width="10"/>'
            f'<path d="M{lx - r * 0.55:.1f} {ly - r * 0.15:.1f} A{r * 0.6:.1f} {r * 0.6:.1f} 0 0 1 '
            f'{lx - r * 0.1:.1f} {ly - r * 0.58:.1f}" stroke="#FFFFFF" stroke-width="9" fill="none"/></g>')


def scene(p, cloth, uid):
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
    parts.append(brows(p, c))
    parts.append(B.beak(p, c, uid))
    parts.append(R.deform_group(cloth["sleeve-far"], far))
    parts.append(R.deform_group(cloth["sweater"], I.skinned(p)))
    parts.append(I.clip(f"nw{uid}", R.deform_d(outfit.near_wing_clip(), near), R.deform_group(R.PART["wing-near"], near)))
    parts.append(R.deform_group(cloth["sleeve-near"], near))
    parts.append(R.deform_group(cloth["collar"], p.body))
    parts.append(R.deform_group(cloth["hat"], p.body))
    parts.append(glass(p, c, uid))                # in front: held out before the body
    k = c.hop / APEX
    shadow = (f'<ellipse cx="540" cy="1003" rx="{235 - 90 * k:.1f}" ry="{19 - 7 * k:.1f}" fill="#7FA4B8" '
              f'opacity="0.45" stroke="none"/>')
    return shadow + f'<g transform="translate(0 {-c.hop:.1f})">' + "\n".join(parts) + '</g>'


# ---- preview background: the watched igloo -------------------------------------------------------------
PROPS = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../../Assets/Sprites/Props"))
K = 1250 / 300
VIEW = (-500, -800, 1900, 1950)


def svg(inner):
    x, y, w, h = VIEW
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="{x} {y} {w} {h}">'
            f'<g stroke="#111111" stroke-width="7" stroke-linejoin="round" stroke-linecap="round">{inner}</g></svg>')


def background(size):
    x, y, w, h = VIEW
    x0, y0 = STAND[0] + (x - 512) / K, STAND[1] + (y - 1008) / K
    igloo = Image.open(os.path.join(PROPS, "Igloo.png")).convert("RGBA")
    out_h = round(size * h / w)
    crop = igloo.resize((size, out_h), Image.LANCZOS, box=(x0, y0, x0 + w / K, y0 + h / K))
    bg = Image.new("RGBA", (size, out_h), (238, 246, 251, 255))
    bg.alpha_composite(crop)
    return bg


def main():
    work = sys.argv[1]
    color = sys.argv[2] if len(sys.argv) > 2 else "#FB8C00"
    out = os.path.join(work, "frames")
    os.makedirs(out, exist_ok=True)
    for f in os.listdir(out):
        os.remove(os.path.join(out, f))
    cloth = outfit.parts(color)
    n = round(LENGTH * FPS)
    paths = []
    for k in range(n):
        path = os.path.join(out, f"detective_{k:03d}.svg")
        open(path, "w").write(svg(scene(pose(k / FPS), cloth, f"d{k}")))
        paths.append(path)
    bg = background(600)
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(lambda s: subprocess.run(["magick", "-background", "none", s, "-resize", f"{bg.width}x",
                                                s[:-4] + "_fg.png"], check=True), paths))
    ims = []
    for path in paths:
        im = bg.copy()
        im.alpha_composite(Image.open(path[:-4] + "_fg.png").convert("RGBA").resize(bg.size, Image.LANCZOS))
        ims.append(im.convert("RGB"))
    frames = ims * 2
    frames[0].save(os.path.join(work, "detective.gif"), save_all=True, append_images=frames[1:],
                   duration=int(1000 / FPS), loop=0)
    ks = [round(i * n / 16) for i in range(16)]
    tw, th = bg.width // 2, bg.height // 2
    sheet = Image.new("RGB", (tw * 8, th * 2), "white")
    d = ImageDraw.Draw(sheet)
    for i, k in enumerate(ks):
        x, y = (i % 8) * tw, (i // 8) * th
        sheet.paste(ims[k].resize((tw, th)), (x, y))
        d.text((x + 3, y + 3), f"{k / FPS:.2f}s", fill=(0, 0, 0))
    sheet.save(os.path.join(work, "detective_sheet.png"))
    print(n, "frames at", FPS, "fps")


if __name__ == "__main__":
    main()

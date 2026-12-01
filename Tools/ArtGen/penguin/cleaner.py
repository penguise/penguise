"""Cleaner action preview on the idle rig (idle.IdlePose): one clip, not in the game yet.

  cleaner  2 breaths, starts and ends at rest (loops): a straw broom pops into its far flipper (the one
           in front), brows knit; it leans over the broom and sweeps the snow in front of it with four
           brisk strokes, the bristles bending against each stroke and kicking up snow puffs, then it
           straightens up, gives a satisfied nod and the broom goes away

Rig limit: the far flipper stays within ~22 deg out; the handle slides through the grip, so the bristles
stay on the ground while the flipper swings.

usage: python -I cleaner.py <work> [color]
Writes <work>/frames/*.svg|png, cleaner.gif and cleaner_sheet.png.
"""
import math, os, re, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import outfit
import run as R
import idle as I
import watchman as B
import lookout as S
import detective as D
from PIL import Image, ImageDraw

FPS = 20
LENGTH = 2 * I.BREATH


def smooth(x): return R.smootherstep(R.clamp01(x))


class Channels(S.Channels):
    def __init__(self):
        super().__init__()
        self.broom = 0.0       # 0 hidden, 1 shown (pop in/out)
        self.reach = 0.0       # bristle point, px forward of its rest spot
        self.drag = 0.0        # bristle bend, px (against the stroke)


# ---- clip --------------------------------------------------------------------------------------------
SHOW, LEAN, SWEEP, STROKES, UP, HIDE = 0.3, 0.55, 1.0, 4, 3.75, 4.3   # s
STROKE = 0.62                  # s per stroke (out or back)
SWEEP_END = SWEEP + STROKES * STROKE
REACH = 80                     # px, bristles travel +-REACH


def stroke_phase(t):
    """-1..1 bristle position over the strokes, eased in and out (cosine strokes)."""
    if t <= SWEEP or t >= SWEEP_END:
        return 0.0
    u = (t - SWEEP) / STROKE
    return -math.sin(math.pi * u) * I.envelope(t, SWEEP, SWEEP_END, 0.25)


def cleaner(t):
    c = Channels()
    I.breathe(t, c)
    c.broom = smooth((t - SHOW) / 0.18) * (1 - smooth((t - HIDE) / 0.18))
    frown = smooth((t - SHOW) / 0.3) * (1 - smooth((t - UP) / 0.35))
    c.brows = frown
    c.squint = 0.25 * frown
    bend = smooth((t - LEAN) / 0.45) * (1 - smooth((t - UP) / 0.5))
    c.lean += 9 * bend
    c.nod += 10 * bend
    c.root_y += 6 * bend
    c.look = 0.7 * bend
    s = stroke_phase(t)
    h = 1 / 240
    v = (stroke_phase(t + h) - stroke_phase(t - h)) / (2 * h)      # per second
    c.reach = REACH * s
    c.drag = -max(-1.0, min(1.0, v / 6.0)) * 26
    # the far flipper and the body follow the broom
    c.far = 12 * smooth((t - SHOW) / 0.3) * (1 - smooth((t - HIDE + 0.1) / 0.3)) + 7 * s
    c.lean += 3.0 * s
    c.head_dx += 8 * s
    # satisfied nod once the snow is swept
    nod = I.bump(t, UP + 0.05, UP + 0.45)
    c.nod += 6 * nod
    c.blink = max(I.blink_at(t, 0.1), I.blink_at(t, UP + 0.55))
    return c


def pose(t):
    h = 1 / 240
    return B.Pose(cleaner(t), (cleaner(t + h).wing - cleaner(t - h).wing) / (2 * h))


# ---- drawing -----------------------------------------------------------------------------------------
GROUND = 996
BRISTLE_X = 1020               # bristle point at rest, x
HEAD_LEN = 120                 # binding to bristle tips, px
HANDLE = 380                   # binding to the handle's top, px (fixed; it slides through the grip)
BIND_W, TIP_W = 34, 82         # half widths of the bristle head
OUTLINE = "#111111"


def broom(p, c):
    """A straw broom: handle through the far flipper's grip, bristles splayed on the snow."""
    if c.broom <= 0.01:
        return ""
    gx, gy = p.wing_fn("wing-far")(*B.WING_TIP)
    bx = BRISTLE_X + c.reach
    ux, uy = gx - bx, gy - GROUND
    n = math.hypot(ux, uy)
    ux, uy = ux / n, uy / n                         # up the handle
    kx, ky = bx + ux * HEAD_LEN, GROUND + uy * HEAD_LEN   # binding
    tx, ty = kx + ux * HANDLE, ky + uy * HANDLE     # handle top
    px, py = -uy, ux                                # across the handle
    d = c.drag
    # bristle head: binding edge across the handle, tips flat on the ground and dragged
    b0 = (kx - px * BIND_W, ky - py * BIND_W)
    b1 = (kx + px * BIND_W, ky + py * BIND_W)
    t0 = (bx - TIP_W + d, GROUND)
    t1 = (bx + TIP_W + d, GROUND)
    mx, my = (kx + bx + d) / 2 + d * 0.3, (ky + GROUND) / 2
    head = (f'M{b0[0]:.1f} {b0[1]:.1f} C{b0[0] - 18:.1f} {my:.1f} {t0[0] + 6:.1f} {GROUND - 30:.1f} {t0[0]:.1f} {t0[1]:.1f} '
            f'L{t1[0]:.1f} {t1[1]:.1f} C{t1[0] - 6:.1f} {GROUND - 30:.1f} {b1[0] + 18:.1f} {my:.1f} {b1[0]:.1f} {b1[1]:.1f} Z')
    straws = []
    for k in range(1, 6):
        f = k / 6
        sx0 = b0[0] + (b1[0] - b0[0]) * f
        sy0 = b0[1] + (b1[1] - b0[1]) * f
        ex = t0[0] + (t1[0] - t0[0]) * f
        cx = (sx0 + ex) / 2 + d * 0.25
        straws.append(f'M{sx0:.1f} {sy0 + 14:.1f} C{cx:.1f} {my:.1f} {ex:.1f} {GROUND - 30:.1f} {ex:.1f} {GROUND - 4:.1f}')
    band0 = (kx + ux * 4 - px * (BIND_W + 4), ky + uy * 4 - py * (BIND_W + 4))
    band1 = (kx + ux * 4 + px * (BIND_W + 4), ky + uy * 4 + py * (BIND_W + 4))
    band2 = (kx - ux * 22 + px * (BIND_W + 8), ky - uy * 22 + py * (BIND_W + 8))
    band3 = (kx - ux * 22 - px * (BIND_W + 8), ky - uy * 22 - py * (BIND_W + 8))
    band = " ".join(f"{a:.1f} {b:.1f}" for a, b in (band0, band1, band2, band3))
    s = 0.35 + 0.65 * c.broom
    op = min(1.0, c.broom * 1.5)
    return (f'<g opacity="{op:.2f}" transform="translate({gx:.1f} {gy:.1f}) scale({s:.3f}) translate({-gx:.1f} {-gy:.1f})">'
            f'<path d="M{kx:.1f} {ky:.1f} L{tx:.1f} {ty:.1f}" stroke="{OUTLINE}" stroke-width="30" stroke-linecap="round" fill="none"/>'
            f'<path d="M{kx:.1f} {ky:.1f} L{tx:.1f} {ty:.1f}" stroke="#A86B32" stroke-width="16" stroke-linecap="round" fill="none"/>'
            f'<path d="{head}" fill="#E9B949" stroke="{OUTLINE}" stroke-width="7" stroke-linejoin="round"/>'
            f'<path d="{" ".join(straws)}" fill="none" stroke="#B8862A" stroke-width="5" stroke-linecap="round"/>'
            f'<path d="M{band}Z" fill="#C0392B" stroke="{OUTLINE}" stroke-width="7" stroke-linejoin="round"/></g>')


def silhouette(group):
    """A part's shapes filled and stroked black, for a mask."""
    group = re.sub(r'fill="(?!none)[^"]*"', 'fill="#000000"', group)
    return re.sub(r'stroke="(?!none)[^"]*"', 'stroke="#000000"', group)


def grip(p, c, cloth, uid):
    """The far flipper (and its sleeve) redrawn over the handle wherever the body does not hide it, so the
    flipper's tip wraps the handle."""
    if c.broom <= 0.01:
        return ""
    far = p.wing_fn("wing-far")
    hide = (silhouette(R.deform_group(R.PART["body"], p.body))
            + silhouette(R.deform_group(cloth["sweater"], I.skinned(p))))
    return (f'<mask id="gm{uid}" maskUnits="userSpaceOnUse" x="-60" y="-190" width="1340" height="1340">'
            f'<rect x="-60" y="-190" width="1340" height="1340" fill="#FFFFFF"/>{hide}</mask>'
            f'<g mask="url(#gm{uid})">'
            + I.clip(f"gw{uid}", R.deform_d(outfit.far_wing_clip(), far), R.deform_group(R.PART["wing-far"], far))
            + R.deform_group(cloth["sleeve-far"], far) + '</g>')


# snow puffs kicked up at the end of each stroke, flying the way the bristles went
PUFF_LIFE = 0.55


def puff_sources():
    out = []
    for k in range(STROKES):
        t0 = SWEEP + (k + 0.55) * STROKE
        direction = -1 if k % 2 == 0 else 1         # stroke k ends at -REACH (even) or +REACH (odd)
        amp = 1.0 if 0 < k < STROKES - 1 else 0.7
        out.append((t0, direction, amp, k))
    return out


PUFFS = puff_sources()


def puffs(t):
    parts = []
    for t0, direction, amp, k in PUFFS:
        u = (t - t0) / PUFF_LIFE
        if not 0 <= u <= 1:
            continue
        x0 = BRISTLE_X + direction * (REACH + TIP_W * 0.9)
        for j in range(3):
            spread = (j - 1) * 0.6
            dist = (60 + 45 * j) * smooth(u * 1.3) * amp * (0.55 if direction > 0 else 1.0)
            x = x0 + direction * dist
            y = GROUND - 14 - (40 + 30 * j + 20 * spread) * math.sin(math.pi * min(1, u * 1.1)) * 0.8 * amp - 25 * u
            r = (20 + 11 * j) * (0.5 + 0.7 * u) * amp
            op = 0.95 * (1 - smooth((u - 0.45) / 0.55))
            parts.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="{r:.1f}" fill="#FFFFFF" stroke="#6F9DB8" '
                         f'stroke-width="6" opacity="{op:.2f}"/>')
        # a few flecks
        for j in range(4):
            a = math.radians(-40 - 25 * j) if direction > 0 else math.radians(-140 + 25 * j)
            dist = (90 + 25 * j) * u * amp * (0.5 if direction > 0 else 1.0)
            x = x0 + math.cos(a) * dist
            y = GROUND - 10 + math.sin(a) * dist + 160 * u * u
            op = 1 - smooth((u - 0.5) / 0.5)
            parts.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="9" fill="#FFFFFF" stroke="#6F9DB8" stroke-width="4" '
                         f'opacity="{op:.2f}"/>')
    return "".join(parts)


def scene(p, cloth, uid, t):
    c = p.c
    parts = []
    for name in ("foot-back", "foot-front"):
        dx, dy, toe = c.feet[name]
        ax, ay = R.ANKLE[name]
        parts.append(f'<g transform="translate({dx:.2f} {dy:.2f}) rotate({toe:.2f} {ax} {ay})">{R.PART[name]}</g>')
    far, near = p.wing_fn("wing-far"), p.wing_fn("wing-near")
    parts.append(broom(p, c))                       # behind the far flipper and the body: only the grip shows it
    parts.append(I.clip(f"fw{uid}", R.deform_d(outfit.far_wing_clip(), far), R.deform_group(R.PART["wing-far"], far)))
    parts.append(R.deform_group(R.PART["body"], p.body))
    parts.append(R.deform_group(R.PART["belly"], p.body))
    parts.append(R.deform_group(R.PART["wing-near"], near))
    parts.append(S.eyes(p, c, uid))
    parts.append(D.brows(p, c))
    parts.append(B.beak(p, c, uid))
    parts.append(R.deform_group(cloth["sleeve-far"], far))
    parts.append(R.deform_group(cloth["sweater"], I.skinned(p)))
    parts.append(I.clip(f"nw{uid}", R.deform_d(outfit.near_wing_clip(), near), R.deform_group(R.PART["wing-near"], near)))
    parts.append(R.deform_group(cloth["sleeve-near"], near))
    parts.append(R.deform_group(cloth["collar"], p.body))
    parts.append(R.deform_group(cloth["hat"], p.body))
    parts.append(puffs(t))
    shadow = '<ellipse cx="540" cy="1003" rx="235" ry="19" fill="#7FA4B8" opacity="0.45" stroke="none"/>'
    return shadow + "\n".join(parts)


def save_gif(path, frames, fps):
    """A GIF with one palette built from all frames: per-frame palettes taken from the first frame drop
    colours that only show up later (a red that appears mid-clip came out brown)."""
    step = max(1, len(frames) // 24)
    sample = frames[::step]
    w, h = sample[0].size
    strip = Image.new("RGB", (w, h * len(sample)))
    for i, f in enumerate(sample):
        strip.paste(f, (0, i * h))
    pal = strip.quantize(colors=255, method=Image.Quantize.MEDIANCUT)
    out = [f.quantize(palette=pal, dither=Image.Dither.NONE) for f in frames]
    out[0].save(path, save_all=True, append_images=out[1:], duration=int(1000 / fps), loop=0, optimize=False)


def render(work, name, length, frame_svg, fps=FPS, size=512, repeat=2):
    """Shared preview writer: frames, a looping GIF and a 16-frame contact sheet."""
    out = os.path.join(work, "frames")
    os.makedirs(out, exist_ok=True)
    for f in os.listdir(out):
        os.remove(os.path.join(out, f))
    n = round(length * fps)
    paths = []
    for k in range(n):
        path = os.path.join(out, f"{name}_{k:03d}.svg")
        open(path, "w").write(frame_svg(k / fps, k))
        paths.append(path)
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(lambda s: subprocess.run(["magick", s, "-resize", f"{size}x{size}", s[:-4] + ".png"], check=True),
                      paths))
    ims = [Image.open(p[:-4] + ".png").convert("RGB") for p in paths]
    frames = ims * repeat
    save_gif(os.path.join(work, f"{name}.gif"), frames, fps)
    ks = [round(i * n / 16) for i in range(16)]
    tw, th = ims[0].width // 2, ims[0].height // 2
    sheet = Image.new("RGB", (tw * 8, th * 2), "white")
    d = ImageDraw.Draw(sheet)
    for i, k in enumerate(ks):
        x, y = (i % 8) * tw, (i // 8) * th
        sheet.paste(ims[k].resize((tw, th)), (x, y))
        d.text((x + 3, y + 3), f"{k / fps:.2f}s", fill=(0, 0, 0))
    sheet.save(os.path.join(work, f"{name}_sheet.png"))
    print(n, "frames at", fps, "fps")


def render_over(work, name, length, frame_svg, background, fps=FPS, repeat=2):
    """Like render, but each transparent frame is laid over `background` (a PIL RGBA image, whose width
    sets the frame size). The *_fg.png frames stay transparent, the *.png frames are composited."""
    out = os.path.join(work, "frames")
    os.makedirs(out, exist_ok=True)
    for f in os.listdir(out):
        os.remove(os.path.join(out, f))
    n = round(length * fps)
    paths = []
    for k in range(n):
        path = os.path.join(out, f"{name}_{k:03d}.svg")
        open(path, "w").write(frame_svg(k / fps, k))
        paths.append(path)
    size = background.width
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(lambda s: subprocess.run(["magick", "-background", "none", s, "-resize", f"{size}x",
                                                s[:-4] + "_fg.png"], check=True), paths))
    ims = []
    for s in paths:
        fg = Image.open(s[:-4] + "_fg.png").convert("RGBA").resize(background.size, Image.LANCZOS)
        im = background.copy()
        im.alpha_composite(fg)
        im = im.convert("RGB")
        im.save(s[:-4] + ".png")
        ims.append(im)
    frames = ims * repeat
    save_gif(os.path.join(work, f"{name}.gif"), frames, fps)
    ks = [round(i * n / 16) for i in range(16)]
    tw, th = ims[0].width // 3, ims[0].height // 3
    sheet = Image.new("RGB", (tw * 8, th * 2), "white")
    d = ImageDraw.Draw(sheet)
    for i, k in enumerate(ks):
        x, y = (i % 8) * tw, (i // 8) * th
        sheet.paste(ims[k].resize((tw, th)), (x, y))
        d.text((x + 3, y + 3), f"{k / fps:.2f}s", fill=(0, 0, 0))
    sheet.save(os.path.join(work, f"{name}_sheet.png"))
    print(n, "frames at", fps, "fps")


def main():
    work = sys.argv[1]
    color = sys.argv[2] if len(sys.argv) > 2 else "#FB8C00"
    cloth = outfit.parts(color)
    render(work, "cleaner", LENGTH, lambda t, k: B.svg(scene(pose(t), cloth, f"c{k}", t)))


if __name__ == "__main__":
    main()

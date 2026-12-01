"""Slip on the banana peel (the Trapper's trap from trapper.py): preview on the idle rig, not in the game yet.

  slip  one shot: it runs in (the game's run cycle, run.py: a visitor arrives running, and a belly
        slide always gets up and runs the last stretch to the door), its front foot lands on the peel and
        slips forward, eyes go wide, its feet fly up and it flips over backwards through the air, lands flat on its back with
        a bounce while the peel spins away, lies there dazed (spiral eyes, stars circling), then sits up,
        pushes itself up onto its feet and shakes the daze off

Reuses run.py's feet, bounce and lean for the run in, and faint.py's rigid turn about the back heel with ground contact (faint.placement), its
spiral eyes and stars. Flippers stay within the rig limit (out at most ~28 deg).

usage: python -I slip.py <work> [color]
Writes <work>/frames/*.svg|png, slip.gif and slip_sheet.png.
"""
import math, os, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import outfit
import run as R
import idle as I
import watchman as B
import faint as F
import trapper as T
from PIL import Image, ImageDraw

FPS = 20
RUN = 3.5 * R.CYCLE                # s of running before the front foot lands on the peel (a contact)
SPEED = R.SPEED                    # px/s, the run's ground speed
FLIP = 0.5                         # s from the slip to hitting the ground
DAZE = 1.3                         # s lying dazed after the landing
GETUP = 0.85                       # s sitting up, then pushing up onto its feet
SHAKE = 0.7                        # s shaking the daze off, standing
LIE = DAZE + GETUP + SHAKE
LENGTH = RUN + FLIP + LIE
X0 = -1250                         # body x offset at the start (runs in from the left)
HOP = 185                          # px the body is thrown up during the flip (more speed than a walk)
SLIDE = 380                        # px it keeps sliding forward while it flips


def smooth(x): return R.smootherstep(R.clamp01(x))


def run_x(t):
    return X0 + SPEED * min(t, RUN)


# the peel lies where the front foot's ball lands at the end of the walk
_FRONT = R.foot(0.0)
PEEL_X = R.BALL["foot-front"][0] + _FRONT[0] + run_x(RUN) - 30
PEEL_Y = 1000


def channels(t):
    """Rig channels, rigid turn (deg), slip (px), shared clock, extra lift (px, - = up)."""
    c = B.Channels()
    c.ball = {"foot-back": 0.0, "foot-front": 0.0}        # heel lift about the ball (run push-off)
    if t < RUN:
        run_channels(t, c)
        return c, 0.0, 0.0, t, 0.0
    s = t - RUN
    run_channels(RUN, c)
    lean0, wing0 = c.lean, c.wing
    c.lean, c.wing, c.root_y, c.stretch = 0.0, 0.0, 0.0, 0.0
    c.lean += lean0 * (1 - smooth(s / 0.15))               # the run's lean eases off into the slip
    c.wing += wing0 * (1 - smooth(s / 0.1))
    for name in c.ball:
        c.ball[name] *= 1 - smooth(s / 0.12)
    # the feet come in under the body (they stay on their legs) and turn toes-up as the slip throws them up;
    # getting up, they go back to standing
    land = s - FLIP
    tuck = smooth(s / 0.14) * (1 - smooth((land - DAZE - 0.45) / 0.35))
    for name, tucked in (("foot-front", (12.0, 0.0, -30.0)), ("foot-back", (-6.0, 0.0, -18.0))):
        dx, dy, toe = c.feet[name] if s < 0.2 else (0.0, 0.0, 0.0)
        if 0.0 <= s < 0.2:                    # from the walk's stride into the tuck
            k = smooth(s / 0.2)
            dx, dy, toe = dx * (1 - k), dy * (1 - k), toe * (1 - k)
        c.feet[name] = tuple(a + (b - a) * tuck for a, b in zip((dx, dy, toe), tucked))
    # surprise: eyes wide, beak open, flippers fling out, head lags
    shock = smooth(s / 0.08) * (1 - smooth((s - FLIP) / 0.06))
    c.eyes = 1 + 0.3 * shock
    c.beak = 14 * shock
    c.wing += 28 * I.bump(s, 0.0, FLIP + 0.35)
    c.nod += 10 * I.bump(s, 0.05, FLIP + 0.2)
    if land < 0:
        u = s / FLIP
        angle = -92 * u ** 1.6                       # flips back, faster and faster
        lift = -HOP * math.sin(math.pi * u) * (1 - u * 0.2)
    elif land < DAZE:
        angle = -90 + 8 * math.exp(-land * 9) * math.sin(land * 26)
        lift = -18 * math.exp(-land * 10) * abs(math.sin(land * 20))   # a small bounce on its back
        c.wing += 6 * smooth(land / 0.4)                                  # limp
        breath = math.sin(2 * math.pi * land / F.DOWN_LOOP)
        c.stretch += 0.01 * breath * (1 - smooth((land - DAZE + 0.3) / 0.3))
    else:
        g = land - DAZE
        # sits up halfway, catches its breath, then pushes up onto its feet with a little hop
        angle = I.keys(g, [(0.0, -90.0), (0.35, -48.0), (0.5, -48.0), (GETUP, 0.0)])
        lift = -30 * I.bump(g, 0.5, GETUP + 0.05)
        c.wing += 6 * (1 - smooth(g / 0.3)) + 18 * I.bump(g, 0.0, 0.65)   # flippers push on the ground
        c.nod += 8 * I.bump(g, 0.0, 0.5)
        # standing: shakes the daze off its head, blinks
        u = g - GETUP
        if u > 0:
            fade = math.exp(-u * 4)
            c.head_dx += 10 * math.sin(2 * math.pi * 6 * u) * fade
            c.lean += 1.5 * math.sin(2 * math.pi * 6 * u + 1) * fade
            c.blink = I.blink_at(u, 0.4)
        I.breathe(g, c)
    slide = SLIDE * (1 - (1 - min(1.0, s / (FLIP + 0.15))) ** 2)
    return c, angle, slide, s, lift


def run_channels(t, c):
    """The run cycle (run.py) on the idle rig: feet, bounce and squash, lean with the waddle, flippers out."""
    p = t / R.CYCLE
    for name, off in (("foot-back", 0.0), ("foot-front", 0.5)):
        dx, dy, ra, rb = R.foot((p + off) % 1)
        c.feet[name] = (dx, dy, ra)
        c.ball[name] = rb
    root_y, sy = R.root(t)
    c.root_y = root_y
    c.stretch = sy - 1
    c.lean = R.LEAN * 0.8 + 0.6 * R.roll(t)
    c.wing = R.SPREAD * 0.8 + 3 * math.sin(2 * math.pi * p)


def frame(t):
    h = 1 / 240
    wing_vel = (channels(t + h)[0].wing - channels(t - h)[0].wing) / (2 * h)
    c, angle, slide, clock, lift = channels(t)
    return F.Frame(c, angle, slide, clock, wing_vel), lift


def peel_on_ground(t):
    """The peel: lying still, then shot forward spinning in an arc once stepped on, landing further on."""
    s = t - RUN
    if s <= 0:
        return T.peel_flat(PEEL_X, PEEL_Y)
    u = min(1.0, s / 0.8)
    x = PEEL_X + 520 * (1 - (1 - u) ** 2)
    y = PEEL_Y - 230 * math.sin(math.pi * u)
    spin = 720 * (1 - (1 - u) ** 2)
    if u >= 1.0:
        x += 40 * smooth((s - 0.8) / 0.3)
    return T.peel_flat(x, y, spin)


def scene(t, cloth, uid):
    f, lift = frame(t)
    p = f.pose
    c = p.c
    tf, (hx, htop), pts = F.placement(f)
    x = run_x(t)
    tf = f'translate({x:.1f} {lift:.1f}) ' + tf
    hx += x
    htop += lift
    base = []
    for name in ("foot-back", "foot-front"):
        dx, dy, toe = c.feet[name]
        (ax, ay), (bx, by) = R.ANKLE[name], R.BALL[name]
        rb = c.ball[name]
        base.append(f'<g transform="translate({dx:.2f} {dy:.2f}) rotate({toe:.2f} {ax} {ay}) rotate({rb:.2f} {bx} {by})">'
                    f'{R.PART[name]}</g>')
    far, near = p.wing_fn("wing-far"), p.wing_fn("wing-near")
    base.append(I.clip(f"fw{uid}", R.deform_d(outfit.far_wing_clip(), far), R.deform_group(R.PART["wing-far"], far)))
    base.append(R.deform_group(R.PART["body"], p.body))
    base.append(R.deform_group(R.PART["belly"], p.body))
    base.append(R.deform_group(R.PART["wing-near"], near))
    dazed = RUN + FLIP <= t < RUN + FLIP + DAZE + 0.4
    base.append(F.spiral_eyes(p, f.clock) if dazed else B.eyes(p, c, uid))
    base.append(B.beak(p, c, uid))
    base.append(R.deform_group(cloth["sleeve-far"], far))
    base.append(R.deform_group(cloth["sweater"], I.skinned(p)))
    base.append(I.clip(f"nw{uid}", R.deform_d(outfit.near_wing_clip(), near), R.deform_group(R.PART["wing-near"], near)))
    base.append(R.deform_group(cloth["sleeve-near"], near))
    base.append(R.deform_group(cloth["collar"], p.body))
    base.append(R.deform_group(cloth["hat"], p.body))
    sx, sy = hx, htop - F.STAR_RISE
    star_back = F.stars(sx, sy, f.clock, True) if dazed else ""
    star_front = F.stars(sx, sy, f.clock, False) if dazed else ""
    # ground shadow under the body's extent, fainter and smaller while it is up in the air
    x0, x1 = min(px for px, _ in pts) + x, max(px for px, _ in pts) + x
    air = min(1.0, -lift / HOP)
    shadow = (f'<ellipse cx="{(x0 + x1) / 2:.1f}" cy="1003" rx="{(x1 - x0) / 2 * (0.9 - 0.3 * air):.1f}" '
              f'ry="19" fill="#7FA4B8" opacity="{0.45 * (1 - 0.5 * air):.2f}" stroke="none"/>')
    return (shadow + peel_on_ground(t) + star_back + f'<g transform="{tf}">{"".join(base)}</g>' + star_front)


VIEW = (-760, -330, 2600, 1500)


def svg(inner):
    x, y, w, h = VIEW
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="{x} {y} {w} {h}">'
            f'<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="#CFE6F2"/>'
            f'<rect x="{x}" y="985" width="{w}" height="{y + h - 985}" fill="#EEF6FB"/>'
            f'<g stroke="#111111" stroke-width="7" stroke-linejoin="round" stroke-linecap="round">{inner}</g></svg>')


def main():
    work = sys.argv[1]
    color = sys.argv[2] if len(sys.argv) > 2 else "#00897B"
    out = os.path.join(work, "frames")
    os.makedirs(out, exist_ok=True)
    for f in os.listdir(out):
        os.remove(os.path.join(out, f))
    cloth = outfit.parts(color)
    n = round(LENGTH * FPS)
    paths = []
    for k in range(n):
        path = os.path.join(out, f"slip_{k:03d}.svg")
        open(path, "w").write(svg(scene(k / FPS, cloth, f"s{k}")))
        paths.append(path)
    w = 800
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(lambda s: subprocess.run(["magick", s, "-resize", f"{w}x", s[:-4] + ".png"], check=True), paths))
    ims = [Image.open(p[:-4] + ".png").convert("RGB") for p in paths]
    frames = ims + [ims[-1]] * 12
    frames[0].save(os.path.join(work, "slip.gif"), save_all=True, append_images=frames[1:],
                   duration=int(1000 / FPS), loop=0)
    ks = [round(i * (n - 1) / 15) for i in range(16)]
    tw, th = w // 2, ims[0].height // 2
    sheet = Image.new("RGB", (tw * 4, th * 4), "white")
    d = ImageDraw.Draw(sheet)
    for i, k in enumerate(ks):
        x, y = (i % 4) * tw, (i // 4) * th
        sheet.paste(ims[k].resize((tw, th)), (x, y))
        d.text((x + 3, y + 3), f"{k / FPS:.2f}s", fill=(0, 0, 0))
    sheet.save(os.path.join(work, "slip_sheet.png"))
    print(n, "frames at", FPS, "fps; peel at", round(PEEL_X))


if __name__ == "__main__":
    main()

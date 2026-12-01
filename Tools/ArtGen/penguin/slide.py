"""Belly slide (tobogganing) on the idle rig; export_slide.py packs it for the game (PenguinSlideClip).

The lying penguin is the standing penguin itself: the idle rig (idle.py), turned whole by LIE_TURN (89 deg)
so the belly lies on the ice. Nothing is redrawn for lying, so its length, head, outfit and feet are the
standing ones in every frame; only rig channels and the whole-body turn change:
  head    never nodded or leaned by the rig (its nod and lean bend the body about the hip, which stretches
          the head): it turns only with the whole body; lying, LIE_TURN is solved so the beak tip rests on the
          ice at the belly's level
  flipper the near flipper stays where it is standing (its sleeve under the collar); the far one turns back
          (SlidePose.far) behind the body and is not drawn once it is out of sight
  feet    the rig's feet, attached as standing; lying they turn LIE_FEET so the toes trail back to the ice

The shot (left to right on the ice), every frame one rig pose and one whole-body turn:
  run     the run cycle (run.py frames, by distance) at the game's run speed
  prep    out of the run upright, a small dip and lean back
  dive    a small hop forward off flat feet, turning about its middle onto its belly; in the air the feet swing
          back to trailing, so they never carry it pointed; it lands still turning and rocks on the belly
  slide   face down, beak on the ice throwing snow, flipper strokes, feet kicking; it slows (turned about the
          front toe, lowest point on the ice)
  rise    head and chest first (the back arches), the flipper pushes, a hop up turning about its middle while
          the feet swing under it, flat; it lands on them still turning
  stand   it carries on a little past upright and comes back, flippers out, a blink, breathing

Usage: python -I slide.py <work> [color]        (static pose only: python -I slide.py <work> [color] pose)
Writes to <work>: slide.gif, slide_small.gif (about the game's size), slide_sheet.png (key frames),
slide_key*.png, slide_pose.png (the lying pose alone) and slide_frames/ (every frame).
"""
import math, os, sys, subprocess
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import penguin, outfit
import run as R
import idle as I
import faint as F
from PIL import Image, ImageDraw

INK = "#111111"
GROUND = 1000.0
OUTFIT_W = outfit.parts("#FFFFFF")
PART = R.PART
FOOT_PTS = F.FOOT_PTS
SOLE = 1007.0                      # the standing art's lowest point (a sole); kept this far down on the ice


def smooth(x): return R.smootherstep(R.clamp01(x))


def lerp(a, b, k): return a + (b - a) * k


# ---- the rig ------------------------------------------------------------------------------------------
class SlidePose(I.IdlePose):
    """The idle rig's pose, plus the far flipper turned `far` deg back (+) about its shoulder."""

    def __init__(self, c, wing_vel=0.0, far=0.0):
        super().__init__(c, wing_vel)
        self.far = far

    def wing_fn(self, name):
        f = super().wing_fn(name)
        if name != "wing-far" or not self.far:
            return f
        px, py = self.body(*R.SHOULDER[name])
        return lambda x, y: R.rot(*f(x, y), px, py, self.far)


FAR_GONE = 60.0                    # deg: turned back this far, the far flipper is out of sight behind the body
# the far sleeve shows only below the neck line: turned back, it goes behind the head, not over the face
FAR_SLEEVE_CLIP = outfit.poly([(0, 300), *outfit.NECK, (1100, 400), (1100, 1100), (0, 1100)], closed=True)


import re
_D = lambda part: re.search(r' d="([^"]+)"', PART[part]).group(1)
BODY_D, BELLY_D = _D("body"), _D("belly")
FAR_PATCH = outfit.poly(outfit.SLEEVE_FAR, closed=True)   # the torso under the far sleeve


def far_patch(p, k):
    """Sweater over the torso where the far sleeve was, once that turns back: the far sleeve's area on the
    torso, cut to the silhouette (body and belly), with the silhouette's outline along its edge."""
    region = R.deform_d(FAR_PATCH, p.body)
    body, belly = R.deform_d(BODY_D, p.body), R.deform_d(BELLY_D, p.body)
    # a double-width outline of body and belly, then the fill over it inside the silhouette: only the outer
    # half of the union's outline is left, as on the standing art
    return (f'<clipPath id="pr{k}"><path d="{region}"/></clipPath>'
            f'<clipPath id="ps{k}"><path d="{body}"/><path d="{belly}"/></clipPath>'
            f'<g clip-path="url(#pr{k})"><path fill="none" stroke-width="14" d="{body}"/>'
            f'<path fill="none" stroke-width="14" d="{belly}"/>'
            f'<g clip-path="url(#ps{k})"><path fill="#FFFFFF" stroke="none" d="{region}"/></g></g>')


def layers(p, k=0):
    """Body layer (untinted) and white outfit layer: idle.py's layers, with the far flipper turnable."""
    c = p.c
    show_far = p.far < FAR_GONE
    base = []
    for name in ("foot-back", "foot-front"):
        dx, dy, toe = c.feet[name]
        ax, ay = R.ANKLE[name]
        base.append(f'<g transform="translate({dx:.2f} {dy:.2f}) rotate({toe:.2f} {ax} {ay})">{PART[name]}</g>')
    far, near = p.wing_fn("wing-far"), p.wing_fn("wing-near")
    ang = lambda y: p.angle(p.height(y))
    if show_far:
        base.append(I.clip(f"fw{k}", R.deform_d(outfit.far_wing_clip(), far), R.deform_group(PART["wing-far"], far)))
    base.append(R.deform_group(PART["body"], p.body))
    base.append(R.deform_group(PART["belly"], p.body))
    base.append(R.deform_group(PART["wing-near"], near))
    base.append(R.deform_group(PART["eyes"], p.body, ang, p.sx, p.sy * (1 - 0.88 * c.blink)))
    base.append(R.deform_group(PART["beak"], p.body))
    cloth = []
    if show_far:
        cloth.append(I.clip(f"fs{k}", R.deform_d(FAR_SLEEVE_CLIP, p.body), R.deform_group(OUTFIT_W["sleeve-far"], far)))
    cloth.append(R.deform_group(OUTFIT_W["sweater"], I.skinned(p)))
    if p.far > 0:                                   # over the sweater's seam the far sleeve hid
        cloth.append(far_patch(p, k))
    cloth += [
              I.clip(f"nw{k}", R.deform_d(outfit.near_wing_clip(), near), R.deform_group(PART["wing-near"], near)),
              R.deform_group(OUTFIT_W["sleeve-near"], near),
              R.deform_group(OUTFIT_W["collar"], p.body),
              R.deform_group(OUTFIT_W["hat"], p.body)]
    return "\n".join(base), "\n".join(cloth)


def outline(p):
    """Silhouette points (canvas px): F.outline without a hidden far flipper."""
    pts = [p.body(x, y) for x, y in penguin.body]
    pts += [p.wing_fn("wing-near")(x, y) for x, y in penguin.wingL]
    if p.far < FAR_GONE:
        pts += [p.wing_fn("wing-far")(x, y) for x, y in penguin.wingR]
    for name, fp in FOOT_PTS.items():
        dx, dy, toe = p.c.feet[name]
        ax, ay = R.ANKLE[name]
        pts += [R.rot(x + dx, y + dy, ax + dx, ay + dy, toe) for x, y in fp]
    return pts


TOE = (735.0, 1000.0)              # canvas px: the front toe, the pivot of the lying turn (slide, rocking)


def place(p, turn, x):
    """SVG transform and point map: the pose turned `turn` deg about TOE, TOE at (x + TOE x), then moved up
    or down so its lowest point is SOLE (on the ice, as standing)."""
    t = F.turn(turn, TOE)
    pts = [t(*q) for q in outline(p)]
    dy = SOLE - max(y for _, y in pts)
    svg = f"translate({x:.2f} {dy:.2f}) rotate({turn:.3f} {TOE[0]} {TOE[1]})"
    return svg, lambda a, b: (t(a, b)[0] + x, t(a, b)[1] + dy), [(px + x, py + dy) for px, py in pts]


# ---- lying --------------------------------------------------------------------------------------------
LIE_FEET = {"foot-back": (90.0, -80.0, 55.0), "foot-front": (-20.0, -60.0, 55.0)}   # dx, dy, toe turn: together,
# toes trailing back to the ice
LIE_WING = -10.0                   # the near flipper a little in, along the back


def lying_channels():
    c = I.Channels()
    c.feet = dict(LIE_FEET)
    c.wing = LIE_WING
    return c


def _solve_turn():
    """The whole-body turn that puts the beak tip level with the lowest belly point, lying."""
    lo, hi = 70.0, 110.0
    p = SlidePose(lying_channels())
    for _ in range(40):
        mid = (lo + hi) / 2
        t = F.turn(mid, TOE)
        beak = t(*p.body(780, 318))[1]
        belly = max(t(*p.body(x, y))[1] for x, y in penguin.belly + penguin.body)
        lo, hi = (mid, hi) if beak < belly else (lo, mid)
    return (lo + hi) / 2


LIE_TURN = _solve_turn()


# ---- dive and rise through the air ----------------------------------------------------------------------
# Turned about the front toe all the way, the penguin would stand on the tip of a pointed foot half the time.
# Between standing and lying it is turned about its middle instead, carried on a small hop: the feet carry it
# only while flat (take-off, landing), the belly only once down.
MID = (540.0, 680.0)               # canvas px: about the middle of the body, the turn's pivot in the air
HOP_DIVE = 70.0                    # px the dive's arc lifts it above the straight way down
HOP_RISE = 70.0                    # px the rise's hop lifts it


def _air_ox():
    """x shift that makes the lying pose turned about MID land where it lies turned about TOE."""
    a = math.radians(LIE_TURN)
    vx, vy = TOE[0] - MID[0], TOE[1] - MID[1]
    return vx - (vx * math.cos(a) - vy * math.sin(a))


AIR_OX = _air_ox()


def place_air(p, turn, x, share, lift):
    """The pose turned about MID, shifted `share` (0 standing .. 1 lying) of AIR_OX forward, its lowest point
    `lift` px above the ice."""
    t = F.turn(turn, MID)
    pts = [t(*q) for q in outline(p)]
    ox = AIR_OX * share
    oy = SOLE - max(y for _, y in pts) - lift
    svg = f"translate({x + ox:.2f} {oy:.2f}) rotate({turn:.3f} {MID[0]:.2f} {MID[1]:.2f})"
    return (svg, lambda a, b: (t(a, b)[0] + x + ox, t(a, b)[1] + oy),
            [(px + x + ox, py + oy) for px, py in pts])


# ---- rendering ----------------------------------------------------------------------------------------
VIEW = (-600, -150, 2100, 1250)      # x, y, w, h (canvas px) around the frame's origin
SCALE = 0.35
POSE_VIEW = (560, 420, 1180, 660)
POSE_SCALE = 0.7


def svg_wrap(inner, view, scale):
    x, y, w, h = view
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{int(w * scale)}" height="{int(h * scale)}" '
            f'viewBox="{x} {y} {w} {h}"><g stroke="{INK}" stroke-width="7" stroke-linejoin="round" '
            f'stroke-linecap="round">{inner}</g></svg>')


def render(inner, png, view=VIEW, scale=SCALE):
    open(png[:-4] + ".svg", "w").write(svg_wrap(inner, view, scale))
    subprocess.run(["magick", "-background", "none", png[:-4] + ".svg", png], check=True)


def tint(im, color):
    r, g, b = int(color[1:3], 16), int(color[3:5], 16), int(color[5:7], 16)
    ch = im.split()
    return Image.merge("RGBA", (ch[0].point(lambda v: v * r // 255), ch[1].point(lambda v: v * g // 255),
                                ch[2].point(lambda v: v * b // 255), ch[3]))


SKY, ICE = (226, 240, 248, 255), (205, 228, 242, 255)


def pose_preview(work, color):
    p = SlidePose(lying_channels(), 0.0, FAR_GONE)
    svg, _, _ = place(p, LIE_TURN, 0.0)
    body, cloth = layers(p)
    out = None
    for j, (inner, tinted) in enumerate(((body, False), (cloth, True))):
        png = os.path.join(work, f"pose_{j}.png")
        render(f'<g transform="{svg}">{inner}</g>', png, POSE_VIEW, POSE_SCALE)
        im = Image.open(png).convert("RGBA")
        im = tint(im, color) if tinted else im
        out = out or Image.new("RGBA", im.size)
        out.alpha_composite(im)
    bg = Image.new("RGBA", out.size, SKY)
    ImageDraw.Draw(bg).rectangle((0, (GROUND - POSE_VIEW[1]) * POSE_SCALE, bg.width, bg.height), fill=ICE)
    bg.alpha_composite(out)
    bg.save(os.path.join(work, "slide_pose.png"))


# ---- the shot -----------------------------------------------------------------------------------------
FPS = 25
UNIT = 1250.0                      # canvas px per game unit
RUN_SPEED = 1.1 * UNIT             # GameLayout's default run speed
DIVE_SPEED = 1.7 * UNIT            # speed when the belly touches down
FRICTION = 1.0 * UNIT              # px/s^2 while sliding
RUN_TIME = 0.55
PREP = 0.2                         # out of the run upright: a dip and a lean back
DIVE = 0.5                         # tips forward about the toe onto the belly
RISE = 0.8                         # head and chest first, then up about the toe
STAND = 0.9                        # past upright and back, settles, breathes
HOLD = 0.45
GETUP_SPEED = 0.3 * UNIT           # it gets up once it has slowed to this
SLIDE_TIME = (DIVE_SPEED - GETUP_SPEED) / FRICTION
T_PREP = RUN_TIME
T_DIVE = T_PREP + PREP
T_LAND = T_DIVE + DIVE
T_RISE = T_LAND + SLIDE_TIME
T_STAND = T_RISE + RISE
TOTAL = T_STAND + STAND + HOLD
RISE_END = 0.6                     # share of the average turn speed the rise still has when upright
DIVE_END = 0.6                     # same for the dive when the belly touches down


def speed(t):
    if t < T_DIVE:
        return RUN_SPEED
    if t < T_LAND:
        return RUN_SPEED + (DIVE_SPEED - RUN_SPEED) * smooth((t - T_DIVE) / DIVE)
    if t < T_RISE:
        return DIVE_SPEED - FRICTION * (t - T_LAND)
    return GETUP_SPEED * (1 - smooth((t - T_RISE) / (RISE * 0.8)))


def positions(n):
    xs, x, t, h = [], 0.0, 0.0, 1 / (FPS * 8)
    for k in range(n):
        while t < k / FPS:
            x += speed(t) * h
            t += h
        xs.append(x)
    return xs


# -- standing rig (run, prep)
RUN_END = None


def run_layers(pose, k):
    p = (pose.t % R.CYCLE) / R.CYCLE
    base = []
    for name, off in (("foot-back", 0.0), ("foot-front", 0.5)):
        dx, dy, ra, rb = R.foot((p + off) % 1)
        (ax, ay), (bx, by) = R.ANKLE[name], R.BALL[name]
        base.append(f'<g transform="translate({dx:.2f} {dy:.2f}) rotate({ra:.2f} {ax} {ay}) '
                    f'rotate({rb:.2f} {bx} {by})">{PART[name]}</g>')
    ang = lambda y: pose.angle(pose.height(y))
    far, near = pose.wing_fn("wing-far"), pose.wing_fn("wing-near")
    base.append(I.clip(f"fw{k}", R.deform_d(outfit.far_wing_clip(), far), R.deform_group(PART["wing-far"], far)))
    base.append(R.deform_group(PART["body"], pose.body))
    base.append(R.deform_group(PART["belly"], pose.body))
    base.append(R.deform_group(PART["wing-near"], near))
    base.append(R.deform_group(PART["eyes"], pose.body, ang, pose.sx, pose.sy))
    base.append(R.deform_group(PART["beak"], pose.body))
    cloth = [R.deform_group(OUTFIT_W["sleeve-far"], far),
             R.deform_group(OUTFIT_W["sweater"], R.skinned(pose)),
             I.clip(f"nw{k}", R.deform_d(outfit.near_wing_clip(), near), R.deform_group(PART["wing-near"], near)),
             R.deform_group(OUTFIT_W["sleeve-near"], near),
             R.deform_group(OUTFIT_W["collar"], pose.body),
             R.deform_group(OUTFIT_W["hat"], pose.body)]
    return "\n".join(base), "\n".join(cloth)


def run_outline(pose):
    pts = [pose.body(x, y) for x, y in penguin.body]
    p = (pose.t % R.CYCLE) / R.CYCLE
    for name, off in (("foot-back", 0.0), ("foot-front", 0.5)):
        dx, dy, _, _ = R.foot((p + off) % 1)
        pts += [(x + dx, y + dy) for x, y in FOOT_PTS[name]]
    return pts


def from_run(c, s, span):
    """Adds the run's last pose (as idle channels) fading out over `span` s."""
    p = RUN_END
    b = 1 - smooth(s / span)
    if p is None or b <= 0:
        return
    phase = (p.t % R.CYCLE) / R.CYCLE
    for name, off in (("foot-back", 0.0), ("foot-front", 0.5)):
        dx, dy, ra, _ = R.foot((phase + off) % 1)
        x, y, toe = c.feet[name]
        c.feet[name] = (x + b * dx, y + b * dy, toe + b * ra)
    c.lean += b * p.roll
    c.nod += b * p.pitch
    c.head_dy += b * p.head
    c.root_y += b * p.root_y
    c.stretch += b * (p.sy - 1)
    c.wing += b * (p.wing["wing-near"][0] - (1 - R.WING_FOLLOW) * R.LEAN)


def add_feet(c, feet, k):
    for name in c.feet:
        x, y, toe = c.feet[name]
        fx, fy, ft = feet[name]
        c.feet[name] = (x + fx * k, y + fy * k, toe + ft * k)


def dive_turn(u):
    """Share of LIE_TURN at u (0..1): eases in, touches down still turning (DIVE_END)."""
    return u * u * (3 - 2 * u) + DIVE_END * u * u * (u - 1) * -1 if False else \
        (1 - DIVE_END) * u * u * (3 - 2 * u) + DIVE_END * u * u


def rise_turn(u):
    """Share of the rise's turn done at u (0..1): eases in, still turning when upright (RISE_END)."""
    return u * u * (3 - 2 * u) + RISE_END * u * u * (u - 1)


ROCK_W, ROCK_T = 20.0, 0.12        # the rock on the belly after touching down (rad/s, s)
DIVE_FEET = (0.1, 0.6)             # share of the dive over which the feet swing from flat to trailing
RISE_FEET = (0.0, 0.55)            # share of the rise over which they swing back to flat


FLAT_UNTIL = 12.0                  # deg of whole-body turn up to which feet on the ice stay flat (fading)


def air_feet(c, turn, k):
    """Feet a share k (0 standing .. 1 lying) of the way to LIE_FEET, moved with the body so their tops stay
    hidden behind it; only near upright (on the ice) they are turned back to stay flat."""
    w = 1 - smooth(turn / FLAT_UNTIL)
    for name in c.feet:
        x, y, toe = c.feet[name]
        fx, fy, ft = LIE_FEET[name]
        c.feet[name] = (x + fx * k, y + fy * k, toe + ft * k - turn * w)


def state(t):
    """(rig channels, far flipper turn, whole-body turn) at t >= T_PREP."""
    c = I.Channels()
    if t < T_DIVE:                                  # prep
        s = t - T_PREP
        from_run(c, s, PREP)
        c.lean += R.LEAN * (1 - smooth(s / PREP))
        b = I.bump(s, 0.0, PREP)
        c.root_y += 16 * b
        c.stretch += -0.05 * b
        c.lean += -5 * b
        c.wing += 8 * b
        return c, 0.0, 0.0
    if t < T_LAND:                                  # dive
        u = (t - T_DIVE) / DIVE
        k = smooth(u)
        c.wing = LIE_WING * k + 10 * math.sin(math.pi * u)     # flippers a little out on the way
        turn = LIE_TURN * dive_turn(u)
        air_feet(c, turn, smooth((u - DIVE_FEET[0]) / (DIVE_FEET[1] - DIVE_FEET[0])))
        return c, FAR_GONE * smooth(u / 0.55), turn
    if t < T_RISE:                                  # slide
        s = t - T_LAND
        v0 = LIE_TURN * 2 * DIVE_END / DIVE                    # deg/s still turning at touch-down
        rock = v0 / ROCK_W * math.sin(ROCK_W * s) * math.exp(-s / ROCK_T)
        bob = 2.5 * math.exp(-s / 0.1) * abs(math.sin(s * 20)) + 1.2 * I.bump(s % 0.9, 0.3, 0.7)   # head bobs up
        c.wing = LIE_WING
        for at in (0.35, 0.95):                     # strokes: the flipper lifts and sweeps back
            c.wing += 14 * I.bump(s, at, at + 0.32)
        add_feet(c, LIE_FEET, 1.0)
        kick = smooth(s / 0.2) * (1 - smooth((t - (T_RISE - 0.25)) / 0.25))
        for name, off in (("foot-back", 0.0), ("foot-front", math.pi)):
            x, y, toe = c.feet[name]
            c.feet[name] = (x, y, toe + 12 * kick * math.sin(2 * math.pi * 1.8 * s + off))
        c.blink = I.blink_at(s, 0.62)
        return c, FAR_GONE, LIE_TURN + rock - bob
    if t < T_STAND:                                 # rise
        u = (t - T_RISE) / RISE
        c.wing = LIE_WING * (1 - smooth(u)) - 10 * I.bump(u, 0.0, 0.5)   # pushes on the ice
        turn = LIE_TURN * (1 - rise_turn(u))
        air_feet(c, turn, 1 - smooth((u - RISE_FEET[0]) / (RISE_FEET[1] - RISE_FEET[0])))
        return c, FAR_GONE * (1 - smooth((u - 0.45) / 0.55)), turn
    s = t - T_STAND                                 # stand
    v = -LIE_TURN * RISE_END / RISE                 # deg/s the rise ends with (turning back)
    c.wing = 12 * I.bump(s, 0.0, 0.7)
    c.root_y = 6 * I.bump(s, 0.05, 0.45)
    c.blink = I.blink_at(s, 0.45)
    b = I.Channels()
    I.breathe(s, b)
    w = smooth(s / 0.6)
    c.stretch += w * b.stretch
    c.head_dy += w * b.head_dy
    c.nod += w * b.nod
    c.wing += w * b.wing
    return c, 0.0, v * s * math.exp(-s / 0.13)      # past upright and back: the whole body, about the toe


def air(t):
    """(share of the way to lying, lift px) during the dive and the rise, else None."""
    if T_DIVE <= t < T_LAND:
        u = (t - T_DIVE) / DIVE
        return dive_turn(u), HOP_DIVE * math.sin(math.pi * u) ** 2
    if T_RISE <= t < T_STAND:
        u = (t - T_RISE) / RISE
        return 1 - smooth(u), HOP_RISE * math.sin(math.pi * u) ** 2
    return None


def rig_at(t):
    h = 1 / 240
    c, far, turn = state(t)
    vel = (state(t + h)[0].wing - state(max(T_PREP, t - h))[0].wing) / (2 * h)
    return SlidePose(c, vel, far), turn


# ---- the game's clip: intro, loop, outro ----------------------------------------------------------------
# In the game a penguin slides the whole way: it dives (intro), slides on its belly in a loop played by
# distance for as long as the way is (loop), then slows down and gets up where it arrives (outro). The
# intro is the shot's prep and dive plus one loop period on the belly (the touch-down's rock dies out in
# it) at a steady SLIDE_SPEED; the loop starts and ends in the pose the intro ends with; the outro slows
# down from there on the belly (strokes and kicks fade), then the shot's rise and a short settle.
LOOP = 0.96                        # s: one stroke, two kicks; at SLIDE_SPEED one loop covers LOOP_PX
SLIDE_SPEED = DIVE_SPEED
LOOP_PX = SLIDE_SPEED * LOOP
INTRO = T_LAND + LOOP - T_PREP     # s, from the run's last frame
SLIDE_OUT = (SLIDE_SPEED - GETUP_SPEED) / FRICTION   # s slowing down on the belly before the rise
SETTLE = 0.4                       # s of the stand phase kept: past upright and back; then the run goes on
OUTRO = SLIDE_OUT + RISE + SETTLE


def belly(c, s, strokes=1.0, kicks=1.0):
    """The looping belly pose at loop time s (period LOOP) into c; returns the head bob (deg of turn)."""
    ph = s % LOOP
    c.wing = LIE_WING + 14 * strokes * I.bump(ph, 0.35, 0.67)   # the flipper lifts and sweeps back
    add_feet(c, LIE_FEET, 1.0)
    for name, off in (("foot-back", 0.0), ("foot-front", math.pi)):
        x, y, toe = c.feet[name]
        c.feet[name] = (x, y, toe + 12 * kicks * math.sin(2 * math.pi * 2 * s / LOOP + off))
    return 1.2 * strokes * I.bump(ph, 0.3, 0.7)


def game_state(part, s):
    """(rig channels, far flipper turn, whole-body turn) of the game clip `part` at s s into it."""
    if part == "intro":
        t = T_PREP + s
        if t < T_LAND:
            return state(t)
        c = I.Channels()
        u = t - T_LAND
        v0 = LIE_TURN * 2 * DIVE_END / DIVE                    # deg/s still turning at touch-down
        rock = v0 / ROCK_W * math.sin(ROCK_W * u) * math.exp(-u / ROCK_T)
        bob = 2.5 * math.exp(-u / 0.1) * abs(math.sin(u * 20)) + belly(c, u, kicks=smooth(u / 0.2))
        return c, FAR_GONE, LIE_TURN + rock - bob
    if part == "loop":
        c = I.Channels()
        return c, FAR_GONE, LIE_TURN - belly(c, s)
    if s < SLIDE_OUT:                               # outro: slowing down on the belly
        c = I.Channels()
        fade = 1 - smooth((s - 0.5) / 0.4)
        kicks = 1 - smooth((s - (SLIDE_OUT - 0.35)) / 0.3)
        bob = belly(c, s, fade, kicks)
        c.blink = I.blink_at(s, 0.62)
        return c, FAR_GONE, LIE_TURN - bob
    return state(T_RISE + s - SLIDE_OUT)


def game_air(part, s):
    """(share of the way to lying, lift px) while in the air, else None."""
    if part == "intro":
        return air(T_PREP + s)
    if part == "outro" and s >= SLIDE_OUT:
        return air(T_RISE + s - SLIDE_OUT)
    return None


def game_lying(part, s):
    """0 standing .. 1 lying."""
    a = game_air(part, s)
    if a is not None:
        return a[0]
    if part == "intro":
        return 0.0 if T_PREP + s < T_DIVE else 1.0
    return 1.0 if part == "loop" or s < SLIDE_OUT else 0.0


def game_speed(part, s):
    """Ground speed (canvas px/s) of the clip `part` at s."""
    if part == "intro":
        return min(speed(T_PREP + s), SLIDE_SPEED) if T_PREP + s < T_LAND else SLIDE_SPEED
    if part == "loop" or s < 0:
        return SLIDE_SPEED
    if s < SLIDE_OUT:
        return SLIDE_SPEED - FRICTION * s
    return speed(T_RISE + s - SLIDE_OUT)


def game_rig(part, s):
    h = 1 / 240
    c, far, turn = game_state(part, s)
    lo = s - h if part == "loop" or s >= h else s
    vel = (game_state(part, s + h)[0].wing - game_state(part, lo)[0].wing) / (s + h - lo)
    return SlidePose(c, vel, far), turn


class Shot:
    """Placement of every frame in world px (x along the ice)."""

    def __init__(self):
        global RUN_END
        self.runs = R.frames(16)
        self.cycle_px = R.SPEED * R.CYCLE
        self.n = int(TOTAL * FPS)
        self.xs = positions(self.n)
        last = max(k for k in range(self.n) if k / FPS < T_PREP)
        RUN_END = self.runs[int(self.xs[last] / self.cycle_px * 16) % 16]

    def frame(self, k):
        """(layers [(svg, tinted)], outline world px, label, beak tip or None) of frame k."""
        t = k / FPS
        x = self.xs[k]
        if t < T_PREP:
            pose = self.runs[int(x / self.cycle_px * 16) % 16]
            b, c = run_layers(pose, k)
            tf = f"translate({x:.2f} 0)"
            pts = [(px + x, py) for px, py in run_outline(pose)]
            return [(f'<g transform="{tf}">{b}</g>', False), (f'<g transform="{tf}">{c}</g>', True)], pts, "run", None
        p, turn = rig_at(t)
        if t < T_DIVE:                              # upright, placed as the run
            svg, f, pts = f"translate({x:.2f} 0)", (lambda a, b: (a + x, b)), [(px + x, py) for px, py in outline(p)]
        elif air(t) is not None:
            svg, f, pts = place_air(p, turn, x, *air(t))
        else:
            svg, f, pts = place(p, turn, x)
        b, c = layers(p, k)
        label = ("prep" if t < T_DIVE else "dive" if t < T_LAND else "slide" if t < T_RISE
                 else "rise" if t < T_STAND else "stand")
        beak = f(*p.body(780, 318)) if T_LAND <= t < T_RISE + 0.1 else None
        return [(f'<g transform="{svg}">{b}</g>', False), (f'<g transform="{svg}">{c}</g>', True)], pts, label, beak


# -- snow
def puff(x, y, r, a):
    return (f'<circle cx="{x:.1f}" cy="{y:.1f}" r="{r:.1f}" fill="#FFFFFF" fill-opacity="{a:.2f}" '
            f'stroke="#9FC3DA" stroke-width="4" stroke-opacity="{a:.2f}"/>')


def burst(cx, u, n, spread, rise, size, alpha, seed=0.0):
    out = []
    if 0 <= u <= 1:
        for k in range(n):
            side = -1 if k % 2 else 1
            a = math.radians(-90 + side * (20 + spread * (k // 2) / max(1, n // 2)))
            d = 40 + rise * (1 - (1 - u) ** 2)
            out.append(puff(cx + side * 30 + math.cos(a) * d * 1.3, GROUND - 12 + math.sin(a) * d * 0.6 + 220 * u * u,
                            (size + 6 * ((k + seed) % 3)) * (1 - 0.5 * u), alpha * (1 - u)))
    return "".join(out)


def snow(t, shot, pts, beak):
    """(behind the penguin, in front of it) snow puffs at t."""
    out, back = [], []
    low = [px for px, py in pts if py > GROUND - 40] or [min(px for px, _ in pts)]
    lo, hi = min(low), max(low)
    # the dive: the feet push, a little snow kicked back
    back.append(burst(lo + 60, (t - (T_DIVE + 0.05)) / 0.35, 5, 50, 120, 11, 0.8))
    # the belly touches down: snow thrown up both ways from behind the belly, past the rump and the chest
    u = (t - T_LAND) / 0.45
    for cx in (lo - 10, hi + 30):
        back.append(burst(cx, u, 7, 70, 220, 16, 0.9, cx))
    # sliding: the beak and the chest plough snow up ahead, more when faster
    if beak is not None and T_LAND <= t < T_RISE + 0.1:
        amount = R.clamp01((speed(t) - 0.2 * UNIT) / (1.1 * UNIT))
        bx = beak[0]
        for k in range(14):
            phase = (t * 3.4 + k / 14) % 1
            age = phase * 0.3
            sp = 620 + 180 * math.sin(k * 1.7)
            x = bx + 10 + 0.6 * sp * age + 25 * math.sin(k * 2.1)
            y = GROUND - 10 - sp * 0.9 * age + 1300 * age * age
            al = amount * (1 - phase)
            if al > 0.03 and y < GROUND:
                out.append(puff(x, y, (10 + 5 * math.sin(k * 3.1)) * (1 - 0.4 * phase), al))
    # flipper strokes: a puff where the flipper presses
    for at in (0.35, 0.95):
        u = (t - T_LAND - at - 0.1) / 0.35
        out.append(burst(hi - 330, u, 4, 40, 90, 10, 0.8, at))
    # getting up: a puff under the chest as the flipper pushes
    back.append(burst(hi - 300, (t - T_RISE - 0.05) / 0.4, 5, 50, 120, 11, 0.85))
    return "".join(back), "".join(out)


def stage_png(job):
    layers, (fx_back, fx), prefix = job
    for j, (inner, _) in enumerate(layers):
        render(inner, f"{prefix}_{j}.png")
    render(fx_back, f"{prefix}_fxb.png")
    render(fx, f"{prefix}_fx.png")


def shot(work, color):
    tmp = os.path.join(work, "slide_frames")
    os.makedirs(tmp, exist_ok=True)
    sh = Shot()
    n, xs = sh.n, sh.xs
    jobs, meta = [], []
    for k in range(n):
        t = k / FPS
        layers, pts, label, beak = sh.frame(k)
        lo, hi = min(px for px, _ in pts), max(px for px, _ in pts)
        x = (lo + hi) / 2 - (VIEW[0] + VIEW[2] / 2)  # the view's origin: the figure in its middle
        shift = f'translate({-x:.2f} 0)'
        layers = [(f'<g transform="{shift}">{svg}</g>', tinted) for svg, tinted in layers]
        fx = tuple(f'<g transform="{shift}">{part}</g>' for part in snow(t, sh, pts, beak))
        jobs.append((layers, fx, os.path.join(tmp, f"{k:03d}")))
        meta.append((x, pts, label, len(layers)))
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(stage_png, jobs))

    vx, vy, vw, vh = VIEW
    origins = [m[0] for m in meta]
    stage_w = int((max(origins) + vw) * SCALE)
    stage_h = int(vh * SCALE)
    gy = (GROUND - vy) * SCALE
    frames = []
    groove = []
    for k in range(n):
        x, pts, label, nl = meta[k]
        t = k / FPS
        ox = x * SCALE                                # stage px of the view's origin
        st = Image.new("RGBA", (stage_w, stage_h), SKY)
        d = ImageDraw.Draw(st)
        d.rectangle((0, gy, stage_w, stage_h), fill=ICE)
        if T_LAND <= t < T_STAND:
            low = [px for px, py in pts if py > GROUND - 30]
            if low:
                groove.append((sum(low) / len(low) - 200) * SCALE - vx * SCALE)
        if len(groove) > 1:
            d.line((groove[0], gy + 4, groove[-1], gy + 4), fill=(168, 204, 228, 255), width=5)
        lo, hi = min(px for px, _ in pts), max(px for px, _ in pts)
        bottom = max(py for _, py in pts)
        a = int(70 * max(0.0, 1 - (GROUND - bottom) / 200))
        if a > 0:
            sh_im = Image.new("RGBA", st.size)
            ImageDraw.Draw(sh_im).ellipse(((lo - vx) * SCALE, gy - 7, (hi - vx) * SCALE, gy + 9),
                                          fill=(60, 100, 130, a))
            st.alpha_composite(sh_im)
        prefix = os.path.join(tmp, f"{k:03d}")
        fig = Image.open(f"{prefix}_fxb.png").convert("RGBA")
        for j in range(nl):
            im = Image.open(f"{prefix}_{j}.png").convert("RGBA")
            if j % 2 == 1:
                im = tint(im, color)
            fig.alpha_composite(im)
        fig.alpha_composite(Image.open(f"{prefix}_fx.png").convert("RGBA"))
        st.alpha_composite(fig, (int(round(ox)), 0))
        frames.append(st.convert("RGB"))
        frames[-1].crop((int(ox), 0, int(ox + vw * SCALE), stage_h)).save(f"{prefix}_view.png")

    frames[0].save(os.path.join(work, "slide.gif"), save_all=True, append_images=frames[1:] + [frames[-1]] * 10,
                   duration=int(1000 / FPS), loop=0)
    small = [f.resize((f.width * 2 // 5, f.height * 2 // 5), Image.LANCZOS) for f in frames]
    small[0].save(os.path.join(work, "slide_small.gif"), save_all=True, append_images=small[1:] + [small[-1]] * 10,
                  duration=int(1000 / FPS), loop=0)
    keys = [(0.2, "run"), (T_PREP + 0.12, "prep"), (T_DIVE + 0.12, "dive"), (T_DIVE + 0.24, "dive"),
            (T_DIVE + 0.36, "dive"), (T_LAND + 0.04, "flop"), (T_LAND + 0.4, "stroke"), (T_LAND + 0.8, "slide"),
            (T_RISE + 0.16, "rise"), (T_RISE + 0.36, "rise"), (T_RISE + 0.56, "rise"), (T_STAND + 0.08, "stand"),
            (T_STAND + 0.3, "settle"), (TOTAL - 0.05, "stand")]
    crops = []
    for j, (kt, label) in enumerate(keys):
        k = min(n - 1, int(round(kt * FPS)))
        ox = origins[k] * SCALE
        crop = frames[k].crop((int(ox), 0, int(ox + vw * SCALE), stage_h))
        crop.save(os.path.join(work, f"slide_key{j}.png"))
        crops.append((crop, f"{kt:.2f}s {label}"))
    cw, ch = crops[0][0].size
    cols = 4
    rows = (len(crops) + cols - 1) // cols
    sheet = Image.new("RGB", (cw * cols, (ch + 18) * rows), (255, 255, 255))
    sd = ImageDraw.Draw(sheet)
    for j, (crop, label) in enumerate(crops):
        sheet.paste(crop, ((j % cols) * cw, (j // cols) * (ch + 18)))
        sd.text(((j % cols) * cw + 6, (j // cols) * (ch + 18) + ch + 3), label, fill=(60, 60, 60))
    sheet.save(os.path.join(work, "slide_sheet.png"))
    print("slide", n, "frames at", FPS, "fps;", f"{TOTAL:.2f} s; sliding {SLIDE_TIME:.2f} s;",
          f"distance {xs[-1] / UNIT:.2f} units")


def main():
    work = sys.argv[1]
    color = sys.argv[2] if len(sys.argv) > 2 else "#E53935"
    os.makedirs(work, exist_ok=True)
    pose_preview(work, color)
    if not (len(sys.argv) > 3 and sys.argv[3] == "pose"):
        shot(work, color)


if __name__ == "__main__":
    main()

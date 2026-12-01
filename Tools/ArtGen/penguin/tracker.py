"""Tracker (Takipçi: sees where the player in the chosen igloo went) action preview on the idle rig
(idle.IdlePose): two clips, not in the game yet.

  tracker  2 breaths, starts and ends at rest (loops): it crouches and leans over the snow, brows knit; its
           eyes and head follow the trail away from it, a small bob as each of the first PRINTS prints shows
           up (at PRINT_TIMES); at the last one it perks up ("aha", at AHA) while the dashed arrow runs off
           along the way the player went, then it straightens up
  lost     2 breaths, starts and ends at rest (loops): the player never left the igloo (kept home, shielded),
           so there is no trail: it crouches and searches the snow, eyes and head going left and right,
           finds nothing, straightens up puzzled (one brow up) with a small shrug while a "?" pops up over
           its head (at QUESTION)

The trail is not in the clip. The tracker stands left of the target's door facing it (GameLayout's side
stand, never mirrored), and every trail starts at that door, so its first prints always lie ahead of it to the
right, wherever the way then goes; the clip's gaze follows them there. In the game the prints, the dashes and the arrowhead are separate sprites laid on
the real route the player took (from the target's door to the igloo it went into, or to the ice hole), and
the "?" is a sprite over the head that is never mirrored. world_* below draw exactly what the game will draw,
in Igloo.png pixels (300 per layout unit), so the preview shows it at the game's proportions.

usage: python -I tracker.py <work> [color]
Writes to <work>: tracker_right.gif (the trail leads to another igloo), tracker_left.gif (it leads behind
the tracker to the ice hole; past the tracker), tracker_lost.gif, tracker.gif (all three side by
side), tracker_zoom.png (key frames at full size) and the frames under <work>/frames.
"""
import math, os, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import outfit
import run as R
import idle as I
import watchman as B
import lookout as S
import detective as D
import cleaner as C
from PIL import Image, ImageDraw

FPS = 20
LENGTH = 2 * I.BREATH


def smooth(x): return R.smootherstep(R.clamp01(x))


class Channels(S.Channels):
    pass


# ---- found -------------------------------------------------------------------------------------------
PRINTS = 4                                     # prints that show up one at a time while it reads them
CROUCH, FIRST, STEP, AHA, UP, FADE = 0.3, 0.85, 0.5, 3.05, 3.55, 4.05   # s
PRINT_TIMES = [FIRST + STEP * k for k in range(PRINTS)]
ARROW = 0.8                                    # s the dashes take to run the whole way (from AHA)


def tracker(t):
    c = Channels()
    I.breathe(t, c)
    low = smooth((t - CROUCH) / 0.45) * (1 - smooth((t - UP) / 0.5))
    c.lean += 11 * low
    c.nod += 14 * low
    c.stretch += -0.05 * low
    c.root_y += 12 * low
    focus = smooth((t - CROUCH) / 0.3) * (1 - smooth((t - AHA) / 0.15))
    c.brows = focus
    c.squint = 0.35 * focus
    # the gaze follows the trail: head and lean reach further out as each print shows up
    shown = max(0.0, min(PRINTS, (t - FIRST) / STEP)) if t > FIRST else 0.0
    reach = smooth(shown / PRINTS) * (1 - smooth((t - UP) / 0.5))
    c.head_dx += 26 * reach
    c.lean += 4 * reach
    c.nod += -9 * reach                   # the eyes travel out along the ground, the head lifts a little
    for t0 in PRINT_TIMES:
        c.nod += 3 * I.bump(t, t0, t0 + 0.3)
    c.look = low
    # aha: a little hop with the head up, eyes wide open
    aha = I.bump(t, AHA, AHA + 0.4)
    c.root_y += -16 * aha
    c.nod += -6 * aha
    c.stretch += 0.04 * aha
    c.blink = max(I.blink_at(t, 0.1), I.blink_at(t, UP + 0.6))
    return c


# ---- lost --------------------------------------------------------------------------------------------
SEARCH, GIVE_UP, QUESTION, Q_FADE = 0.75, 2.55, 2.8, 4.15     # s


def lost(t):
    c = Channels()
    I.breathe(t, c)
    low = smooth((t - CROUCH) / 0.45) * (1 - smooth((t - GIVE_UP) / 0.45))
    c.lean += 11 * low
    c.nod += 14 * low
    c.stretch += -0.05 * low
    c.root_y += 12 * low
    focus = smooth((t - CROUCH) / 0.3) * (1 - smooth((t - GIVE_UP) / 0.2))
    c.brows = focus
    c.squint = 0.35 * focus
    # searching: eyes and head sweep near and far over the snow, twice, a sniff-like dip at each turn
    sweep = math.sin(2 * math.pi * (t - SEARCH) / 0.9) if SEARCH < t < GIVE_UP else 0.0
    on = smooth((t - SEARCH) / 0.25) * (1 - smooth((t - GIVE_UP + 0.2) / 0.25))
    c.look += low * (0.3 + 0.7 * sweep * on)
    c.head_dx += 16 * sweep * on
    for t0 in (SEARCH + 0.2, SEARCH + 0.65, SEARCH + 1.1, SEARCH + 1.55):
        c.nod += 3 * I.bump(t, t0, t0 + 0.25)
    # puzzled: up, one brow raised, a small shrug (both flippers out, within the rig limit) as the "?" pops
    puzzled = smooth((t - GIVE_UP - 0.1) / 0.3) * (1 - smooth((t - Q_FADE) / 0.45))
    c.nod += -4 * puzzled
    c.head_dx += -6 * puzzled
    c.look += -0.4 * puzzled
    shrug = I.bump(t, QUESTION - 0.05, QUESTION + 0.75)
    c.wing += 16 * shrug
    c.root_y += -6 * shrug
    c.stretch += 0.03 * shrug
    c.blink = max(I.blink_at(t, 0.1), I.blink_at(t, GIVE_UP + 0.05), I.blink_at(t, Q_FADE + 0.2))
    return c


CLIPS = {"tracker": tracker, "lost": lost}


def pose(t, clip=tracker):
    h = 1 / 240
    return B.Pose(clip(t), (clip(t + h).wing - clip(t - h).wing) / (2 * h))


# ---- penguin drawing ---------------------------------------------------------------------------------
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
    parts.append(D.brows(p, c))
    parts.append(S.brows(p, c))
    parts.append(B.beak(p, c, uid))
    parts.append(R.deform_group(cloth["sleeve-far"], far))
    parts.append(R.deform_group(cloth["sweater"], I.skinned(p)))
    parts.append(I.clip(f"nw{uid}", R.deform_d(outfit.near_wing_clip(), near), R.deform_group(R.PART["wing-near"], near)))
    parts.append(R.deform_group(cloth["sleeve-near"], near))
    parts.append(R.deform_group(cloth["collar"], p.body))
    parts.append(R.deform_group(cloth["hat"], p.body))
    shadow = '<ellipse cx="540" cy="1003" rx="235" ry="19" fill="#7FA4B8" opacity="0.45" stroke="none"/>'
    return shadow + "\n".join(parts)


# ---- the trail, as the game draws it (Igloo.png px, 300 per layout unit) ----------------------------
UNIT = 300.0
SQUASH = 0.42                  # ground perspective (camera ~23.6 deg up, as IglooGround)
PRINT_COLOR = "#4A7C9C"
STRIDE = 0.2 * UNIT            # along the way between prints
SPLAY = 0.04 * UNIT            # left/right foot off the way's centre
PRINT_SCALE = 1.0              # print art px -> igloo px
DASH, GAP = 0.10 * UNIT, 0.065 * UNIT
LIFT = 0.05 * UNIT             # the dashed line floats a little above the prints
RED = "#E53935"
OUTLINE = "#111111"


def sample(path, step):
    """Points (x, y, screen heading) every `step` px of ground distance along a polyline."""
    out, carry = [], 0.0
    for (x0, y0), (x1, y1) in zip(path, path[1:]):
        gx, gy = x1 - x0, (y1 - y0) / SQUASH            # ground plane distances
        seg = math.hypot(gx, gy)
        d = carry
        while d <= seg:
            u = d / seg
            out.append((x0 + (x1 - x0) * u, y0 + (y1 - y0) * u, math.atan2(gy, gx)))
            d += step
        carry = d - seg
    return out


def smooth_path(pts, per=14):
    """A rounded polyline through `pts` (quadratic corners, as routes bend in the game)."""
    out = [pts[0]]
    start = pts[0]
    for a, b in zip(pts[1:], pts[2:] + [None]):
        end = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2) if b else a
        for k in range(1, per + 1):
            u = k / per
            out.append(((1 - u) ** 2 * start[0] + 2 * u * (1 - u) * a[0] + u * u * end[0],
                        (1 - u) ** 2 * start[1] + 2 * u * (1 - u) * a[1] + u * u * end[1]))
        start = end
    return out


def length(path):
    return sum(math.hypot(b[0] - a[0], b[1] - a[1]) for a, b in zip(path, path[1:]))


def print_art():
    """One webbed penguin print, heel at the origin, toes toward +x, seen from straight above: a narrow heel
    widening into the web, whose front edge is three rounded toes with a claw nick at each tip."""
    web = ("M-6 -6 C2 -10 18 -20 30 -24 C38 -27 44 -20 40 -13 C46 -9 48 -2 44 2 C48 6 46 13 40 13 "
           "C44 20 38 27 30 24 C18 20 2 10 -6 6 C-11 3 -11 -3 -6 -6 Z")
    claws = "".join(f'<path d="M{x} {y} L{x + 7} {y + d}" stroke="{PRINT_COLOR}" stroke-width="4"/>'
                    for x, y, d in ((40, -20, -3), (46, 0, 0), (40, 20, 3)))
    return f'<path d="{web}" fill="{PRINT_COLOR}" stroke="none"/>' + claws


def world_prints(path, shown, fade):
    """The first PRINTS prints along the way; `shown` counts them in (fractional = the next appearing)."""
    out = []
    spots = sample(path, STRIDE)[:PRINTS]
    for k, (x, y, a) in enumerate(spots):
        u = R.clamp01(shown - k)
        if u <= 0:
            continue
        pop = 1.25 * smooth(u * 1.6) - 0.25 * smooth((u - 0.6) / 0.4)
        side = SPLAY if k % 2 else -SPLAY
        px, py = x - math.sin(a) * side, y + math.cos(a) * side * SQUASH
        s = PRINT_SCALE * pop
        out.append(f'<g opacity="{fade:.2f}" transform="translate({px:.1f} {py:.1f}) scale(1 {SQUASH}) '
                   f'rotate({math.degrees(a):.1f}) scale({s:.3f})">{print_art()}</g>')
        if u < 1:                                       # a glint as the print is spotted
            r = (10 + 22 * u)
            out.append(f'<g opacity="{(1 - u) * fade:.2f}" stroke="#FFFFFF" stroke-width="3" stroke-linecap="round">'
                       + "".join(f'<path d="M{px + math.cos(b) * r * 0.8:.1f} {py - 3 + math.sin(b) * r * 0.5:.1f} '
                                 f'L{px + math.cos(b) * r * 1.5:.1f} {py - 3 + math.sin(b) * r * 0.75:.1f}"/>'
                                 for b in (math.radians(v) for v in range(0, 360, 60)))
                       + '</g>')
    return "".join(out)


def world_arrow(path, run, fade):
    """Dashes along the whole way, shown up to `run` (0..1), and the arrowhead at the end."""
    if run <= 0 or fade <= 0.01:
        return ""
    total = length(path)
    shown = run * total
    out, walked, on, left = [], 0.0, True, DASH
    seg_pts = [path[0]]
    for a, b in zip(path, path[1:]):
        d = math.hypot(b[0] - a[0], b[1] - a[1])
        pos = 0.0
        while pos < d:
            take = min(left, d - pos, max(0.0, shown - walked))
            if take <= 0:
                break
            u = (pos + take) / d
            p = (a[0] + (b[0] - a[0]) * u, a[1] + (b[1] - a[1]) * u)
            if on:
                seg_pts.append(p)
            pos += take
            walked += take
            left -= take
            if left <= 1e-6:
                if on and len(seg_pts) > 1:
                    out.append(seg_pts)
                on = not on
                left = DASH if on else GAP
                seg_pts = [p]
        if walked >= shown:
            break
    if on and len(seg_pts) > 1:
        out.append(seg_pts)
    d = "".join("M" + " L".join(f"{x:.1f} {y - LIFT:.1f}" for x, y in s) for s in out)
    svg = (f'<g opacity="{fade:.2f}" fill="none" stroke-linecap="round" stroke-linejoin="round">'
           f'<path d="{d}" stroke="{OUTLINE}" stroke-width="{0.034 * UNIT + 5:.1f}"/>'
           f'<path d="{d}" stroke="{RED}" stroke-width="{0.034 * UNIT:.1f}"/>')
    if run >= 1:
        (x0, y0), (x1, y1) = path[-2], path[-1]
        a = math.degrees(math.atan2(y1 - y0, x1 - x0))
        head = 0.075 * UNIT
        chevron = f"M{-head:.1f} {-head * 0.8:.1f} L0 0 L{-head:.1f} {head * 0.8:.1f}"
        svg += (f'<g transform="translate({x1:.1f} {y1 - LIFT:.1f}) rotate({a:.1f})">'
                f'<path d="{chevron}" stroke="{OUTLINE}" stroke-width="{0.04 * UNIT + 5:.1f}"/>'
                f'<path d="{chevron}" stroke="{RED}" stroke-width="{0.04 * UNIT:.1f}"/></g>')
    return svg + "</g>"


def question_art():
    """A white "?" with a dark outline, centred on (0, 0), at full size."""
    hook = "M-9 -8 C-9 -20 9 -20 9 -8 C9 0 0 1 0 9"
    return (f'<g transform="scale(2)" fill="none" stroke-linecap="round" stroke-linejoin="round">'
            f'<path d="{hook}" stroke="{OUTLINE}" stroke-width="10"/><circle cx="0" cy="20" r="5" fill="{OUTLINE}" stroke="none"/>'
            f'<path d="{hook}" stroke="#FFFFFF" stroke-width="5.5"/><circle cx="0" cy="20" r="2.6" fill="#FFFFFF" stroke="none"/></g>')


def question_motion(u):
    """(scale, bob in igloo px, y down) of the "?" at u: 0 -> 1 over its life: pops in with an overshoot,
    then bobs (the game uses the same curve)."""
    s = 1.3 * smooth(u * 5) - 0.3 * smooth((u - 0.2) / 0.15)
    return s, -4 * math.sin(2 * math.pi * u * 1.5)


def question(x, y, u, fade):
    if u <= 0 or fade <= 0.01:
        return ""
    s, bob = question_motion(u)
    return (f'<g opacity="{fade:.2f}" transform="translate({x:.1f} {y + bob:.1f}) scale({s:.3f})">'
            f'{question_art()}</g>')


# ---- preview scenes ----------------------------------------------------------------------------------
PROPS = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../../Assets/Sprites/Props"))
IGLOO_PIVOT = (0.5095694 * 1254, (1 - 0.16507177) * 1254)
STAND = (0.430622 * 1254, (1 - 0.142743) * 1254)        # GameLayout.RoleSideStand (feet)
DOOR = (0.695375 * 1254 + 15, (1 - 0.140351) * 1254 + 20)  # just past GameLayout.RoleDoorFront: the way out
PENGUIN = 1024 / 1250 * UNIT                             # canvas width in igloo px
SNOW = (238, 246, 251, 255)
SCALE = 0.5                                              # preview px per igloo px

SCENES = {
    # the visited player went to another igloo, down and to the right
    "right": dict(view=(-80, 40, 2900, 1800), igloos=[(0, 0), (1620, 520)], hole=None, flip=False, clip=tracker,
                  way=[DOOR, (1010, 1180), (1500, 1330), (2050, 1580), (2330, 1590)]),
    # it went fishing: the way runs back past the tracker to the hole on the left
    "left": dict(view=(-1500, 40, 2900, 1800), igloos=[(0, 0)], hole=(-1020, 1460), flip=False, clip=tracker,
                 way=[DOOR, (860, 1180), (560, 1250), (40, 1300), (-760, 1440)]),
    "lost": dict(view=(-700, 40, 2000, 1500), igloos=[(0, 0)], hole=None, flip=False, clip=lost, way=None),
}


def igloo_image():
    igloo = Image.open(os.path.join(PROPS, "Igloo.png")).convert("RGBA")
    door = Image.open(os.path.join(PROPS, "IglooDoorFront.png")).convert("RGBA")
    hinge = (0.775521 * 1254, (1 - 0.231698) * 1254)
    pivot = (0.9696435 * door.width, (1 - 0.1298808) * door.height)
    igloo.alpha_composite(door, (round(hinge[0] - pivot[0]), round(hinge[1] - pivot[1])))
    return igloo


def background(sc, t):
    x, y, w, h = sc["view"]
    bg = Image.new("RGBA", (round(w * SCALE), round(h * SCALE)), SNOW)
    if sc["hole"]:
        hx, hy = sc["hole"]
        d = ImageDraw.Draw(bg)
        box = [((hx - 260 - x) * SCALE, (hy - 110 - y) * SCALE), ((hx + 260 - x) * SCALE, (hy + 110 - y) * SCALE)]
        d.ellipse(box, fill=(120, 170, 200, 255), outline=(70, 110, 140, 255), width=6)
    art = igloo_image()
    for k, (ox, oy) in enumerate(sc["igloos"]):
        im = art
        if k == 1 and sc["clip"] is tracker:
            # the igloo the player went into hops once as the arrow reaches it
            hop = I.bump(t, AHA + ARROW, AHA + ARROW + 0.45)
            sy = 1 + 0.05 * hop
            im = art.resize((round(art.width * (1 - 0.02 * hop)), round(art.height * sy)), Image.LANCZOS)
        # scaled about the base pivot, which stays at (ox, oy) + IGLOO_PIVOT
        left = ox + IGLOO_PIVOT[0] * (1 - im.width / art.width)
        top = oy + IGLOO_PIVOT[1] * (1 - im.height / art.height)
        small = im.resize((round(im.width * SCALE), round(im.height * SCALE)), Image.LANCZOS)
        bg.alpha_composite(small, (round((left - x) * SCALE), round((top - y) * SCALE)))
    return bg


def frame_svg(sc, t, cloth, uid):
    x, y, w, h = sc["view"]
    parts = []
    clip = sc["clip"]
    if sc["way"]:
        way = smooth_path(sc["way"])
        shown = max(0.0, min(PRINTS, (t - FIRST) / STEP + 1)) if t > FIRST else 0.0
        fade = 1 - smooth((t - FADE) / 0.5)
        parts.append(world_prints(way, shown, fade))
        # the dashes take over where the prints end
        start = sample(way, STRIDE)[PRINTS - 1]
        i = min(range(len(way)), key=lambda j: math.hypot(way[j][0] - start[0], way[j][1] - start[1]))
        parts.append(world_arrow(way[i:], smooth((t - AHA - 0.05) / ARROW), fade))
    # the penguin, feet on the stand, scaled to the game's size (and mirrored when the trail leads left)
    k = PENGUIN / 1024
    sx = -k if sc["flip"] else k
    inner = scene(pose(t, clip), cloth, uid).replace('<ellipse cx="540" cy="1003" rx="235" ry="19" fill="#7FA4B8" opacity="0.45" stroke="none"/>', "")
    parts.append(f'<g transform="translate({STAND[0]:.1f} {STAND[1]:.1f}) scale({sx:.5f} {k:.5f}) translate(-512 -1008)">'
                 f'<g stroke="#111111" stroke-width="7" stroke-linejoin="round" stroke-linecap="round">{inner}</g></g>')
    if clip is lost:
        u = (t - QUESTION) / (Q_FADE + 0.5 - QUESTION)
        parts.append(question(STAND[0] + 8, STAND[1] - 1.32 * UNIT, u,      # above the name
                              1 - smooth((t - Q_FADE) / 0.4)))
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{w * SCALE:.0f}" height="{h * SCALE:.0f}" '
            f'viewBox="{x} {y} {w} {h}">{"".join(parts)}</svg>')


def render_scene(work, name, sc, cloth):
    out = os.path.join(work, "frames")
    os.makedirs(out, exist_ok=True)
    n = round(LENGTH * FPS)

    def one(k):
        t = k / FPS
        path = os.path.join(out, f"{name}_{k:03d}.svg")
        open(path, "w").write(frame_svg(sc, t, cloth, f"{name}{k}"))
        subprocess.run(["magick", "-background", "none", path, path[:-4] + "_fg.png"], check=True)
        im = background(sc, t)
        im.alpha_composite(Image.open(path[:-4] + "_fg.png").convert("RGBA").resize(im.size))
        im = im.convert("RGB")
        im.save(path[:-4] + ".png")
        return im
    with ThreadPoolExecutor(8) as pool:
        ims = list(pool.map(one, range(n)))
    C.save_gif(os.path.join(work, f"tracker_{name}.gif"), ims * 2, FPS)
    return ims


# ---- sprites for the game ----------------------------------------------------------------------------
EXPORT_PPU = 600               # sprite px per layout unit (twice the igloo's 300, so they stay crisp)


def glint_art():
    """The glint as a print is spotted, at its middle size (the game scales and fades it)."""
    r = 21
    return ('<g stroke="#FFFFFF" stroke-width="3" stroke-linecap="round">'
            + "".join(f'<path d="M{math.cos(b) * r * 0.8:.1f} {math.sin(b) * r * 0.5:.1f} '
                      f'L{math.cos(b) * r * 1.5:.1f} {math.sin(b) * r * 0.75:.1f}"/>'
                      for b in (math.radians(v) for v in range(0, 360, 60)))
            + '</g>')


def dash_art():
    """One dash from (0, 0) to (DASH, 0), red with a dark outline, round caps."""
    w = 0.034 * UNIT
    d = f"M0 0 L{DASH:.1f} 0"
    return (f'<g fill="none" stroke-linecap="round"><path d="{d}" stroke="{OUTLINE}" stroke-width="{w + 5:.1f}"/>'
            f'<path d="{d}" stroke="{RED}" stroke-width="{w:.1f}"/></g>')


def arrow_art():
    """The arrowhead, tip at the origin, pointing toward +x."""
    head = 0.075 * UNIT
    chevron = f"M{-head:.1f} {-head * 0.8:.1f} L0 0 L{-head:.1f} {head * 0.8:.1f}"
    return (f'<g fill="none" stroke-linecap="round" stroke-linejoin="round">'
            f'<path d="{chevron}" stroke="{OUTLINE}" stroke-width="{0.04 * UNIT + 5:.1f}"/>'
            f'<path d="{chevron}" stroke="{RED}" stroke-width="{0.04 * UNIT:.1f}"/></g>')


# name: (art, view box in igloo px around the pivot at (0, 0))
SPRITES = {
    "TrackerPrint": (lambda: f'<g transform="scale({PRINT_SCALE})">{print_art()}</g>', (-17, -29, 72, 58)),
    "TrackerGlint": (glint_art, (-34, -18, 68, 36)),
    "TrackerDash": (dash_art, (-9, -9, DASH + 18, 18)),
    "TrackerArrow": (arrow_art, (-33, -28, 43, 56)),
    "TrackerQuestion": (question_art, (-30, -54, 60, 106)),
}


def export_sprites(out):
    """Writes each SPRITES entry as <out>/<name>.png at EXPORT_PPU and prints its size and pivot."""
    os.makedirs(out, exist_ok=True)
    k = EXPORT_PPU / UNIT
    for name, (art, (x, y, w, h)) in SPRITES.items():
        svg = os.path.join(out, name + ".svg")
        open(svg, "w").write(f'<svg xmlns="http://www.w3.org/2000/svg" width="{w * k:.0f}" height="{h * k:.0f}" '
                             f'viewBox="{x} {y} {w} {h}">{art()}</svg>')
        png = os.path.join(out, name + ".png")
        subprocess.run(["magick", "-background", "none", svg, png], check=True)
        os.remove(svg)
        print(name, f"{w * k:.0f}x{h * k:.0f}", "pivot", round(-x / w, 6), round((y + h) / h, 6), "ppu", EXPORT_PPU)


def main():
    if sys.argv[1] == "--export":
        export_sprites(sys.argv[2])
        return
    work = sys.argv[1]
    color = sys.argv[2] if len(sys.argv) > 2 else "#1E88E5"
    cloth = outfit.parts(color)
    os.makedirs(work, exist_ok=True)
    runs = {name: render_scene(work, name, sc, cloth) for name, sc in SCENES.items()}
    # all three side by side at a common height
    hgt = 420
    rows = []
    for name in SCENES:
        ims = runs[name]
        rows.append([im.resize((round(im.width * hgt / im.height), hgt), Image.LANCZOS) for im in ims])
    width = sum(r[0].width for r in rows)
    both = []
    for k in range(len(rows[0])):
        f = Image.new("RGB", (width, hgt), "white")
        x = 0
        for r in rows:
            f.paste(r[k], (x, 0))
            x += r[k].width
        both.append(f)
    C.save_gif(os.path.join(work, "tracker.gif"), both * 2, FPS)
    # key frames, cropped around the tracker at full preview size
    keys = {"right": [1.0, 1.9, 2.9, 3.4, 3.9], "left": [1.9, 3.4, 3.9], "lost": [1.2, 2.0, 3.0, 3.6]}
    crops = []
    for name, ts in keys.items():
        sc = SCENES[name]
        x, y, w, h = sc["view"]
        cx, cy = (STAND[0] - x) * SCALE, (STAND[1] - y) * SCALE
        for t in ts:
            im = runs[name][round(t * FPS)]
            c = im.crop((round(cx - 120), round(cy - 250), round(cx + 330), round(cy + 130))).resize((540, 456), Image.LANCZOS)
            ImageDraw.Draw(c).text((6, 6), f"{name} {t:.1f}s", fill=(0, 0, 0))
            crops.append(c)
    cols = 4
    sheet = Image.new("RGB", (540 * cols, 456 * math.ceil(len(crops) / cols)), "white")
    for i, c in enumerate(crops):
        sheet.paste(c, ((i % cols) * 540, (i // cols) * 456))
    sheet.save(os.path.join(work, "tracker_zoom.png"))
    print(round(LENGTH * FPS), "frames per scene at", FPS, "fps")


if __name__ == "__main__":
    main()

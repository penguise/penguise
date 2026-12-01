"""Export the belly slide (slide.py) for Unity as three clips the game chains along a route: the intro (out
of the run, the dive and one loop period on the belly), the loop (the belly pose, played by distance for as
long as the way is) and the outro (slowing down on the belly, the rise and a short settle). Intro and outro
are played by time at FPS; the loop has LOOP_FRAMES frames over one loop distance.

Every frame is drawn about a moving reference point: the feet standing, the middle of the body lying (moving
between the two with the dive's and the rise's turn), so the game moves that point along the route and turns
the sprite about PIVOT_LIFT above it to point the way it slides on screen. Renders every frame's body and
outfit layers into <work>/tmp, crops all clips to the union of their frames and packs <out>/PenguinSlide_<n>.png
and PenguinOutfitSlide_<n>.png (intro, loop, outro frames in a row, left to right, top row first, numbered
across the sheets). Writes <cs>, the clips' numbers for PenguinRunner, and prints the cell size and pivot.

Same scale as the run and idle sheets: a quarter of the 1024 canvas, imported at 312.5 pixels per unit.

usage: python -I export_slide.py <work> <out> <cs>"""
import json, math, os, sys
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import slide as S
from PIL import Image

SCALE = 0.25
MAX_SHEET = 2048
FPS = 25
LOOP_FRAMES = 24
ANCHOR = (512.0, 1008.0)           # canvas px: the sprites' feet pivot (0.5, 0.0156 of the 1024 canvas)
PIVOT_LIFT = 248.0                 # canvas px above the reference: the turn's pivot (about the lying middle)
VIEW = (ANCHOR[0] - 900, -300, 2000, 1400)


def lying_center():
    p = S.SlidePose(S.lying_channels(), 0.0, S.FAR_GONE)
    _, _, pts = S.place(p, S.LIE_TURN, 0.0)
    return (min(x for x, _ in pts) + max(x for x, _ in pts)) / 2


LIE_CX = lying_center()


def shift(part, s):
    """Canvas px the reference is ahead of the feet: 0 standing, the lying body's middle lying."""
    return (LIE_CX - ANCHOR[0]) * S.game_lying(part, s)


def ground_x(part, times):
    """Canvas px the feet have come along the ice since the clip's start, at each of `times` (ascending)."""
    out, x, t, h = [], 0.0, 0.0, 1 / 2000
    for target in times:
        while t < target - 1e-9:
            step = min(h, target - t)
            x += S.game_speed(part, t) * step
            t += step
        out.append(x)
    return out


def frame_svg(part, s, k):
    """Body and outfit layers of the clip at s, the reference at the anchor."""
    p, turn = S.game_rig(part, s)
    a = S.game_air(part, s)
    if part == "intro" and S.T_PREP + s < S.T_DIVE:
        tf = ""
    elif a is not None:
        tf = S.place_air(p, turn, 0.0, *a)[0]
    else:
        tf = S.place(p, turn, 0.0)[0]
    b, c = S.layers(p, k)
    back = f"translate({-shift(part, s):.3f} 0)"
    return [f'<g transform="{back}"><g transform="{tf}">{layer}</g></g>' for layer in (b, c)]


def main():
    work, out, cs = sys.argv[1], sys.argv[2], sys.argv[3]
    tmp = os.path.join(work, "tmp")
    os.makedirs(tmp, exist_ok=True)
    os.makedirs(out, exist_ok=True)
    shot = S.Shot()                                 # sets the run's last pose the prep starts from
    last = max(k for k in range(shot.n) if k / S.FPS < S.T_PREP)
    run_end = int(shot.xs[last] / shot.cycle_px * 16) % 16
    n_in = int(round(S.INTRO * FPS)) + 1            # the last intro frame is the loop's first pose
    n_out = int(round(S.OUTRO * FPS)) + 1
    clips = [("intro", [k / FPS for k in range(n_in - 1)]),
             ("loop", [k * S.LOOP / LOOP_FRAMES for k in range(LOOP_FRAMES)]),
             ("outro", [k / FPS for k in range(n_out)])]
    jobs = [(part, s) for part, times in clips for s in times]
    n = len(jobs)

    def one(k):
        part, s = jobs[k]
        for layer, svg in zip("bc", frame_svg(part, s, k)):
            S.render(svg, os.path.join(tmp, f"slide_{k:03d}_{layer}.png"), VIEW, SCALE)
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(one, range(n)))

    ims = {layer: [Image.open(os.path.join(tmp, f"slide_{k:03d}_{layer}.png")) for k in range(n)] for layer in "bc"}
    boxes = [im.getbbox() for layer in "bc" for im in ims[layer]]
    x0 = min(b[0] for b in boxes) - 2
    y0 = min(b[1] for b in boxes) - 2
    x1 = max(b[2] for b in boxes) + 2
    y1 = max(b[3] for b in boxes) + 2
    w, h = x1 - x0, y1 - y0
    cols, rows = MAX_SHEET // w, MAX_SHEET // h
    per = cols * rows
    sheets = math.ceil(n / per)
    for name in os.listdir(out):
        if name.startswith(("PenguinSlide_", "PenguinOutfitSlide_")) and name.endswith(".png"):
            os.remove(os.path.join(out, name))
    for layer, prefix in (("b", "PenguinSlide"), ("c", "PenguinOutfitSlide")):
        for s in range(sheets):
            count = min(per, n - s * per)
            r = math.ceil(count / cols)
            im = Image.new("RGBA", (min(count, cols) * w, r * h))
            for j in range(count):
                im.paste(ims[layer][s * per + j].crop((x0, y0, x1, y1)), ((j % cols) * w, (j // cols) * h))
            im.save(os.path.join(out, f"{prefix}_{s}.png"))
    px = (ANCHOR[0] - VIEW[0]) * SCALE
    py = (ANCHOR[1] - VIEW[1]) * SCALE

    def numbers(part, times):
        xs = ground_x(part, times)
        d = [(xs[k] + shift(part, times[k])) / S.UNIT for k in range(len(times))]
        # from the clip's first reference (the outro starts lying: its reference is the body's middle)
        return [x - d[0] for x in d], [S.game_lying(part, s) for s in times]
    in_times = [k / FPS for k in range(n_in)]
    out_times = [k / FPS for k in range(n_out)]
    in_dist, in_lying = numbers("intro", in_times)
    out_dist, out_lying = numbers("outro", out_times)
    info = dict(cell=[w, h], cols=cols, rows=rows, frames=n, sheets=sheets,
                pivot=[round((px - x0) / w, 6), round((y1 - py) / h, 6)], fps=FPS,
                intro_frames=n_in - 1, loop_frames=LOOP_FRAMES, outro_frames=n_out,
                intro_length=in_dist[-1], outro_length=out_dist[-1], loop_distance=S.LOOP_PX / S.UNIT,
                slide_speed=S.SLIDE_SPEED / S.UNIT, run_end_frame=run_end, pivot_lift=PIVOT_LIFT / S.UNIT)
    json.dump(dict(info, intro_distance=in_dist, outro_distance=out_dist), open(os.path.join(work, "slide_import.json"), "w"),
              indent=1)
    floats = lambda v: ", ".join(f"{x:.5f}f" for x in v)
    open(cs, "w", encoding="utf-8", newline="\n").write(f"""// Generated by Tools/ArtGen/penguin/export_slide.py from slide.py; do not edit by hand.
// The belly slide (PenguinSlide/PenguinOutfitSlide sheets) as three clips chained along a route: the intro
// (out of the run, the dive, one loop period on the belly) and the outro (slowing down on the belly, the rise,
// a short settle) are played by time; the loop between them by distance, for as long as the way is. Every
// frame is drawn about a reference point: the feet standing, the middle of the body lying.
public static class PenguinSlideClip
{{
    public const float FramesPerSecond = {FPS}f;
    // Sprite indices: intro frames first, then the loop's, then the outro's.
    public const int IntroFrames = {n_in - 1};
    public const int LoopFrames = {LOOP_FRAMES};
    public const int OutroFrames = {n_out};
    public const int Frames = IntroFrames + LoopFrames + OutroFrames;
    public const float IntroSeconds = {S.INTRO:.5f}f;
    public const float OutroSeconds = {S.OUTRO:.5f}f;
    // Ground distance (units) the reference covers over the intro and the outro, and over one loop.
    public const float IntroLength = {in_dist[-1]:.5f}f;
    public const float OutroLength = {out_dist[-1]:.5f}f;
    public const float LoopDistance = {S.LOOP_PX / S.UNIT:.5f}f;
    // Ground speed on the belly between the intro and the outro (units/s), and the run speed the intro
    // starts from.
    public const float SlideSpeed = {S.SLIDE_SPEED / S.UNIT:.5f}f;
    public const float RunSpeed = {S.RUN_SPEED / S.UNIT:.5f}f;
    // The run frame (PenguinRun_NN) the intro's first frame comes out of.
    public const int RunEndFrame = {run_end};
    // Height above the reference of the point the sprite turns about to point the way it slides (units).
    public const float PivotLift = {PIVOT_LIFT / S.UNIT:.5f}f;

    // Per intro frame (and the loop's first pose after it): ground distance of the reference from the
    // intro's start (units) and 0 standing .. 1 lying.
    public static readonly float[] IntroDistance = {{ {floats(in_dist)} }};
    public static readonly float[] IntroLying = {{ {floats(in_lying)} }};
    // Per outro frame: the same from the outro's start.
    public static readonly float[] OutroDistance = {{ {floats(out_dist)} }};
    public static readonly float[] OutroLying = {{ {floats(out_lying)} }};
}}
""")
    print(json.dumps(info, indent=1))


if __name__ == "__main__":
    main()

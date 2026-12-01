"""Export the role action previews (watchman, trapper, slip, detective, lookout, tracker and its lost clip, cleaner, framer, plunge) for
Unity as body and outfit sheets, so the Game scene can play them as night actions (GameLayout's Visit Action).

Every clip is rendered twice on a transparent background: once with the white outfit and once without it.
The body layer is the render without the outfit; the outfit layer keeps the dressed render only where the
two differ (so props drawn over the outfit stay in the body layer). Ground shadows are left out (the game
has none). Each clip is cropped to the union of its frames and packed into <out>/Role<Clip>_<n>.png and
RoleOutfit<Clip>_<n>.png (left to right, top row first, numbered across the sheets).

Same scale as the run and idle sheets: a quarter of the 1024 canvas, imported at 312.5 pixels per unit, the
feet pivot at canvas (512, 1008). Prints each clip's cell size, frame count and pivot as JSON and writes it
to <work>/roles_import.json.

usage: python -I export_roles.py <work> <out> [clip ...]"""
import json, math, os, re, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import outfit
import watchman, trapper, slip, detective, lookout, tracker, cleaner, framer, plunge
import slide as SL
from PIL import Image, ImageChops

SCALE = 0.25
MAX_SHEET = 2048
FPS = 20
ANCHOR = (512.0, 1008.0)
VIEW = (-1500, -900, 4200, 2400)   # canvas px around every clip: the slip's run in, the paint on the door, the hole
SHADOW = re.compile(r'<ellipse[^>]*fill="#(?:7FA4B8|5F8FAA)"[^>]*/>')

CLIPS = {
    "Watchman": (lambda t, c, u: watchman.scene(watchman.pose(watchman.watchman, t), c, u), watchman.BREATH),
    "Startle": (lambda t, c, u: watchman.scene(watchman.pose(watchman.startle, t), c, u), watchman.STARTLE),
    "Trapper": (lambda t, c, u: trapper.scene(trapper.pose(t), c, u), trapper.LENGTH),
    # from the moment the front foot lands on the peel: the game's run brings the victim there
    "TrapSlip": (lambda t, c, u: slip.scene(slip.RUN + t, c, u), slip.LENGTH - slip.RUN),
    "Detective": (lambda t, c, u: detective.scene(detective.pose(t), c, u), detective.LENGTH),
    "Lookout": (lambda t, c, u: lookout.scene(lookout.pose(t), c, u), lookout.LENGTH),
    "Tracker": (lambda t, c, u: tracker.scene(tracker.pose(t), c, u), tracker.LENGTH),
    "TrackerLost": (lambda t, c, u: tracker.scene(tracker.pose(t, tracker.lost), c, u), tracker.LENGTH),
    "Cleaner": (lambda t, c, u: cleaner.scene(cleaner.pose(t), c, u, t), cleaner.LENGTH),
    "Framer": (lambda t, c, u: framer.scene(framer.pose(t), c, u, t), framer.LENGTH),
    "Plunge": (lambda t, c, u: plunge.scene(t, c, u), plunge.LENGTH),
}


def render(inner, png):
    path = png[:-4] + ".svg"
    open(path, "w").write(SL.svg_wrap(SHADOW.sub("", inner), VIEW, SCALE))
    subprocess.run(["magick", "-background", "none", path, png], check=True)


def split(dressed, bare):
    """(body, outfit): the bare render, and the dressed one only where the two differ."""
    diff = ImageChops.difference(dressed, bare).convert("L").point(lambda v: 255 if v > 3 else 0)
    alpha = ImageChops.difference(dressed.getchannel("A"), bare.getchannel("A")).point(lambda v: 255 if v > 3 else 0)
    keep = ImageChops.lighter(diff, alpha)
    cloth = dressed.copy()
    cloth.putalpha(ImageChops.multiply(dressed.getchannel("A"), keep))
    return bare, cloth


def export(name, work, out, pool):
    fn, length = CLIPS[name]
    tmp = os.path.join(work, "tmp", name)
    os.makedirs(tmp, exist_ok=True)
    white = outfit.parts("#FFFFFF")
    empty = {k: "" for k in white}
    n = round(length * FPS)

    def one(k):
        t = k / FPS
        render(fn(t, white, f"{name}a{k}"), os.path.join(tmp, f"{k:03d}_a.png"))
        render(fn(t, empty, f"{name}b{k}"), os.path.join(tmp, f"{k:03d}_b.png"))
    list(pool.map(one, range(n)))
    layers = [split(Image.open(os.path.join(tmp, f"{k:03d}_a.png")).convert("RGBA"),
                    Image.open(os.path.join(tmp, f"{k:03d}_b.png")).convert("RGBA")) for k in range(n)]
    boxes = [b for pair in layers for im in pair for b in [im.getbbox()] if b]
    x0 = min(b[0] for b in boxes) - 2
    y0 = min(b[1] for b in boxes) - 2
    x1 = max(b[2] for b in boxes) + 2
    y1 = max(b[3] for b in boxes) + 2
    w, h = x1 - x0, y1 - y0
    cols, rows = max(1, MAX_SHEET // w), max(1, MAX_SHEET // h)
    per = cols * rows
    sheets = math.ceil(n / per)
    for f in os.listdir(out):
        if re.match(rf"Role(Outfit)?{name}_\d+\.png$", f):
            os.remove(os.path.join(out, f))
    for li, prefix in ((0, f"Role{name}"), (1, f"RoleOutfit{name}")):
        for s in range(sheets):
            count = min(per, n - s * per)
            im = Image.new("RGBA", (min(count, cols) * w, math.ceil(count / cols) * h))
            for j in range(count):
                im.paste(layers[s * per + j][li].crop((x0, y0, x1, y1)), ((j % cols) * w, (j // cols) * h))
            im.save(os.path.join(out, f"{prefix}_{s}.png"))
    px = (ANCHOR[0] - VIEW[0]) * SCALE
    py = (ANCHOR[1] - VIEW[1]) * SCALE
    return dict(cell=[w, h], cols=cols, frames=n, sheets=sheets, fps=FPS,
                pivot=[round((px - x0) / w, 6), round((y1 - py) / h, 6)])


# Props left behind by a clip, as single sprites with the clip's pivot (placed where the clip plays): the
# trapper's peel on the snow, as in trapper.py's last frame.
PROPS = {
    "TrapPeel": lambda: trapper.peel(trapper.pose(trapper.LENGTH - 1 / FPS), trapper.pose(trapper.LENGTH - 1 / FPS).c),
}


def export_prop(name, work, out):
    tmp = os.path.join(work, "tmp")
    os.makedirs(tmp, exist_ok=True)
    png = os.path.join(tmp, f"{name}.png")
    render(PROPS[name](), png)
    im = Image.open(png).convert("RGBA")
    x0, y0, x1, y1 = im.getbbox()
    x0, y0, x1, y1 = x0 - 2, y0 - 2, x1 + 2, y1 + 2
    im.crop((x0, y0, x1, y1)).save(os.path.join(out, f"Role{name}.png"))
    px = (ANCHOR[0] - VIEW[0]) * SCALE
    py = (ANCHOR[1] - VIEW[1]) * SCALE
    w, h = x1 - x0, y1 - y0
    return dict(cell=[w, h], frames=1, pivot=[round((px - x0) / w, 6), round((y1 - py) / h, 6)])


def main():
    work, out = sys.argv[1], sys.argv[2]
    names = sys.argv[3:] or list(CLIPS) + list(PROPS)
    os.makedirs(out, exist_ok=True)
    path = os.path.join(work, "roles_import.json")
    info = json.load(open(path)) if os.path.exists(path) else {}
    with ThreadPoolExecutor(8) as pool:
        for name in names:
            info[name] = export_prop(name, work, out) if name in PROPS else export(name, work, out, pool)
            print(name, json.dumps(info[name]), flush=True)
    json.dump(info, open(path, "w"), indent=1)


if __name__ == "__main__":
    main()

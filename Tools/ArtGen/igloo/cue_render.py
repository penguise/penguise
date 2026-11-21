"""Shared renderer for the igloo night-cue previews (preview_steal.py, preview_poison.py): composes the igloo
with window panes, moves it about its base pivot, lights it for night like preview_action.py, lays unlit
effects on top, and writes day/night/side-by-side GIFs, a key-frame sheet and a timeline of the curves.

A cue is a function of t (seconds since the visitor went in) returning a Frame."""
import math, os, subprocess
from dataclasses import dataclass, field
import igloo as g
import preview_action as pa
from PIL import Image, ImageChops, ImageDraw, ImageFilter

W = g.W_CANVAS
PIVOT = pa.PIVOT
FPS = pa.FPS
LEAD = pa.LEAD
S = pa.S
WINDOW = g.proj(g.dome(*g.find_window()))
APEX = g.proj(g.dome(0.0, 90.0))
CROP = (60, 0, 1200, 1100)


@dataclass
class Frame:
    panes: list = field(default_factory=list)     # (RGBA full-canvas image, alpha 0..1) over the igloo art
    tilt: float = 0.0                              # deg, about the base pivot
    squash: float = 0.0                            # vertical squash (the dome bulges sideways by half)
    lift: float = 0.0                              # canvas px
    lights: list = field(default_factory=list)     # (canvas point on the igloo, rgb, strength, radius scale)
    fx: Image.Image = None                         # unlit effects, full canvas at preview scale (not moved)
    curves: dict = field(default_factory=dict)     # name -> value, for the timeline


def svg_png(svg, png, density=None):
    with open(png[:-4] + ".svg", "w") as f:
        f.write(svg)
    cmd = ["magick", "-background", "none"] + (["-density", str(density)] if density else []) + [png[:-4] + ".svg", png]
    subprocess.run(cmd, check=True)
    return Image.open(png).convert("RGBA")


def with_alpha(img, a):
    out = img.copy()
    out.putalpha(out.getchannel("A").point(lambda v: int(v * a)))
    return out


def soft_spot(size, rgba, blur):
    """A soft round spot (preview px) for glows drawn into fx or pane layers."""
    n = int(size + 4 * blur) + 2
    im = Image.new("RGBA", (n, n))
    d = ImageDraw.Draw(im)
    c = n / 2
    d.ellipse((c - size / 2, c - size / 2, c + size / 2, c + size / 2), fill=rgba)
    return im.filter(ImageFilter.GaussianBlur(blur)) if blur else im


def light_map(size, lights):
    lm = Image.new("RGB", size, tuple(int(255 * c) for c in pa.NIGHT_AMBIENT))
    base = pa.falloff()
    for (x, y), color, strength, radius in lights:
        if strength <= 0.01:
            continue
        f = base if radius == 1 else base.resize((max(1, int(base.width * radius)),) * 2, Image.BILINEAR)
        glow = Image.merge("RGB", [f.point(lambda v, c=c: min(255, int(v * c * strength))) for c in color])
        layer = Image.new("RGB", size)
        layer.paste(glow, (int(x - f.width / 2), int(y - f.height / 2)))
        lm = ImageChops.add(lm, layer)
    return lm


def run(work, name, stay, body, cue, keys, curves):
    """keys: (seconds, label) for the sheet; curves: (name, rgb, scale, baseline y) for the timeline."""
    crop = tuple(int(c * S) for c in CROP)
    size = (int(W * S), int(W * S))
    bg_day = Image.new("RGBA", size, (232, 242, 250, 255))
    total = stay + 2 * LEAD
    day_frames, night_frames, log = [], [], []
    for i in range(int(total * FPS)):
        t = i / FPS - LEAD
        fr = cue(t)
        log.append((t, fr.curves))
        layer = body.copy()
        for pane, a in fr.panes:
            if a > 0.004:
                layer.alpha_composite(with_alpha(pane, min(1.0, a)))
        moved, (ox, oy, cos, sin, sx, sy) = pa.place(layer, fr.tilt, fr.squash, fr.lift, S)

        def moved_point(p):
            dx, dy = p[0] - PIVOT[0], p[1] - PIVOT[1]
            return ox + cos * sx * dx - sin * sy * dy, oy + sin * sx * dx + cos * sy * dy
        day = bg_day.copy()
        day.alpha_composite(moved)
        lights = [(moved_point(p), c, s, r) for p, c, s, r in fr.lights]
        night = ImageChops.multiply(day.convert("RGB"), light_map(size, lights)).convert("RGBA")
        if fr.fx is not None:
            day.alpha_composite(fr.fx)
            night.alpha_composite(fr.fx)
        day_frames.append(day.crop(crop).convert("RGB"))
        night_frames.append(night.crop(crop).convert("RGB"))
    ms = int(1000 / FPS)

    def gif(fname, frames):
        frames[0].save(os.path.join(work, fname), save_all=True, append_images=frames[1:], duration=ms, loop=0)
    gif(f"{name}_day.gif", day_frames)
    gif(f"{name}_night.gif", night_frames)
    both = []
    for d, n in zip(day_frames, night_frames):
        f = Image.new("RGB", (d.width * 2 + 8, d.height), (255, 255, 255))
        f.paste(d, (0, 0))
        f.paste(n, (d.width + 8, 0))
        both.append(f)
    gif(f"{name}.gif", both)

    tw, th = day_frames[0].width // 2, day_frames[0].height // 2
    sheet = Image.new("RGB", (tw * len(keys), th * 2 + 18), (255, 255, 255))
    sd = ImageDraw.Draw(sheet)
    for j, (kt, label) in enumerate(keys):
        idx = min(len(day_frames) - 1, int(round((kt + LEAD) * FPS)))
        sheet.paste(day_frames[idx].resize((tw, th)), (j * tw, 0))
        sheet.paste(night_frames[idx].resize((tw, th)), (j * tw, th))
        both[idx].save(os.path.join(work, f"{name}_key{j}.png"))
        sd.text((j * tw + 4, th * 2 + 3), f"{kt:.2f}s {label}", fill=(60, 60, 60))
    sheet.save(os.path.join(work, f"{name}_sheet.png"))

    tw, th = 900, 260
    img = Image.new("RGB", (tw, th), (255, 255, 255))
    d = ImageDraw.Draw(img)
    x = lambda t: 20 + (t + LEAD) / total * (tw - 40)
    d.rectangle((x(0), 0, x(stay), th), fill=(238, 238, 238))
    for k, (cname, rgb, scale, base) in enumerate(curves):
        d.line([(x(t), base - scale * c.get(cname, 0.0)) for t, c in log], fill=rgb, width=2)
        d.text((24 + 110 * k, 4), cname, fill=rgb)
    for s in range(int(math.ceil(total))):
        d.text((x(s - LEAD) + 2, th - 14), f"{s - LEAD:.1f}s", fill=(80, 80, 80))
    img.save(os.path.join(work, f"{name}_timeline.png"))
    print(name, len(day_frames), "frames at", FPS, "fps;", f"stay {stay:.1f} s")

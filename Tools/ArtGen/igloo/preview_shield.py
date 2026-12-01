"""Preview of the Shieldbearer's night shield, seen on its own igloo (the Shieldbearer stays home; no visitor): a
shield badge pops up over the dome, then a pale ice bubble rises from the ground around the whole igloo,
its leading edge bright; the igloo braces once as the bubble closes, light sweeps across the bubble while
it holds, and at the end bubble and badge fade (the shield lasts the night; the preview compresses it).

Usage: python -I preview_shield.py <work> [seconds]

Writes to <work>: shield_day.gif, shield_night.gif, shield.gif (both side by side), shield_sheet.png (key
frames, day over night) and the SVGs it renders (shield_badge.svg, shield_bubble.svg). The night look
approximates the game's lighting like preview_action.py; the bubble and badge are drawn unlit (emissive).
"""
import math, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import igloo as g
import preview_action as pa
import preview_heal as ph
from PIL import Image, ImageChops, ImageDraw

W = g.W_CANVAS
PIVOT = pa.PIVOT
FPS = pa.FPS
LEAD = pa.LEAD
S = pa.S
CROP = (0, 0, W, 1210)          # canvas region: the whole bubble and the badge above it

APEX = ph.APEX                  # top of the dome, canvas px
BUBBLE = (634.0, 1040.0, 590.0, 850.0, 125.0)   # centre x, ground y, half width, height, ground half depth
BADGE_Y = 112.0                 # badge centre, canvas px (above the bubble's top)
BADGE_PX = 150                  # badge size, canvas px


def smoothstep(a, b, t):
    return ph.smoothstep(a, b, t)


# ---- timeline (authored for a 4 s stay, scaled to the actual one) -----------------------------------
def times(stay):
    k = stay / 4.0
    return dict(badge=0.15 * k, rise=(0.45 * k, 1.15 * k), sweeps=[1.55 * k, 2.55 * k], fade=(3.15 * k, 3.8 * k))


def badge_state(t, tl):
    """(scale, alpha, bob px) of the badge."""
    u = t - tl["badge"]
    if u < 0:
        return 0.0, 0.0, 0.0
    pop = min(1.0, u / 0.18)
    sc = pop * (1.25 - 0.25 * smoothstep(0.18, 0.4, u))           # overshoot, then settle
    a = 1 - smoothstep(tl["fade"][0] + 0.1, tl["fade"][1], t)
    return sc, a, 10 * math.sin(2 * math.pi * 0.7 * u)


def bubble_state(t, tl):
    """(rise 0..1, alpha) of the bubble."""
    r0, r1 = tl["rise"]
    rise = smoothstep(r0, r1, t)
    a = 1 - smoothstep(*tl["fade"], t)
    return rise, a


def body_shape(t, tl):
    """(sx, sy, lift): the igloo braces (squats a little) as the bubble closes over it, and settles."""
    u = t - tl["rise"][1]
    if u < -0.15 or u > 0.6:
        return 1.0, 1.0, 0.0
    sq = 0.03 * math.exp(-((u - 0.0) / 0.09) ** 2) - 0.012 * math.exp(-((u - 0.25) / 0.1) ** 2)
    return 1 + sq / 2, 1 - sq, 0.0


# ---- drawings ----------------------------------------------------------------------------------------
def badge_svg(size=100):
    """A rounded heater shield in ice blue with a white rim and a snowflake."""
    shield = "M50 6 C66 14 80 16 90 16 C90 52 78 78 50 94 C22 78 10 52 10 16 C20 16 34 14 50 6 Z"
    inner = "M50 16 C62 22 72 24 80 24 C79 52 69 71 50 83 C31 71 21 52 20 24 C28 24 38 22 50 16 Z"
    flake = []
    for i in range(3):
        a = math.radians(90 + i * 60)
        dx, dy = 20 * math.cos(a), 20 * math.sin(a)
        flake.append(f"M{50 - dx:.1f} {50 - dy:.1f} L{50 + dx:.1f} {50 + dy:.1f}")
        for s in (-1, 1):
            ex, ey = 50 + s * dx * 0.6, 50 + s * dy * 0.6
            for b in (-1, 1):
                ba = a + b * math.radians(40) + (math.pi if s < 0 else 0)
                flake.append(f"M{ex:.1f} {ey:.1f} L{ex + 8 * math.cos(ba):.1f} {ey + 8 * math.sin(ba):.1f}")
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 100 100">'
            f'<path d="{shield}" fill="#4FC3F7" stroke="#1B4F72" stroke-width="5" stroke-linejoin="round"/>'
            f'<path d="{inner}" fill="#8FDCFB" stroke="#FFFFFF" stroke-width="4" stroke-linejoin="round"/>'
            f'<path d="{" ".join(flake)}" stroke="#FFFFFF" stroke-width="5" stroke-linecap="round" fill="none"/>'
            f'<path d="M27 28 C28 42 32 52 38 60" stroke="#E6F8FF" stroke-width="4" stroke-linecap="round" fill="none"/>'
            '</svg>')


def bubble_path():
    cx, gy, rx, h, rz = BUBBLE
    # the dome: half an ellipse over the ground ellipse's back half
    return (f"M{cx - rx:.1f} {gy:.1f} C{cx - rx:.1f} {gy - h * 0.75:.1f} {cx - rx * 0.55:.1f} {gy - h:.1f} {cx:.1f} {gy - h:.1f} "
            f"C{cx + rx * 0.55:.1f} {gy - h:.1f} {cx + rx:.1f} {gy - h * 0.75:.1f} {cx + rx:.1f} {gy:.1f} "
            f"A{rx:.1f} {rz:.1f} 0 0 1 {cx - rx:.1f} {gy:.1f} Z")


def bubble_svg():
    """The full bubble on the canvas: a pale fill, meridians and a bright rim (alpha comes from the fill)."""
    cx, gy, rx, h, rz = BUBBLE
    d = bubble_path()
    lines = []
    for f in (-0.55, 0.0, 0.55):                               # meridians: arcs from ground to top
        x = cx + f * rx
        lines.append(f'<path d="M{x:.1f} {gy + rz * math.sqrt(max(0, 1 - f * f)) * 0.95:.1f} '
                     f'C{x:.1f} {gy - h * 0.7:.1f} {cx + f * rx * 0.45:.1f} {gy - h * 0.98:.1f} {cx:.1f} {gy - h:.1f}" '
                     f'fill="none" stroke="#E8FAFF" stroke-width="5" opacity="0.55"/>')
    for k in (0.35, 0.68):                                     # parallels
        yy = gy - h * k
        half = rx * math.sqrt(max(0.0, 1 - k ** 1.6))
        lines.append(f'<path d="M{cx - half:.1f} {yy:.1f} A{half:.1f} {rz * (1 - k):.1f} 0 0 0 {cx + half:.1f} {yy:.1f}" '
                     f'fill="none" stroke="#E8FAFF" stroke-width="5" opacity="0.5"/>')
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{W}" viewBox="0 0 {W} {W}">'
            f'<path d="{d}" fill="#8FD6F5" fill-opacity="0.3" stroke="none"/>{"".join(lines)}'
            f'<path d="{d}" fill="none" stroke="#4FB3DE" stroke-width="12"/>'
            f'<path d="{d}" fill="none" stroke="#F2FCFF" stroke-width="4"/>'
            f'<path d="M{cx - rx * 0.78:.1f} {gy - h * 0.45:.1f} C{cx - rx * 0.7:.1f} {gy - h * 0.8:.1f} '
            f'{cx - rx * 0.35:.1f} {gy - h * 0.95:.1f} {cx - rx * 0.1:.1f} {gy - h * 0.97:.1f}" fill="none" '
            f'stroke="#FFFFFF" stroke-width="14" stroke-linecap="round" opacity="0.8"/>'
            '</svg>')


def bubble_layer(full, size, t, tl):
    """The bubble revealed from the ground up to the rise level, a bright band at the edge, sweeps of light."""
    rise, alpha = bubble_state(t, tl)
    if rise <= 0.001 or alpha <= 0.004:
        return None
    cx, gy, rx, h, rz = BUBBLE
    top = (gy - h) - 20
    level = (gy + rz + 10) - (gy + rz + 10 - top) * rise        # canvas y the bubble has risen to
    w, hh = full.size
    mask = Image.new("L", full.size, 0)
    md = ImageDraw.Draw(mask)
    md.rectangle((0, level * S, w, hh), fill=255)
    lay = full.copy()
    lay.putalpha(ImageChops.multiply(lay.getchannel("A"), mask))
    inside = Image.new("L", full.size, 0)                        # the bubble's silhouette (for clipping glows)
    ImageDraw.Draw(inside).polygon(
        [(S * (cx + rx * math.cos(a)), S * (gy - h * math.sin(a))) for a in [i * math.pi / 60 for i in range(61)]]
        + [(S * (cx - rx * math.cos(a)), S * (gy + rz * math.sin(a))) for a in [i * math.pi / 60 for i in range(61)]],
        fill=255)
    glow = Image.new("RGBA", full.size, (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    if rise < 1:                                                 # the rising edge
        gd.rectangle((0, level * S - 7, w, level * S + 7), fill=(240, 252, 255, 220))
    for at in tl["sweeps"]:                                      # a diagonal band of light sweeping across
        u = (t - at) / 0.6
        if 0 <= u <= 1:
            x = (cx - rx - 200) + (2 * rx + 400) * u
            band = [(S * (x - 50), S * (gy + rz)), (S * (x + 30), S * (gy + rz)), (S * (x + 230), S * (gy - h)),
                    (S * (x + 150), S * (gy - h))]
            gd.polygon(band, fill=(255, 255, 255, int(120 * math.sin(math.pi * u))))
    glow.putalpha(ImageChops.multiply(glow.getchannel("A"), ImageChops.multiply(inside, mask)))
    lay.alpha_composite(glow)
    if alpha < 1:
        lay.putalpha(lay.getchannel("A").point(lambda v: int(v * alpha)))
    return lay


def badge_layer(sprite, size, t, tl):
    sc, a, bob = badge_state(t, tl)
    if sc <= 0.01 or a <= 0.004:
        return None
    n = max(1, int(BADGE_PX * sc * S))
    spr = sprite.resize((n, n), Image.LANCZOS)
    if a < 1:
        spr.putalpha(spr.getchannel("A").point(lambda v: int(v * a)))
    layer = Image.new("RGBA", size)
    layer.alpha_composite(spr, (int(APEX[0] * S - n / 2), int((BADGE_Y + bob) * S - n / 2)))
    return layer


def main():
    work = sys.argv[1]
    stay = float(sys.argv[2]) if len(sys.argv) > 2 else 4.0
    os.makedirs(work, exist_ok=True)
    tl = times(stay)
    body = ph.svg_png(g.build(0.0), os.path.join(work, "igloo_full.png"))
    badge = ph.svg_png(badge_svg(), os.path.join(work, "shield_badge.png"), 192)
    bubble_full = ph.svg_png(bubble_svg(), os.path.join(work, "shield_bubble.png"))
    size = (int(W * S), int(W * S))
    bubble_full = bubble_full.resize(size, Image.LANCZOS)
    crop = tuple(int(c * S) for c in CROP)
    bg_day = Image.new("RGBA", size, (232, 242, 250, 255))
    total = stay + 2 * LEAD
    frames_day, frames_night = [], []
    for i in range(int(total * FPS)):
        t = i / FPS - LEAD
        sx, sy, lift = body_shape(t, tl)
        moved, (ox, oy) = ph.place(body, sx, sy, lift, S)
        day = bg_day.copy()
        day.alpha_composite(moved)
        wc = (ox + sx * (ph.WINDOW[0] - PIVOT[0]) * S, oy + sy * (ph.WINDOW[1] - PIVOT[1]) * S)
        night = ImageChops.multiply(day.convert("RGB"), ph.light_map(size, wc, 1.0, 0.0)).convert("RGBA")
        for lay in (bubble_layer(bubble_full, size, t, tl), badge_layer(badge, size, t, tl)):
            if lay is not None:
                day.alpha_composite(lay)
                night.alpha_composite(lay)
        frames_day.append(day.crop(crop).convert("RGB"))
        frames_night.append(night.crop(crop).convert("RGB"))
    ms = int(1000 / FPS)

    def gif(name, frames):
        frames[0].save(os.path.join(work, name), save_all=True, append_images=frames[1:], duration=ms, loop=0)
    gif("shield_day.gif", frames_day)
    gif("shield_night.gif", frames_night)
    both = []
    for d, n in zip(frames_day, frames_night):
        f = Image.new("RGB", (d.width * 2 + 8, d.height), (255, 255, 255))
        f.paste(d, (0, 0))
        f.paste(n, (d.width + 8, 0))
        both.append(f)
    gif("shield.gif", both)

    keys = [0.1, tl["badge"] + 0.2, sum(tl["rise"]) / 2, tl["rise"][1] + 0.05, tl["sweeps"][0] + 0.3,
            tl["fade"][0] + 0.3, stay + 0.3]
    tw, th = frames_night[0].width // 2, frames_night[0].height // 2
    sheet = Image.new("RGB", (tw * len(keys), th * 2 + 18), (255, 255, 255))
    sd = ImageDraw.Draw(sheet)
    for j, kt in enumerate(keys):
        idx = min(len(frames_day) - 1, int(round((kt + LEAD) * FPS)))
        sheet.paste(frames_day[idx].resize((tw, th)), (j * tw, 0))
        sheet.paste(frames_night[idx].resize((tw, th)), (j * tw, th))
        sd.text((j * tw + 4, th * 2 + 3), f"{kt:.2f}s", fill=(60, 60, 60))
    sheet.save(os.path.join(work, "shield_sheet.png"))
    print(len(frames_day), "frames at", FPS, "fps;", f"stay {stay:.1f} s")


if __name__ == "__main__":
    main()

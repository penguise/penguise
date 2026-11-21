"""Preview of the night theft seen from outside an igloo while the thief is inside: quiet and sneaky, the
opposite of the knock-out's noise. The warm lamp is turned down (a smooth fade, not a flicker); a small
flashlight spot wanders around the dark window, stopping now and then; the igloo barely moves, just a few
tiptoe creaks; then a glint at the window, and a fish with a "-1" floats up from the dome and drifts away
(a fish left the inventory); the lamp comes back.

Usage: python -I preview_steal.py <work> [seconds]

Writes to <work>: steal_day.gif, steal_night.gif, steal.gif (both side by side), steal_sheet.png and
steal_key*.png (key frames), steal_timeline.png (lamp, flashlight and creak curves), and steal_fish.png
(the "-1" sprite). Night lighting approximates the game like preview_action.py; the "-1" is unlit.
"""
import math, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "penguin"))
import igloo as g
import cue_render as cr
from cue_render import Frame, S, W, WINDOW, APEX
from PIL import Image, ImageDraw, ImageFilter

FLASH_LIGHT = (1.0, 0.95, 0.72)
SPOT = (19, 25)               # flashlight spot semi-axes (canvas px), oval like the window seen at an angle
SPOT_BLUR = 5                 # its soft edge (canvas px)
# How far the spot wanders from the window centre (canvas px, x/y). The spot stays inside the window hole,
# so the game needs no mask (export_igloo.py checks it).
WINDOW_REACH = (16, 26)
FISH_WIDTH = 297              # the "-1" sprite's drawn width at full size (canvas px)
GLINT = 70                    # glint size, tip to tip (canvas px)


def times(stay):
    k = stay / 4.0
    return dict(k=k, dim=(0.3 * k, 0.9 * k), torch=(1.0 * k, 3.0 * k), creaks=[1.35 * k, 1.95 * k, 2.55 * k],
                grab=3.0 * k, back=(3.35 * k, stay - 0.1))


def smoothstep(a, b, t):
    u = min(1.0, max(0.0, (t - a) / (b - a)))
    return u * u * (3 - 2 * u)


def warm(t, tl):
    """Warm lamp level: turned down to almost nothing, then back."""
    (d0, d1), (b0, b1) = tl["dim"], tl["back"]
    return 1 - 0.94 * smoothstep(d0, d1, t) * (1 - smoothstep(b0, b1, t))


def torch(t, tl):
    """Flashlight level (0..1) and the spot's offset from the window centre: a wandering search that slows
    to a stop now and then."""
    a, b = tl["torch"]
    level = smoothstep(a, a + 0.15, t) * (1 - smoothstep(b - 0.15, b, t))
    u = t - a
    flick = 1 - 0.18 * max(0.0, math.sin(2 * math.pi * 3.1 * u)) ** 8   # the beam swings past now and then
    return level * flick, torch_offset(u)


def torch_offset(u):
    """The spot's offset from the window centre (canvas px, y down) `u` seconds into the search."""
    warp = u - 0.12 * math.sin(2 * math.pi * u / 0.9)    # the search pauses (holds still) now and then
    return (WINDOW_REACH[0] * math.sin(2 * math.pi * 0.47 * warp + 0.6),
            WINDOW_REACH[1] * math.sin(2 * math.pi * 0.73 * warp))


def creak(t, tl):
    """Tiptoe creaks: two tiny alternate tilts per creak (deg) and a hair of lift (px)."""
    tilt = lift = 0.0
    for i, at in enumerate(tl["creaks"]):
        for step in range(2):
            u = (t - at - 0.18 * step) / 0.16
            if 0 <= u <= 1:
                s = math.sin(math.pi * u)
                tilt += (0.55 if (i + step) % 2 == 0 else -0.55) * s
                lift += 2.0 * s
    return tilt, lift


def spot_image(scale=1.0):
    """The flashlight spot (unlit), at `scale` preview px per canvas px; TorchSpot.png is scale 1."""
    rx, ry, blur = SPOT[0] * scale, SPOT[1] * scale, SPOT_BLUR * scale
    n = int(2 * max(rx, ry) + 6 * blur) + 2
    im = Image.new("RGBA", (n, n), (255, 246, 205, 0))
    a = Image.new("L", (n, n))
    c = n / 2
    ImageDraw.Draw(a).ellipse((c - rx, c - ry, c + rx, c + ry), fill=255)
    im.putalpha(a.filter(ImageFilter.GaussianBlur(blur)))
    return im


def fish_minus_svg():
    """A fish icon and '-1' (white with a dark outline, the minus coral), like the fishing '+1'."""
    import fish_catch as K
    minus = "M93 -7 L137 -7 L137 7 L93 7 Z"
    one = "M150 -16 L168 -32 L184 -32 L184 18 L196 18 L196 32 L152 32 L152 18 L166 18 L166 -10 L156 -4 Z"
    return ('<svg xmlns="http://www.w3.org/2000/svg" width="300" height="100" viewBox="-80 -50 300 100">'
            '<g stroke="#111111" stroke-width="7" stroke-linejoin="round" stroke-linecap="round">'
            + K.big_fish(0, 0, 0, 0.5) + f'<path d="{minus}" fill="#FF8A80"/><path d="{one}" fill="#FFFFFF"/></g></svg>')


def sparkle(size_px, alpha):
    n = int(size_px) + 4
    im = Image.new("RGBA", (n, n))
    d = ImageDraw.Draw(im)
    c = n / 2
    pts = []
    for i in range(8):
        a = math.radians(i * 45 - 90)
        r = size_px / 2 if i % 2 == 0 else size_px / 8
        pts.append((c + r * math.cos(a), c + r * math.sin(a)))
    d.polygon(pts, fill=(255, 250, 220, int(255 * alpha)), outline=(242, 193, 78, int(255 * alpha)))
    return im


def main():
    work = sys.argv[1]
    stay = float(sys.argv[2]) if len(sys.argv) > 2 else 4.0
    os.makedirs(work, exist_ok=True)
    tl = times(stay)
    body = cr.svg_png(g.build(0.0), os.path.join(work, "igloo_full.png"))
    dark = cr.svg_png(g.window_overlay(lit=False), os.path.join(work, "window_dark.png"))
    fish = cr.svg_png(fish_minus_svg(), os.path.join(work, "steal_fish.png"), 220)
    spot = spot_image()
    size = (int(W * S), int(W * S))

    def cue(t):
        w = warm(t, tl)
        level, (dx, dy) = torch(t, tl)
        tilt, lift = creak(t, tl)
        fr = Frame(tilt=tilt, lift=lift, curves=dict(lamp=w, torch=level, creak=tilt))
        fr.panes.append((dark, 1 - w))
        spot_at = (WINDOW[0] + dx, WINDOW[1] + dy)
        if level > 0.004:
            pane = Image.new("RGBA", (W, W))
            pane.paste(spot, (int(round(spot_at[0] - spot.width / 2)), int(round(spot_at[1] - spot.height / 2))))
            fr.panes.append((pane, level))
        fr.lights = [(WINDOW, cr.pa.WINDOW_LIGHT, w, 1), (spot_at, FLASH_LIGHT, 0.8 * level, 0.5)]
        fx = Image.new("RGBA", size)
        # the grab: a glint at the window, then the fish floats up from the dome and drifts away
        u = (t - tl["grab"]) / 0.35
        if 0 <= u <= 1:
            sp = sparkle(GLINT * S * math.sin(math.pi * u), 1.0)
            fx.alpha_composite(sp, (int(WINDOW[0] * S - sp.width / 2), int(WINDOW[1] * S - sp.height / 2)))
        u = (t - tl["grab"] - 0.1) / min(1.0, stay - 0.05 - (tl["grab"] + 0.1))     # gone before the stay ends
        if 0 <= u <= 1:
            e = 1 - (1 - u) ** 2
            x = APEX[0] - 40 + 150 * e + 10 * math.sin(2 * math.pi * 1.2 * u)
            y = APEX[1] + 60 - 170 * e
            sc = 0.95 * S * min(1.0, u / 0.15) * (1.1 - 0.1 * min(1.0, u / 0.3))
            fw = FISH_WIDTH * sc / 0.95
            spr = fish.resize((max(1, int(fw)), max(1, int(fw * fish.height / fish.width))), Image.LANCZOS)
            spr = cr.with_alpha(spr, 1 - smoothstep(0.6, 1.0, u))
            fx.alpha_composite(spr, (int(x * S - spr.width / 2), int(y * S - spr.height / 2)))
        fr.fx = fx
        return fr

    keys = [(0.2, "before"), (1.0 * tl["k"], "dark"), (1.6 * tl["k"], "torch"), (2.4 * tl["k"], "torch"),
            (tl["grab"] + 0.15, "glint"), (tl["grab"] + 0.5, "-1"), (stay - 0.05, "back")]
    curves = [("lamp", (230, 160, 0), 60, 100), ("torch", (120, 120, 40), 60, 100), ("creak", (30, 110, 200), 40, 200)]
    cr.run(work, "steal", stay, body, cue, keys, curves)


if __name__ == "__main__":
    main()

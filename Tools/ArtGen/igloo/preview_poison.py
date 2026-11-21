"""Preview of the night poisoning seen from outside an igloo while the poisoner is inside: sickly and
queasy, unlike the heal's heartbeat. The warm lamp dims and the window turns a sick lime green that pulses
slowly and unevenly; the igloo sways slowly like it is seasick (a lean one way, then the other); purple
bubbles rise from the dome, wobbling, and pop; then it all settles and the warm lamp comes back.

Usage: python -I preview_poison.py <work> [seconds]

Writes to <work>: poison_day.gif, poison_night.gif, poison.gif (both side by side), poison_sheet.png and
poison_key*.png (key frames), poison_timeline.png (lamp, toxic glow and sway curves), window_poison.png
(the lime pane) and poison_bubble.png. Night lighting approximates the game like preview_action.py; the
bubbles are unlit (emissive), like the heal particles.
"""
import math, os, random, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import igloo as g
import cue_render as cr
from cue_render import Frame, S, W, WINDOW, APEX
from PIL import Image

TOXIC_LIGHT = (0.62, 1.0, 0.2)    # night window light colour while it glows lime
TOXIC_GAIN = 1.3
SWAY_DEG = 2.2                    # peak lean
SWAY_HZ = 0.62                    # slow, queasy
DIM_TO = 0.3


def times(stay):
    k = stay / 4.0
    return dict(k=k, dim=(0.3 * k, 0.9 * k), sick=(0.7 * k, 1.4 * k), sway=(0.9 * k, 1.7 * k, 3.0 * k, 3.7 * k),
                bubbles=(1.2 * k, 2.75 * k), back=(3.2 * k, stay - 0.15))


def smoothstep(a, b, t):
    u = min(1.0, max(0.0, (t - a) / (b - a)))
    return u * u * (3 - 2 * u)


def warm(t, tl):
    (d0, d1), (b0, b1) = tl["dim"], tl["back"]
    return 1 - (1 - DIM_TO) * smoothstep(d0, d1, t) * (1 - smoothstep(b0, b1, t))


def toxic(t, tl):
    """Lime glow (0..1): comes up, pulses slowly and unevenly (two slow waves and an occasional sag)."""
    (s0, s1), (b0, b1) = tl["sick"], tl["back"]
    env = smoothstep(s0, s1, t) * (1 - smoothstep(b0, b1, t))
    wave = 0.72 + 0.16 * math.sin(2 * math.pi * 0.9 * t) + 0.12 * math.sin(2 * math.pi * 1.7 * t + 1.3)
    sag = 0.35 * math.exp(-((t - 2.1 * tl["k"]) / 0.12) ** 2)       # a sick flicker down
    return env * max(0.0, wave - sag)


def sway(t, tl):
    """(tilt deg, squash): a slow lean side to side with a soft wobbly breath."""
    a, b, c, d = tl["sway"]
    env = smoothstep(a, b, t) * (1 - smoothstep(c, d, t))
    ph = 2 * math.pi * SWAY_HZ * (t - a)
    tilt = SWAY_DEG * env * math.sin(ph)
    squash = 0.014 * env * math.sin(2 * ph + 0.8)
    return tilt, squash


def bubble_plan(tl):
    """(start, life, x0, y0, rise, drift, size) in canvas px; every bubble pops before the stay ends."""
    rnd = random.Random(7)
    b0, b1 = tl["bubbles"]
    out = []
    n = 11
    for i in range(n):
        start = b0 + (b1 - b0) * i / (n - 1) + rnd.uniform(-0.06, 0.06)
        x0 = APEX[0] + rnd.uniform(-230, 230)
        y0 = APEX[1] + 70 + abs(x0 - APEX[0]) * 0.35
        life = min(rnd.uniform(0.7, 1.0), tl["back"][1] - 0.2 - start)   # popped before the stay ends
        out.append((start, life, x0, y0, rnd.uniform(150, 230), rnd.uniform(-40, 40), rnd.uniform(70, 105)))
    return out


def bubble_svg(size=100):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 100 100">'
            '<circle cx="50" cy="50" r="42" fill="#A86BDB" stroke="#4E2373" stroke-width="7"/>'
            '<circle cx="50" cy="56" r="26" fill="#C496EC"/>'
            '<ellipse cx="36" cy="34" rx="11" ry="8" fill="#F4EAFF" transform="rotate(-30 36 34)"/>'
            '<circle cx="62" cy="30" r="4" fill="#F4EAFF"/></svg>')


# The pop sprite's width is this many times the popped bubble's ring diameter.
POP_SPAN = 2.2


def pop_svg(size=128):
    """The pop: a thin ring with five droplets just outside it. Drawn growing by (1 + 0.9 v) and fading."""
    r = 50 / POP_SPAN
    drops = "".join(f'<circle cx="{50 + 1.15 * r * math.cos(math.radians(k * 72 + 20)):.2f}" '
                    f'cy="{50 + 1.15 * r * math.sin(math.radians(k * 72 + 20)):.2f}" r="{0.14 * r:.2f}" fill="#A86BDB"/>'
                    for k in range(5))
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 100 100">'
            f'<circle cx="50" cy="50" r="{r:.2f}" fill="none" stroke="#C496EC" stroke-width="{0.16 * r:.2f}"/>'
            + drops + '</svg>')


def pop_ring(pop, size_px, u):
    """The pop at `u` (0..1) for a bubble `size_px` wide (preview px)."""
    n = max(1, int(size_px * POP_SPAN * (1 + 0.9 * u)))
    return cr.with_alpha(pop.resize((n, n), Image.LANCZOS), 1 - u)


def main():
    work = sys.argv[1]
    stay = float(sys.argv[2]) if len(sys.argv) > 2 else 4.0
    os.makedirs(work, exist_ok=True)
    tl = times(stay)
    body = cr.svg_png(g.build(0.0), os.path.join(work, "igloo_full.png"))
    dark = cr.svg_png(g.window_overlay(lit=False), os.path.join(work, "window_dark.png"))
    sick = cr.svg_png(g.window_overlay(lit="poison"), os.path.join(work, "window_poison.png"))
    bubble = cr.svg_png(bubble_svg(), os.path.join(work, "poison_bubble.png"), 192)
    pop = cr.svg_png(pop_svg(512), os.path.join(work, "poison_pop.png"))
    plan = bubble_plan(tl)
    size = (int(W * S), int(W * S))

    def cue(t):
        w, tox = warm(t, tl), toxic(t, tl)
        tilt, squash = sway(t, tl)
        fr = Frame(tilt=tilt, squash=squash, curves=dict(lamp=w, toxic=tox, sway=tilt))
        fr.panes = [(dark, 1 - w), (sick, tox)]
        fr.lights = [(WINDOW, cr.pa.WINDOW_LIGHT, w, 1), (WINDOW, TOXIC_LIGHT, tox * TOXIC_GAIN, 1)]
        fx = Image.new("RGBA", size)
        for start, life, x0, y0, rise, drift, px in plan:
            u = (t - start) / life
            if not 0 <= u <= 1.12:
                continue
            e = 1 - (1 - min(u, 1.0)) ** 2
            x = x0 + drift * e + 16 * math.sin(2 * math.pi * 1.6 * u + x0)
            y = y0 - rise * e
            if u <= 1:
                sc = min(1.0, u / 0.2) * (0.8 + 0.3 * u)
                wob = 1 + 0.07 * math.sin(2 * math.pi * 4 * u)
                wpx, hpx = max(1, int(px * sc * wob * S)), max(1, int(px * sc / wob * S))
                spr = bubble.resize((wpx, hpx), Image.LANCZOS)
            else:
                spr = pop_ring(pop, px * 1.1 * S, (u - 1) / 0.12)
            fx.alpha_composite(spr, (int(x * S - spr.width / 2), int(y * S - spr.height / 2)))
        fr.fx = fx
        return fr

    k = tl["k"]
    keys = [(0.2, "before"), (1.0 * k, "dim"), (1.6 * k, "sick"), (2.1 * k, "sag"), (2.6 * k, "bubbles"),
            (3.1 * k, "pop"), (stay - 0.05, "back")]
    curves = [("lamp", (230, 160, 0), 60, 100), ("toxic", (120, 170, 20), 60, 100), ("sway", (30, 110, 200), 30, 200)]
    cr.run(work, "poison", stay, body, cue, keys, curves)


if __name__ == "__main__":
    main()

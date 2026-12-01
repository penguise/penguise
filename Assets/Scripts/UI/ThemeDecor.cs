using UnityEngine;
using UnityEngine.UIElements;

// Code-drawn theme decorations shared by every screen (no image assets): flat fills and outlines only.

// Snow piled on the top edge of a panel or sign, with uneven lobes hanging down.
[UxmlElement]
public sealed partial class SnowCap : VisualElement
{
    private static readonly Color Snow = Color.white;
    private static readonly Color Outline = new Color32(127, 181, 217, 255);
    private static readonly float[] LobeWidths = { 34, 22, 40, 26, 30, 20, 38 };
    private static readonly float[] LobeDepths = { 12, 20, 9, 16, 22, 8, 14 };

    public SnowCap()
    {
        pickingMode = PickingMode.Ignore;
        generateVisualContent += Draw;
    }

    private void Draw(MeshGenerationContext context)
    {
        float w = contentRect.width, h = contentRect.height;
        if (w < 40 || h < 20)
            return;
        const float inset = 3;
        float baseY = h * 0.48f;
        var painter = context.painter2D;
        painter.BeginPath();
        painter.MoveTo(new Vector2(inset, baseY));
        // Lumpy top.
        painter.BezierCurveTo(new Vector2(-2, 6), new Vector2(w * 0.2f, -2), new Vector2(w * 0.4f, 5));
        painter.BezierCurveTo(new Vector2(w * 0.55f, 10), new Vector2(w * 0.7f, -3), new Vector2(w * 0.85f, 4));
        painter.BezierCurveTo(new Vector2(w * 0.95f, 8), new Vector2(w + 2, 10), new Vector2(w - inset, baseY));
        // Hanging lobes, right to left.
        float x = w - inset;
        for (int i = 0; x > inset; i++)
        {
            float next = x - LobeWidths[i % LobeWidths.Length];
            if (next - inset < 14)
                next = inset;
            float depth = Mathf.Min(LobeDepths[i % LobeDepths.Length], h - baseY - inset);
            painter.BezierCurveTo(new Vector2(x, baseY + depth * 1.33f), new Vector2(next, baseY + depth * 1.33f),
                new Vector2(next, baseY));
            x = next;
        }
        painter.ClosePath();
        painter.fillColor = Snow;
        painter.Fill();
        painter.strokeColor = Outline;
        painter.lineWidth = 2.5f;
        painter.lineJoin = LineJoin.Round;
        painter.Stroke();
    }
}

// Small penguin face wearing a beanie in the player's color; marks who wrote a message.
public sealed class PenguinBadge : VisualElement
{
    private static readonly Color Body = new Color32(43, 52, 66, 255);
    private static readonly Color Beak = new Color32(245, 154, 35, 255);
    private static readonly Color HatOutline = new Color32(29, 43, 58, 255);
    private readonly Color hat;

    public PenguinBadge(Color hatColor)
    {
        hat = hatColor;
        pickingMode = PickingMode.Ignore;
        generateVisualContent += Draw;
    }

    private void Draw(MeshGenerationContext context)
    {
        // Drawn on a 32-unit grid, scaled to the element.
        float s = Mathf.Min(contentRect.width, contentRect.height) / 32f;
        if (s <= 0)
            return;
        var painter = context.painter2D;
        Vector2 P(float x, float y) => new Vector2(x * s, y * s);
        void Disc(float x, float y, float radius, Color color)
        {
            painter.BeginPath();
            painter.Arc(P(x, y), radius * s, Angle.Degrees(0), Angle.Degrees(360));
            painter.ClosePath();
            painter.fillColor = color;
            painter.Fill();
        }

        Disc(16, 19, 12, Body);
        Disc(16, 22.5f, 8, Color.white);
        Disc(12.6f, 19, 1.7f, Body);
        Disc(19.4f, 19, 1.7f, Body);
        painter.BeginPath();
        painter.MoveTo(P(13.2f, 22));
        painter.LineTo(P(18.8f, 22));
        painter.LineTo(P(16, 25.6f));
        painter.ClosePath();
        painter.fillColor = Beak;
        painter.Fill();

        // Beanie: dome, brim, pompom.
        painter.strokeColor = HatOutline;
        painter.lineWidth = 1.4f * s;
        painter.lineJoin = LineJoin.Round;
        painter.BeginPath();
        painter.Arc(P(16, 14.5f), 11 * s, Angle.Degrees(180), Angle.Degrees(360));
        painter.ClosePath();
        painter.fillColor = hat;
        painter.Fill();
        painter.Stroke();
        painter.BeginPath();
        painter.MoveTo(P(4, 12.6f));
        painter.LineTo(P(28, 12.6f));
        painter.LineTo(P(28, 16.4f));
        painter.LineTo(P(4, 16.4f));
        painter.ClosePath();
        painter.Fill();
        painter.Stroke();
        painter.BeginPath();
        painter.Arc(P(16, 3.4f), 2.8f * s, Angle.Degrees(0), Angle.Degrees(360));
        painter.ClosePath();
        painter.Fill();
        painter.Stroke();
    }
}

// Full-screen menu backdrop: snowfall over two rows of snow hills. The sky is the USS background.
[UxmlElement]
public sealed partial class SnowBackdrop : VisualElement
{
    private static readonly Color FarHills = new Color32(169, 214, 242, 255);
    private static readonly Color NearHills = new Color32(240, 249, 254, 255);
    private static readonly Color Flake = new Color32(255, 255, 255, 230);

    public SnowBackdrop()
    {
        pickingMode = PickingMode.Ignore;
        generateVisualContent += Draw;
    }

    private void Draw(MeshGenerationContext context)
    {
        float w = contentRect.width, h = contentRect.height;
        if (w < 1 || h < 1)
            return;
        var painter = context.painter2D;

        // Fixed seed: the same snowfall every time, so nothing shifts between screens.
        var random = new System.Random(7);
        int flakes = Mathf.Clamp(Mathf.RoundToInt(w * h / 22000f), 20, 120);
        painter.fillColor = Flake;
        for (int i = 0; i < flakes; i++)
        {
            var center = new Vector2((float)random.NextDouble() * w, (float)random.NextDouble() * h * 0.8f);
            painter.BeginPath();
            painter.Arc(center, 1.5f + (float)random.NextDouble() * 2.5f, Angle.Degrees(0), Angle.Degrees(360));
            painter.ClosePath();
            painter.Fill();
        }

        // Each row is overlapping round mounds over a filled band.
        Mound(painter, w * 0.16f, w * 0.30f, h * 0.57f, h, FarHills);
        Mound(painter, w * 0.52f, w * 0.34f, h * 0.61f, h, FarHills);
        Mound(painter, w * 0.86f, w * 0.30f, h * 0.56f, h, FarHills);
        Band(painter, w, h, h * 0.68f, FarHills);
        Mound(painter, w * 0.26f, w * 0.42f, h * 0.73f, h, NearHills);
        Mound(painter, w * 0.78f, w * 0.44f, h * 0.76f, h, NearHills);
        Band(painter, w, h, h * 0.84f, NearHills);
    }

    // Parabolic mound: peak at (centerX, top), reaching the bottom of the screen halfWidth to each side.
    // Sampled as line segments; large arcs tessellate too coarsely to look round.
    private static void Mound(Painter2D painter, float centerX, float halfWidth, float top, float bottom, Color color)
    {
        const int Segments = 64;
        painter.BeginPath();
        painter.MoveTo(new Vector2(centerX - halfWidth, bottom));
        for (int i = 1; i < Segments; i++)
        {
            float t = i * 2f / Segments - 1f;
            painter.LineTo(new Vector2(centerX + halfWidth * t, bottom - (bottom - top) * (1f - t * t)));
        }
        painter.LineTo(new Vector2(centerX + halfWidth, bottom));
        painter.ClosePath();
        painter.fillColor = color;
        painter.Fill();
    }

    private static void Band(Painter2D painter, float w, float h, float top, Color color)
    {
        painter.BeginPath();
        painter.MoveTo(new Vector2(0, top));
        painter.LineTo(new Vector2(w, top));
        painter.LineTo(new Vector2(w, h));
        painter.LineTo(new Vector2(0, h));
        painter.ClosePath();
        painter.fillColor = color;
        painter.Fill();
    }
}

// Phase countdown: a ring that empties clockwise from the top around a sun (day) or a moon (night).
public sealed class PhaseClock : VisualElement
{
    private static readonly Color Rim = new Color32(43, 93, 138, 255);
    private static readonly Color Track = new Color32(191, 225, 243, 255);
    private static readonly Color DayRing = new Color32(245, 154, 35, 255);
    private static readonly Color NightRing = new Color32(150, 186, 232, 255);
    private static readonly Color LowRing = new Color32(229, 57, 53, 255);
    private static readonly Color DaySky = new Color32(255, 243, 220, 255);
    private static readonly Color Sun = new Color32(253, 205, 45, 255);
    private static readonly Color SunEdge = new Color32(230, 150, 20, 255);
    private static readonly Color NightSky = new Color32(29, 43, 72, 255);
    private static readonly Color Moon = new Color32(250, 240, 200, 255);
    private float remaining = 1;
    private bool night;
    private bool low;

    public PhaseClock()
    {
        pickingMode = PickingMode.Ignore;
        generateVisualContent += Draw;
    }

    // remaining: 1 = full ring, 0 = empty. low: the last seconds, drawn in red.
    public void Set(float remainingFraction, bool isNight, bool isLow)
    {
        remainingFraction = Mathf.Clamp01(remainingFraction);
        if (Mathf.Abs(remainingFraction - remaining) < 0.001f && isNight == night && isLow == low)
            return;
        remaining = remainingFraction;
        night = isNight;
        low = isLow;
        MarkDirtyRepaint();
    }

    private void Draw(MeshGenerationContext context)
    {
        float size = Mathf.Min(contentRect.width, contentRect.height);
        if (size < 8)
            return;
        // Drawn on a 64-unit grid, scaled to the element.
        float s = size / 64f;
        var c = new Vector2(contentRect.width, contentRect.height) * 0.5f;
        var painter = context.painter2D;
        Vector2 P(float x, float y) => c + new Vector2(x * s, y * s);
        void Disc(Vector2 center, float radius, Color color)
        {
            painter.BeginPath();
            painter.Arc(center, radius * s, Angle.Degrees(0), Angle.Degrees(360));
            painter.ClosePath();
            painter.fillColor = color;
            painter.Fill();
        }

        Disc(c, 31, Rim);
        Disc(c, 27.5f, Track);
        if (remaining > 0.002f)
        {
            painter.BeginPath();
            painter.Arc(c, 23.5f * s, Angle.Degrees(-90), Angle.Degrees(-90 + 360 * remaining), ArcDirection.Clockwise);
            painter.strokeColor = low ? LowRing : night ? NightRing : DayRing;
            painter.lineWidth = 6.5f * s;
            painter.lineCap = LineCap.Round;
            painter.Stroke();
        }
        Disc(c, 19.5f, Rim);
        Disc(c, 17.5f, night ? NightSky : DaySky);

        if (night)
        {
            Crescent(painter, P(-1.5f, 1), 11 * s, P(4, -3), 9 * s, Moon);
            return;
        }
        painter.strokeColor = SunEdge;
        painter.lineWidth = 2.4f * s;
        painter.lineCap = LineCap.Round;
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI / 4f;
            var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            painter.BeginPath();
            painter.MoveTo(c + d * 10.5f * s);
            painter.LineTo(c + d * 14.5f * s);
            painter.Stroke();
        }
        Disc(c, 8.5f, SunEdge);
        Disc(c, 7, Sun);
    }

    // Crescent outline: the moon circle's arc outside the bite circle, closed by the bite circle's
    // arc inside the moon (one filled path, so nothing is painted over the face).
    private static void Crescent(Painter2D painter, Vector2 moon, float moonRadius, Vector2 bite, float biteRadius, Color color)
    {
        const int Segments = 48;
        Vector2 axis = bite - moon;
        float d = axis.magnitude;
        float along = (d * d + moonRadius * moonRadius - biteRadius * biteRadius) / (2 * d);
        float phi = Mathf.Atan2(axis.y, axis.x);
        float alpha = Mathf.Acos(Mathf.Clamp(along / moonRadius, -1, 1));
        Vector2 OnMoon(float a) => moon + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * moonRadius;
        float BiteAngle(Vector2 p) => Mathf.Atan2(p.y - bite.y, p.x - bite.x) * Mathf.Rad2Deg;

        // Moon arc the long way round, away from the bite.
        float from = phi + alpha, to = phi + 2 * Mathf.PI - alpha;
        painter.BeginPath();
        painter.MoveTo(OnMoon(from));
        for (int i = 1; i <= Segments; i++)
            painter.LineTo(OnMoon(Mathf.Lerp(from, to, i / (float)Segments)));
        // Bite arc back to the start, through the side facing the moon's centre.
        float facing = phi * Mathf.Rad2Deg + 180;
        float start = Mathf.DeltaAngle(facing, BiteAngle(OnMoon(to)));
        float end = Mathf.DeltaAngle(facing, BiteAngle(OnMoon(from)));
        for (int i = 1; i < Segments; i++)
        {
            float a = (facing + Mathf.Lerp(start, end, i / (float)Segments)) * Mathf.Deg2Rad;
            painter.LineTo(bite + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * biteRadius);
        }
        painter.ClosePath();
        painter.fillColor = color;
        painter.Fill();
    }
}

// One fish slot at home: a fish when stocked, a faint outline when empty (red when the igloo is out of fish).
public sealed class FishSlot : VisualElement
{
    private static readonly Color Outline = new Color32(43, 93, 138, 255);
    private static readonly Color Scales = new Color32(120, 178, 222, 255);
    private static readonly Color Belly = new Color32(214, 236, 250, 255);
    private static readonly Color Fin = new Color32(245, 154, 35, 255);
    private static readonly Color EmptyFill = new Color32(201, 220, 232, 255);
    private static readonly Color EmptyOutline = new Color32(150, 176, 195, 255);
    private static readonly Color AlarmOutline = new Color32(210, 60, 55, 255);
    private bool full;
    private bool alarm;

    public FishSlot()
    {
        pickingMode = PickingMode.Ignore;
        generateVisualContent += Draw;
    }

    public void Set(bool isFull, bool isAlarm)
    {
        if (isFull == full && isAlarm == alarm)
            return;
        full = isFull;
        alarm = isAlarm;
        MarkDirtyRepaint();
    }

    private void Draw(MeshGenerationContext context)
    {
        // Drawn on a 40x28 grid, scaled to the element; the fish faces left.
        float s = Mathf.Min(contentRect.width / 40f, contentRect.height / 28f);
        if (s <= 0)
            return;
        var o = new Vector2((contentRect.width - 40 * s) * 0.5f, (contentRect.height - 28 * s) * 0.5f);
        var painter = context.painter2D;
        Vector2 P(float x, float y) => o + new Vector2(x * s, y * s);
        painter.lineWidth = 2f * s;
        painter.lineJoin = LineJoin.Round;
        painter.strokeColor = full ? Outline : alarm ? AlarmOutline : EmptyOutline;

        // Tail.
        painter.BeginPath();
        painter.MoveTo(P(29, 14));
        painter.LineTo(P(38, 6));
        painter.BezierCurveTo(P(35.5f, 11), P(35.5f, 17), P(38, 22));
        painter.ClosePath();
        painter.fillColor = full ? Fin : EmptyFill;
        painter.Fill();
        painter.Stroke();

        // Body.
        painter.BeginPath();
        painter.MoveTo(P(3, 14));
        painter.BezierCurveTo(P(9, 3.5f), P(24, 3.5f), P(31, 14));
        painter.BezierCurveTo(P(24, 24.5f), P(9, 24.5f), P(3, 14));
        painter.ClosePath();
        painter.fillColor = full ? Scales : EmptyFill;
        painter.Fill();
        painter.Stroke();
        if (!full)
            return;

        // Belly, gill, eye.
        painter.BeginPath();
        painter.MoveTo(P(6, 16));
        painter.BezierCurveTo(P(12, 21.5f), P(22, 21.5f), P(28, 16));
        painter.BezierCurveTo(P(20, 18), P(13, 18), P(6, 16));
        painter.ClosePath();
        painter.fillColor = Belly;
        painter.Fill();
        painter.lineWidth = 1.5f * s;
        painter.BeginPath();
        painter.MoveTo(P(13, 9));
        painter.BezierCurveTo(P(15.5f, 12), P(15.5f, 16), P(13, 19));
        painter.Stroke();
        painter.BeginPath();
        painter.Arc(P(8.5f, 12.5f), 1.6f * s, Angle.Degrees(0), Angle.Degrees(360));
        painter.ClosePath();
        painter.fillColor = Outline;
        painter.Fill();
    }
}

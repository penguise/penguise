using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

// Day-night tint for themed UI that keeps text readable at night, like the players' names:
// - surfaces (background and border colors) are multiplied by the tint;
// - a text element with its own background and dark text (speech bubble, name tag) is tinted only half
//   way, so its dark text keeps its contrast; light text on wood keeps the full tint;
// - dark text straight on a surface turns into a light shade of its own hue with the darkness, like
//   GameLayout's names (navy to light blue; a red error stays red);
// - like text, the player's signals stay untinted (user requirement): PenguinBadge, FishSlot, PhaseClock
//   and Button (whose colors change with hover/press/disabled in USS);
// - the SnowCap decoration takes the full tint as a filter, and the other interactive controls
//   (TextField, Scroller, whose colors change with focus/hover) a half-way filter.
// Original colors are read from resolvedStyle the first time an element is seen with a layout, before
// any override.
public sealed class SurfaceTint
{
    private static readonly Color Unset = new Color(-1f, -1f, -1f, -1f);

    private sealed class Original
    {
        public Color Background, Top, Right, Bottom, Left, Text;
        public bool IsText, Soft;
        // Tint and darkness last written to this element; skips rewriting styles every frame.
        public Color Applied = Unset;
        public float AppliedDarkness = -1f;
    }

    private static readonly ConditionalWeakTable<VisualElement, Original> Originals = new ConditionalWeakTable<VisualElement, Original>();
    private readonly List<VisualElement> roots = new List<VisualElement>();
    private Color tint = Color.white;
    private Color soft = Color.white;
    private float darkness;
    private bool tinted;

    public void SetRoots(params VisualElement[] elements)
    {
        Clear();
        roots.Clear();
        foreach (var element in elements)
            if (element != null)
                roots.Add(element);
    }

    // Call every frame: elements added since (chat messages) pick up the current tint too.
    public void Apply(float hour)
    {
        // Two frames: a change made after this frame's UI update resolves only in the next one.
        if (Time.frameCount - holdFrame <= 1)
            return;
        Color value = DayNightCycle.InterfaceTint(hour);
        if (value.r > 0.999f && value.g > 0.999f && value.b > 0.999f)
        {
            if (tinted)
                Clear();
            return;
        }
        // Quantized so a slowly moving clock rewrites styles only when the color visibly changes.
        tint = Quantize(value);
        soft = Quantize(Color.Lerp(Color.white, value, 0.5f));
        darkness = Mathf.Round(DayNightCycle.InterfaceDarkness(hour) * 64f) / 64f;
        tinted = true;
        foreach (var root in roots)
            Visit(root);
    }

    // Call after changing a subtree's USS classes (its colors change): drops the remembered original colors
    // there and skips tinting for two frames, until the new colors are resolved and read again.
    public void Forget(VisualElement root)
    {
        if (root == null)
            return;
        Reset(root);
        Drop(root);
        holdFrame = Time.frameCount;
    }

    private static void Drop(VisualElement element)
    {
        Originals.Remove(element);
        for (int i = 0; i < element.hierarchy.childCount; i++)
            Drop(element.hierarchy[i]);
    }

    private int holdFrame = -10;

    private static Color Quantize(Color c) =>
        new Color(Mathf.Round(c.r * 255f) / 255f, Mathf.Round(c.g * 255f) / 255f, Mathf.Round(c.b * 255f) / 255f, 1f);

    private void Clear()
    {
        tinted = false;
        foreach (var root in roots)
            Reset(root);
    }

    private static bool IsCrisp(VisualElement element) =>
        element is PenguinBadge || element is FishSlot || element is PhaseClock || element is Button;

    private static bool IsDecoration(VisualElement element) => element is SnowCap;

    private static bool IsControl(VisualElement element) => element is TextField || element is Scroller;

    private static bool IsDark(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b < 0.5f;

    private void Visit(VisualElement element)
    {
        if (IsCrisp(element))
            return;
        if (IsDecoration(element) || IsControl(element))
        {
            var marker = Originals.GetValue(element, _ => new Original());
            Color filterTint = IsControl(element) ? soft : tint;
            if (marker.Applied == filterTint)
                return;
            marker.Applied = filterTint;
            var filter = new FilterFunction(FilterFunctionType.Tint);
            filter.AddParameter(new FilterParameter(filterTint));
            element.style.filter = new StyleList<FilterFunction>(new List<FilterFunction> { filter });
            return;
        }
        if (!Originals.TryGetValue(element, out var original))
        {
            // Not styled yet (just added): try again next frame.
            if (element.panel == null || float.IsNaN(element.layout.width))
                return;
            var r = element.resolvedStyle;
            original = new Original
            {
                Background = r.backgroundColor, Top = r.borderTopColor, Right = r.borderRightColor,
                Bottom = r.borderBottomColor, Left = r.borderLeftColor, Text = r.color,
                IsText = element is TextElement,
            };
            original.Soft = original.IsText && original.Background.a > 0f && IsDark(original.Text);
            Originals.Add(element, original);
        }
        if (original.Applied != tint || original.AppliedDarkness != darkness)
        {
            original.Applied = tint;
            original.AppliedDarkness = darkness;
            Paint(element, original);
        }
        for (int i = 0; i < element.hierarchy.childCount; i++)
            Visit(element.hierarchy[i]);
    }

    private void Paint(VisualElement element, Original original)
    {
        Color surface = original.Soft ? soft : tint;
        if (original.Background.a > 0f)
            element.style.backgroundColor = Mul(original.Background, surface);
        var r = element.resolvedStyle;
        if (r.borderTopWidth > 0f || r.borderBottomWidth > 0f || r.borderLeftWidth > 0f || r.borderRightWidth > 0f)
        {
            element.style.borderTopColor = Mul(original.Top, surface);
            element.style.borderRightColor = Mul(original.Right, surface);
            element.style.borderBottomColor = Mul(original.Bottom, surface);
            element.style.borderLeftColor = Mul(original.Left, surface);
        }
        // Dark text straight on a darkened surface turns light, like the names in the scene.
        if (original.IsText && original.Background.a <= 0f && IsDark(original.Text))
            element.style.color = Color.Lerp(original.Text, NightShade(original.Text), darkness);
    }

    private static void Reset(VisualElement element)
    {
        if (IsCrisp(element))
            return;
        bool known = Originals.TryGetValue(element, out var original);
        if (known)
        {
            original.Applied = Unset;
            original.AppliedDarkness = -1f;
        }
        if (IsDecoration(element) || IsControl(element))
        {
            element.style.filter = StyleKeyword.Null;
            return;
        }
        if (known)
        {
            element.style.backgroundColor = StyleKeyword.Null;
            element.style.borderTopColor = StyleKeyword.Null;
            element.style.borderRightColor = StyleKeyword.Null;
            element.style.borderBottomColor = StyleKeyword.Null;
            element.style.borderLeftColor = StyleKeyword.Null;
            element.style.color = StyleKeyword.Null;
        }
        for (int i = 0; i < element.hierarchy.childCount; i++)
            Reset(element.hierarchy[i]);
    }

    // Same hue, much lighter and softer: readable on the darkened ice.
    private static Color NightShade(Color c)
    {
        Color.RGBToHSV(c, out float h, out float s, out float v);
        Color light = Color.HSVToRGB(h, s * 0.4f, Mathf.Max(v, 0.96f));
        light.a = c.a;
        return light;
    }

    private static Color Mul(Color c, Color t) => new Color(c.r * t.r, c.g * t.g, c.b * t.b, c.a);
}

using System.Collections.Generic;
using UnityEngine;

// What the tracker sees while its clip plays (Tools/ArtGen/penguin/tracker.py, same timing and sizes): the
// first prints of the way the watched player went, one at a time from its door, then a dashed red line along
// the rest of that way with an arrowhead at its end, and the igloo it went into hops once; or, when the
// player never left (the TrackerLost clip), a "?" over the tracker's head. Prints lie on the ground (lit, in
// ground perspective, sorted by depth); dashes, arrowhead, glints and "?" are unlit above everything and are
// never mirrored. Follows the actor's clip time (PenguinRunner.ActTime), so it also plays in Edit mode.
[ExecuteAlways]
public sealed class TrackerTrail : MonoBehaviour
{
    // tracker.py's timing (seconds into the clip) and sizes (layout units).
    public const int Prints = 4;
    public const float FirstPrint = 0.85f, PrintStep = 0.5f, Aha = 3.05f, ArrowSeconds = 0.8f, Fade = 4.05f,
        FadeSeconds = 0.5f, Question = 2.8f, QuestionFade = 4.15f;
    public const float Squash = 0.42f, Stride = 0.2f, Splay = 0.04f, Dash = 0.1f, Gap = 0.065f, Lift = 0.05f;
    // The "?" anchor above the tracker's feet (over its name); the igloo's hop as the arrow arrives.
    public static readonly Vector2 QuestionOffset = new Vector2(8f / 300f, 1.32f);
    private const float HopSeconds = 0.45f, HopStretch = 0.05f, HopNarrow = 0.02f;

    public struct Art
    {
        public Sprite Print, Glint, Dash, Arrow, Question;
        public Material Lit, Unlit;
        public int OverlayOrder;
    }

    private Art art;
    private PenguinRunner actor;
    private readonly List<Vector2> way = new List<Vector2>();
    private readonly List<float> along = new List<float>();
    private Transform hopIgloo;
    private Vector3 hopScale = Vector3.one;
    private Vector2 questionAt;
    private bool found, started;
    private readonly List<SpriteRenderer> prints = new List<SpriteRenderer>(), glints = new List<SpriteRenderer>(),
        dashes = new List<SpriteRenderer>();
    private SpriteRenderer arrow, question;

    public bool Playing => actor != null;

    public void Setup(Art sprites) => art = sprites;

    // Plays along with `tracker`'s next clip. `trail`: the watched player's way (layout units) from its door
    // to where it went, null when it never left; `wentInto`: that igloo (hops once), or null.
    public void Play(PenguinRunner tracker, IReadOnlyList<Vector2> trail, Transform wentInto, Vector2 trackerFeet)
    {
        Stop();
        if (tracker == null)
            return;
        actor = tracker;
        found = trail != null && trail.Count >= 2;
        way.Clear();
        along.Clear();
        if (found)
        {
            way.AddRange(trail);
            float length = 0f;
            along.Add(0f);
            for (int i = 1; i < way.Count; i++)
            {
                length += Vector2.Distance(way[i - 1], way[i]);
                along.Add(length);
            }
        }
        hopIgloo = found ? wentInto : null;
        if (hopIgloo != null)
            hopScale = hopIgloo.localScale;
        questionAt = trackerFeet + QuestionOffset;
        started = false;
#if UNITY_EDITOR
        SetEditorTicking(!Application.isPlaying);
#endif
    }

    public void Stop()
    {
        if (hopIgloo != null)
            hopIgloo.localScale = hopScale;
        hopIgloo = null;
        actor = null;
        foreach (var list in new[] { prints, glints, dashes })
            foreach (SpriteRenderer r in list)
                if (r != null)
                    r.enabled = false;
        if (arrow != null)
            arrow.enabled = false;
        if (question != null)
            question.enabled = false;
    }

    private void Update()
    {
        if (Application.isPlaying)
            Tick();
    }

    private void Tick()
    {
        if (actor == null)
            return;
        float t = actor.ActTime;
        if (t < 0f)
        {
            // Not at its spot yet, or the clip is over.
            if (started)
                Stop();
            return;
        }
        started = true;
        if (found)
            ShowTrail(t);
        else
            ShowQuestion(t);
    }

    private static float Smooth(float x)
    {
        x = Mathf.Clamp01(x);
        return x * x * x * (x * (x * 6f - 15f) + 10f);
    }

    private static float Bump(float t, float a, float b)
    {
        if (t <= a || t >= b)
            return 0f;
        return Mathf.Sin(Mathf.PI * (t - a) / (b - a));
    }

    // Point and screen direction at `distance` along the way.
    private Vector2 PointAt(float distance, out Vector2 direction)
    {
        int i = 1;
        while (i < way.Count - 1 && along[i] < distance)
            i++;
        Vector2 a = way[i - 1], b = way[i];
        float span = along[i] - along[i - 1];
        direction = span > 1e-5f ? (b - a) / span : Vector2.right;
        float u = span > 1e-5f ? Mathf.Clamp01((distance - along[i - 1]) / span) : 0f;
        return Vector2.Lerp(a, b, u);
    }

    // Ground distance (as tracker.py measures it, y stretched back by 1 / Squash) to screen distance.
    private float GroundStep(float from, float ground)
    {
        float d = from;
        float left = ground;
        while (left > 1e-5f && d < along[along.Count - 1])
        {
            PointAt(d, out Vector2 dir);
            float per = new Vector2(dir.x, dir.y / Squash).magnitude;   // ground length per screen unit
            float step = Mathf.Min(0.01f, left / per);
            d += step;
            left -= step * per;
        }
        return d;
    }

    private void ShowTrail(float t)
    {
        float fade = 1f - Smooth((t - Fade) / FadeSeconds);
        float shown = t > FirstPrint ? Mathf.Clamp((t - FirstPrint) / PrintStep + 1f, 0f, Prints) : 0f;
        float distance = 0f, last = 0f;
        for (int k = 0; k < Prints; k++)
        {
            SpriteRenderer print = Pooled(prints, k, "Print", art.Print, art.Lit, true);
            SpriteRenderer glint = Pooled(glints, k, "Glint", art.Glint, art.Unlit, false);
            float u = Mathf.Clamp01(shown - k);
            Vector2 at = PointAt(distance, out Vector2 dir);
            last = distance;
            distance = GroundStep(distance, Stride);
            bool visible = u > 0f && fade > 0.01f;
            print.enabled = visible;
            glint.enabled = visible && u < 1f;
            if (!visible)
                continue;
            float pop = 1.25f * Smooth(u * 1.6f) - 0.25f * Smooth((u - 0.6f) / 0.4f);
            float angle = Mathf.Atan2(dir.y / Squash, dir.x);
            float side = k % 2 == 1 ? Splay : -Splay;
            // Off the way's centre on the ground (left foot, right foot), squashed onto the screen.
            Vector2 spot = at + new Vector2(Mathf.Sin(angle) * side, -Mathf.Cos(angle) * side * Squash);
            Transform ground = print.transform.parent;
            ground.localPosition = spot;
            ground.localScale = new Vector3(1f, Squash, 1f);
            print.transform.localRotation = Quaternion.Euler(0f, 0f, angle * Mathf.Rad2Deg);
            print.transform.localScale = new Vector3(pop, pop, 1f);
            print.sortingOrder = PenguinRunner.DepthOrder(spot.y) - 1;
            print.color = new Color(1f, 1f, 1f, fade);
            if (glint.enabled)
            {
                glint.transform.localPosition = spot + new Vector2(0f, 3f / 300f);
                float r = (10f + 22f * u) / 21f;
                glint.transform.localScale = new Vector3(r, r, 1f);
                glint.color = new Color(1f, 1f, 1f, (1f - u) * fade);
            }
        }
        // The dashes take over where the prints end and run the rest of the way.
        float run = Smooth((t - Aha - 0.05f) / ArrowSeconds);
        float total = along[along.Count - 1];
        float end = Mathf.Lerp(last, total, run);
        int used = 0;
        if (run > 0f && fade > 0.01f)
            for (float d = last; d < end - 1e-4f; d += Dash + Gap)
            {
                float stop = Mathf.Min(d + Dash, end);
                Vector2 a = PointAt(d, out _), b = PointAt(stop, out _);
                SpriteRenderer dash = Pooled(dashes, used++, "Dash", art.Dash, art.Unlit, false);
                dash.enabled = true;
                dash.transform.localPosition = a + new Vector2(0f, Lift);
                Vector2 chord = b - a;
                dash.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(chord.y, chord.x) * Mathf.Rad2Deg);
                dash.transform.localScale = new Vector3(Mathf.Clamp01(chord.magnitude / Dash), 1f, 1f);
                dash.color = new Color(1f, 1f, 1f, fade);
            }
        for (int i = used; i < dashes.Count; i++)
            dashes[i].enabled = false;
        SpriteRenderer head = arrow != null ? arrow : arrow = Make("Arrow", art.Arrow, art.Unlit, false);
        head.enabled = run >= 1f && fade > 0.01f;
        if (head.enabled)
        {
            Vector2 tip = PointAt(total, out Vector2 final);
            head.transform.localPosition = tip + new Vector2(0f, Lift);
            head.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(final.y, final.x) * Mathf.Rad2Deg);
            head.color = new Color(1f, 1f, 1f, fade);
        }
        if (hopIgloo != null)
        {
            float hop = Bump(t, Aha + ArrowSeconds, Aha + ArrowSeconds + HopSeconds);
            hopIgloo.localScale = Vector3.Scale(hopScale, new Vector3(1f - HopNarrow * hop, 1f + HopStretch * hop, 1f));
        }
    }

    private void ShowQuestion(float t)
    {
        SpriteRenderer mark = question != null ? question : question = Make("Question", art.Question, art.Unlit, false);
        float u = (t - Question) / (QuestionFade + 0.5f - Question);
        float fade = 1f - Smooth((t - QuestionFade) / 0.4f);
        mark.enabled = u > 0f && fade > 0.01f;
        if (!mark.enabled)
            return;
        float s = 1.3f * Smooth(u * 5f) - 0.3f * Smooth((u - 0.2f) / 0.15f);
        float bob = 4f * Mathf.Sin(2f * Mathf.PI * u * 1.5f) / 300f;
        mark.transform.localPosition = questionAt + new Vector2(0f, bob);
        mark.transform.localScale = new Vector3(s, s, 1f);
        mark.color = new Color(1f, 1f, 1f, fade);
    }

    private SpriteRenderer Pooled(List<SpriteRenderer> pool, int index, string name, Sprite sprite, Material material,
        bool onGround)
    {
        while (pool.Count <= index)
            pool.Add(Make(name + " " + (pool.Count + 1), sprite, material, onGround));
        return pool[index];
    }

    // A renderer under this trail; `onGround` puts it under its own parent that carries the ground squash.
    private SpriteRenderer Make(string name, Sprite sprite, Material material, bool onGround)
    {
        Transform parent = transform;
        if (onGround)
        {
            parent = new GameObject(name + " Ground").transform;
            parent.SetParent(transform, false);
        }
        var renderer = new GameObject(name).AddComponent<SpriteRenderer>();
        renderer.transform.SetParent(parent, false);
        renderer.sprite = sprite;
        renderer.sharedMaterial = material;
        renderer.sortingOrder = onGround ? 0 : art.OverlayOrder;
        renderer.enabled = false;
        return renderer;
    }

#if UNITY_EDITOR
    private bool editorTicking;

    private void SetEditorTicking(bool on)
    {
        if (on == editorTicking)
            return;
        editorTicking = on;
        if (on)
            UnityEditor.EditorApplication.update += EditorTick;
        else
            UnityEditor.EditorApplication.update -= EditorTick;
    }

    private void EditorTick()
    {
        if (this == null || Application.isPlaying || actor == null)
        {
            SetEditorTicking(false);
            return;
        }
        Tick();
        UnityEditor.SceneView.RepaintAll();
    }
#endif

    private void OnDisable()
    {
#if UNITY_EDITOR
        SetEditorTicking(false);
#endif
        Stop();
    }
}

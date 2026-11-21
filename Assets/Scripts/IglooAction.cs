using UnityEngine;

// What the outside sees while a visitor is inside an igloo. Each kind's timeline is authored for a 4 s stay
// and stretched to the actual one, and it all settles back to rest before the visitor comes out.
// KnockOut: the window lamp flickers off and on and the igloo shakes in bursts about its base
// (Tools/ArtGen/igloo/preview_action.py draws the same curves). The lamp-off pane shows as the lamp goes out.
// Heal: the lamp dims softly, the igloo beats like a heart (lub-dub, quickening) with a mint glow in the
// window, then it hops once with a bright flash, plus signs and sparkles rise from the dome and the lamp
// comes back (Tools/ArtGen/igloo/preview_heal.py draws the same curves).
// Steal: the lamp is turned down, a flashlight spot wanders in the dark window, the igloo creaks a few times
// on tiptoe, a glint, then a fish with "-1" floats off the dome (Tools/ArtGen/igloo/preview_steal.py).
// Poison: the lamp dims, the window glows a sick lime that pulses unevenly, the igloo sways slowly, purple
// bubbles rise from the dome and pop (Tools/ArtGen/igloo/preview_poison.py).
// GameLayout scales the window light by Lamp, the mint heal light by Glow, the lime poison light by Toxic,
// and the flashlight by Torch at TorchPoint.
public sealed class IglooAction : MonoBehaviour
{
    public enum Kind { KnockOut, Heal, Steal, Poison }

    private const float AuthoredSeconds = 4f;

    // ---- knock-out ----
    // Each lamp switch fades over this long, so the lamp flickers rather than blinks.
    private const float Fade = 0.05f;
    // (time in the authored stay, lit) switch points.
    private static readonly (float At, float Lit)[] LampSwitches =
    {
        (0.45f, 0), (0.55f, 1), (0.62f, 0), (0.70f, 1), (0.95f, 0), (1.35f, 1), (1.42f, 0),
        (2.05f, 1), (2.12f, 0), (2.18f, 1), (2.25f, 0), (3.05f, 1), (3.12f, 0), (3.30f, 1),
    };
    // (start, length, strength) in the authored stay; each is a decaying wobble.
    private static readonly (float Start, float Length, float Strength)[] ShakeBursts =
    {
        (0.95f, 0.45f, 1f), (1.5f, 0.55f, 0.8f), (2.3f, 0.6f, 1.15f), (3.0f, 0.25f, 0.45f),
    };
    // Peak tilt (degrees), vertical squash (the dome bulges sideways by half of it) and lift (igloo art
    // canvas pixels) at strength 1, and the wobble frequency.
    private const float TiltDegrees = 2.4f;
    private const float Squash = 0.035f;
    private const float HopCanvasPixels = 7f;
    private const float WobbleHz = 7.5f;

    // ---- heal ----
    // The warm lamp fades down to DimTo over (DimStart, DimEnd) of the authored stay.
    private const float DimStart = 0.35f, DimEnd = 0.9f, DimTo = 0.3f;
    // (time in the authored stay, strength) heartbeats; each is a lub-dub BeatGap seconds apart (not
    // stretched: a heartbeat keeps its own shape).
    private static readonly (float At, float Strength)[] Beats =
    {
        (1.0f, 0.45f), (1.5f, 0.6f), (1.92f, 0.75f), (2.28f, 0.9f), (2.56f, 1f),
    };
    private const float BeatGap = 0.17f;
    // The revival (authored stay time): hop, flash, particles, the lamp back on.
    private const float Pop = 2.75f;
    // Peak uniform swell and extra vertical stretch at beat strength 1.
    private const float Swell = 0.022f, Stretch = 0.012f;
    // The pop's hop (lift in canvas pixels, air time) and landing squash (peak, settle time), in seconds.
    private const float HealHopCanvasPixels = 22f, HopSeconds = 0.32f;
    private const float LandSquash = 0.05f, LandSeconds = 0.35f;

    // ---- steal ----
    // The warm lamp is turned down to StealDimTo over (StealDimStart, StealDimEnd) of the authored stay, and
    // comes back from StealBack until StealBackLead seconds before the stay ends.
    private const float StealDimStart = 0.3f, StealDimEnd = 0.9f, StealDimTo = 0.06f;
    private const float StealBack = 3.35f, StealBackLead = 0.1f;
    // The flashlight is on over (TorchStart, TorchEnd), fading over TorchFade seconds at each end.
    private const float TorchStart = 1f, TorchEnd = 3f, TorchFade = 0.15f;
    // How far the spot wanders from the window centre (canvas px); the spot stays inside the window hole
    // (export_igloo.py checks it), so it needs no mask.
    private static readonly Vector2 SpotReach = new Vector2(16f, 26f);
    // Tiptoe creaks (authored stay time): two tiny alternate tilts each, CreakStep apart, CreakSeconds long.
    private static readonly float[] Creaks = { 1.35f, 1.95f, 2.55f };
    private const float CreakStep = 0.18f, CreakSeconds = 0.16f, CreakDegrees = 0.55f, CreakCanvasPixels = 2f;
    // The grab (authored stay time): a glint at the window, then the fish with "-1" floats off the dome.
    private const float Grab = 3f, GlintSeconds = 0.35f, FishDelay = 0.1f, FishSeconds = 1f;
    // The glint's sprite width at its peak and the fish sprite's width at full size (canvas px).
    private const float GlintCanvasPixels = 76f, FishCanvasPixels = 297f;

    // ---- poison ----
    private const float PoisonDimStart = 0.3f, PoisonDimEnd = 0.9f, PoisonDimTo = 0.3f;
    // The lime glow comes up over (SickStart, SickEnd); the lamp and glow settle from PoisonBack until
    // PoisonBackLead seconds before the stay ends.
    private const float SickStart = 0.7f, SickEnd = 1.4f, PoisonBack = 3.2f, PoisonBackLead = 0.15f;
    // A sick flicker down at this authored time.
    private const float Sag = 2.1f;
    // The sway fades in over (SwayIn, SwayFull) and out over (SwayOut, SwayEnd); peak lean, frequency, squash.
    private const float SwayIn = 0.9f, SwayFull = 1.7f, SwayOut = 3f, SwayEnd = 3.7f;
    private const float SwayDegrees = 2.2f, SwayHz = 0.62f, SwaySquash = 0.014f;
    // Bubbles start evenly over (BubblesStart, BubblesEnd) plus a jitter; each pops for PopShare of its life.
    private const float BubblesStart = 1.2f, BubblesEnd = 2.75f, PopShare = 0.12f;
    // (start jitter s, x from the dome's top, life s, rise, drift, size, wobble phase), canvas px: the same
    // values as preview_poison.py's bubble_plan (Random(7)).
    private static readonly (float Jitter, float X, float Life, float Rise, float Drift, float Size, float Phase)[] Bubbles =
    {
        (-0.0211f, -160.61f, 0.8953f, 155.79f, 2.87f, 82.80f, 2.1517f),
        (-0.0530f, 3.42f, 0.7112f, 184.69f, -34.41f, 73.17f, 2.8187f),
        (-0.0091f, 150.35f, 0.7371f, 167.86f, 10.19f, 103.17f, 5.2370f),
        (0.0093f, -47.53f, 0.9929f, 153.73f, 28.68f, 80.14f, 2.1368f),
        (-0.0427f, -175.82f, 0.7925f, 215.29f, -25.54f, 90.36f, 5.7951f),
        (0.0167f, -58.70f, 0.8643f, 155.02f, -35.23f, 77.21f, 3.5330f),
        (0.0216f, -33.31f, 0.7942f, 196.84f, -3.75f, 80.49f, 3.7899f),
        (0.0353f, 91.54f, 0.7732f, 195.95f, 2.02f, 100.63f, 2.9711f),
        (0.0275f, -97.55f, 0.9941f, 159.45f, -6.55f, 96.50f, 2.3806f),
        (-0.0418f, -5.08f, 0.7118f, 203.46f, 21.17f, 90.06f, 0.6045f),
        (0.0451f, -85.68f, 0.9086f, 197.55f, 6.39f, 85.97f, 1.6867f),
    };
    // The pop sprite is this many times the popped bubble's ring diameter wide (preview_poison.py POP_SPAN).
    private const float PopSpan = 2.2f;

    // Unlit particles, positions in igloo art canvas pixels (y down) from the base pivot. Heal: plus signs
    // from the dome's top and a sparkle burst around it at the pop, a twinkle at the window on the stronger
    // beats. Steal: the glint and the fish. Poison: the bubbles and their pops.
    private enum Look { Plus, Spark, Fish, Bubble }
    private struct Particle
    {
        public Look Look;
        public float Start, Life;   // seconds, already stretched to the stay
        public Vector2 From, Move;  // canvas px from the base pivot, y down
        public float Size, Spin;    // sprite width in canvas px at full size, degrees over the life
        public float Phase;         // bubble wobble phase
    }
    private const int PlusCount = 3, BurstCount = 9;
    // Where each plus sign starts, canvas px from the dome's top (y down).
    private static readonly Vector2[] PlusOffsets = { new Vector2(-150f, 40f), new Vector2(10f, -10f), new Vector2(160f, 50f) };
    // The most particles any kind uses: the heal's plus signs, burst and one twinkle per beat after the first.
    private const int ParticleCount = PlusCount + BurstCount + 4;

    // The look of the heal, steal and poison cues (GameLayout builds it).
    public struct EffectArt
    {
        public SpriteRenderer HealPane, PoisonPane, TorchSpot;
        public Sprite Plus, Sparkle, Fish, Bubble, Pop;
        public Material Material;
        public int SortingOrder;
    }

    private Transform body;
    private SpriteRenderer darkPane, healPane, poisonPane, torchSpot;
    private EffectArt art;
    private SpriteRenderer[] particleRenderers;
    private readonly Particle[] particles = new Particle[ParticleCount];
    private int particleCount;
    private Vector2 apexPixels, windowPixels, windowPoint, particleOrigin;
    private Vector3 restPosition;
    private float canvasPixelsPerUnit;
    private float duration, elapsed;
    private bool playing;
    private Kind kind;

    // Lamp brightness, 1 lit, 0 off (above 1 briefly as the heal ends).
    public float Lamp { get; private set; } = 1f;
    // Mint heal glow in the window, 0..1.
    public float Glow { get; private set; }
    // Lime poison glow in the window, 0..1.
    public float Toxic { get; private set; }
    // Flashlight level, 0..1, and its spot in the igloo's local units from its pivot.
    public float Torch { get; private set; }
    public Vector2 TorchPoint { get; private set; }
    public bool Playing => playing;
    public Kind Current => kind;
    // Particles drawn right now.
    public int VisibleParticles { get; private set; }

    // `body` is the igloo's transform (pivot at the base); `darkPane` the lamp-off pane over the window.
    public void Setup(Transform body, SpriteRenderer darkPane, float canvasPixelsPerUnit)
    {
        this.body = body;
        this.darkPane = darkPane;
        this.canvasPixelsPerUnit = canvasPixelsPerUnit;
        restPosition = body.localPosition;
        Rest();
    }

    // Heal, steal and poison look: the mint and lime panes over the window and the flashlight spot (all on
    // the igloo), and particle renderers under `particleParent` (unrotated, unscaled by the action) around
    // `basePoint`, the igloo's base pivot in that parent's space. `apex` and `window` are the dome's top and
    // the window, in the igloo's local units from its pivot.
    public void SetupEffects(EffectArt art, Transform particleParent, Vector2 basePoint, Vector2 apex, Vector2 window)
    {
        this.art = art;
        healPane = art.HealPane;
        poisonPane = art.PoisonPane;
        torchSpot = art.TorchSpot;
        particleOrigin = basePoint;
        windowPoint = window;
        apexPixels = new Vector2(apex.x, -apex.y) * canvasPixelsPerUnit;
        windowPixels = new Vector2(window.x, -window.y) * canvasPixelsPerUnit;
        particleRenderers = new SpriteRenderer[ParticleCount];
        for (int i = 0; i < ParticleCount; i++)
        {
            var item = new GameObject("Particle " + (i + 1)).AddComponent<SpriteRenderer>();
            item.transform.SetParent(particleParent, false);
            item.sharedMaterial = art.Material;
            item.sortingOrder = art.SortingOrder;
            item.enabled = false;
            particleRenderers[i] = item;
        }
        Rest();
    }

    // Plays the knock-out action over a stay of `seconds` (restarts if already playing).
    public void Play(float seconds) => Play(seconds, Kind.KnockOut);

    // Plays `action` over a stay of `seconds` (restarts if already playing).
    public void Play(float seconds, Kind action)
    {
        Rest();
        kind = action;
        duration = Mathf.Max(0.01f, seconds);
        elapsed = 0f;
        playing = true;
        PlanParticles(duration);
        Tick(0f);
    }

    public void Stop()
    {
        playing = false;
        Rest();
    }

    private void Update()
    {
        if (playing)
            Tick(Time.deltaTime);
    }

    public void Tick(float seconds)
    {
        if (!playing)
            return;
        elapsed += seconds;
        if (elapsed >= duration)
        {
            Stop();
            return;
        }
        switch (kind)
        {
            case Kind.Heal:
            {
                SampleHeal(elapsed, duration, out float lamp, out float glow, out Vector2 scale, out float lift);
                Apply(lamp, glow, 0f, 0f, Vector2.zero, 0f, scale, lift / canvasPixelsPerUnit);
                break;
            }
            case Kind.Steal:
            {
                SampleSteal(elapsed, duration, out float lamp, out float torch, out Vector2 spot, out float tilt, out float lift);
                Apply(lamp, 0f, 0f, torch, spot, tilt, Vector2.one, lift / canvasPixelsPerUnit);
                break;
            }
            case Kind.Poison:
            {
                SamplePoison(elapsed, duration, out float lamp, out float toxic, out float tilt, out float squash);
                Apply(lamp, 0f, toxic, 0f, Vector2.zero, tilt, new Vector2(1f + squash / 2f, 1f - squash), 0f);
                break;
            }
            default:
            {
                Sample(elapsed, duration, out float lamp, out float tilt, out float squash, out float lift);
                Apply(lamp, 0f, 0f, 0f, Vector2.zero, tilt, new Vector2(1f + squash / 2f, 1f - squash),
                    lift * HopCanvasPixels / canvasPixelsPerUnit);
                break;
            }
        }
        ShowParticles(elapsed);
    }

    // Knock-out: lamp (0..1), tilt (degrees), squash and lift (fraction of the peak hop) at `time` into a `stay`.
    public static void Sample(float time, float stay, out float lamp, out float tilt, out float squash, out float lift)
    {
        float k = stay / AuthoredSeconds;
        lamp = 1f;
        foreach (var (at, lit) in LampSwitches)
        {
            float start = at * k;
            if (time >= start)
                lamp = time >= start + Fade ? lit : lamp + (lit - lamp) * (time - start) / Fade;
        }
        tilt = squash = lift = 0f;
        foreach (var (start, length, strength) in ShakeBursts)
        {
            float u = (time - start * k) / (length * k);
            if (u < 0f || u > 1f)
                continue;
            float envelope = strength * Mathf.Sin(Mathf.PI * Mathf.Min(1f, u * 3f) / 2f) * Mathf.Pow(1f - u, 1.3f);
            float phase = 2f * Mathf.PI * WobbleHz * (time - start * k);
            tilt += TiltDegrees * envelope * Mathf.Sin(phase);
            squash += Squash * envelope * Mathf.Abs(Mathf.Sin(phase));
            lift += envelope * Mathf.Abs(Mathf.Cos(phase));
        }
    }

    // Heal: warm lamp (1 normal), mint glow (0..1), body scale about the base and lift (canvas pixels)
    // at `time` into a `stay`.
    public static void SampleHeal(float time, float stay, out float lamp, out float glow, out Vector2 scale,
        out float lift)
    {
        float k = stay / AuthoredSeconds;
        float dimEnd = DimEnd * k, pop = Pop * k;
        lamp = 1f - (1f - DimTo) * SmoothStep(DimStart * k, dimEnd, time);
        float u = time - pop;
        if (u > 0f)
            lamp = DimTo + (1f - DimTo) * SmoothStep(0f, 0.3f, u) + (u < 0.7f ? 0.35f * Mathf.Sin(Mathf.PI * u / 0.7f) : 0f);

        float beat = 0f;
        foreach (var (at, strength) in Beats)
            beat += strength * (Pulse(time - at * k) + 0.6f * Pulse(time - at * k - BeatGap));
        float hum = 0.3f * SmoothStep(dimEnd - 0.2f, dimEnd + 0.3f, time) * (1f - SmoothStep(pop + 0.1f, pop + 0.9f, time));
        float flash = time >= pop - 0.03f ? Mathf.Exp(-Mathf.Max(0f, u) / 0.25f) : 0f;
        glow = Mathf.Min(1f, hum + 0.7f * beat + flash);

        float sx = 1f + Swell * beat, sy = 1f + (Swell + Stretch) * beat;
        lift = 0f;
        if (u >= 0f && u < HopSeconds)
        {
            float air = Mathf.Sin(Mathf.PI * u / HopSeconds);
            lift = HealHopCanvasPixels * air;
            sy += 0.03f * air;    // stretched in the air
            sx -= 0.015f * air;
        }
        else if (u >= HopSeconds)
        {
            float v = (u - HopSeconds) / LandSeconds;
            if (v < 1f)
            {
                float squash = LandSquash * Mathf.Exp(-3f * v) * Mathf.Cos(2.5f * Mathf.PI * v);
                sy -= squash;
                sx += squash / 2f;
            }
        }
        scale = new Vector2(sx, sy);
    }

    // Steal: warm lamp (1 normal), flashlight level (0..1), the spot's offset from the window centre (canvas
    // pixels, y down), tilt (degrees) and lift (canvas pixels) at `time` into a `stay`.
    public static void SampleSteal(float time, float stay, out float lamp, out float torch, out Vector2 spot,
        out float tilt, out float lift)
    {
        float k = stay / AuthoredSeconds;
        lamp = 1f - (1f - StealDimTo) * SmoothStep(StealDimStart * k, StealDimEnd * k, time)
            * (1f - SmoothStep(StealBack * k, stay - StealBackLead, time));
        float a = TorchStart * k, b = TorchEnd * k, u = time - a;
        float level = SmoothStep(a, a + TorchFade, time) * (1f - SmoothStep(b - TorchFade, b, time));
        // The beam swings past now and then.
        float flick = 1f - 0.18f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(2f * Mathf.PI * 3.1f * u)), 8f);
        torch = level * flick;
        // The search pauses (holds still) now and then.
        float warp = u - 0.12f * Mathf.Sin(2f * Mathf.PI * u / 0.9f);
        spot = new Vector2(SpotReach.x * Mathf.Sin(2f * Mathf.PI * 0.47f * warp + 0.6f),
            SpotReach.y * Mathf.Sin(2f * Mathf.PI * 0.73f * warp));
        tilt = lift = 0f;
        for (int i = 0; i < Creaks.Length; i++)
            for (int step = 0; step < 2; step++)
            {
                float v = (time - Creaks[i] * k - CreakStep * step) / CreakSeconds;
                if (v < 0f || v > 1f)
                    continue;
                float s = Mathf.Sin(Mathf.PI * v);
                tilt += ((i + step) % 2 == 0 ? CreakDegrees : -CreakDegrees) * s;
                lift += CreakCanvasPixels * s;
            }
    }

    // Poison: warm lamp (1 normal), lime glow (0..1), tilt (degrees) and squash at `time` into a `stay`.
    public static void SamplePoison(float time, float stay, out float lamp, out float toxic, out float tilt,
        out float squash)
    {
        float k = stay / AuthoredSeconds;
        float back = 1f - SmoothStep(PoisonBack * k, stay - PoisonBackLead, time);
        lamp = 1f - (1f - PoisonDimTo) * SmoothStep(PoisonDimStart * k, PoisonDimEnd * k, time) * back;
        // Two slow waves and an occasional sag.
        float wave = 0.72f + 0.16f * Mathf.Sin(2f * Mathf.PI * 0.9f * time) + 0.12f * Mathf.Sin(2f * Mathf.PI * 1.7f * time + 1.3f);
        float sag = (time - Sag * k) / 0.12f;
        toxic = SmoothStep(SickStart * k, SickEnd * k, time) * back * Mathf.Max(0f, wave - 0.35f * Mathf.Exp(-sag * sag));
        float envelope = SmoothStep(SwayIn * k, SwayFull * k, time) * (1f - SmoothStep(SwayOut * k, SwayEnd * k, time));
        float phase = 2f * Mathf.PI * SwayHz * (time - SwayIn * k);
        tilt = SwayDegrees * envelope * Mathf.Sin(phase);
        squash = SwaySquash * envelope * Mathf.Sin(2f * phase + 0.8f);
    }

    // One heartbeat thump: quick rise, softer fall (`u` seconds since the thump).
    private static float Pulse(float u) => u < 0f ? Mathf.Exp(-(u / 0.045f) * (u / 0.045f)) : Mathf.Exp(-u / 0.11f);

    private static float SmoothStep(float a, float b, float t)
    {
        float u = Mathf.Clamp01((t - a) / (b - a));
        return u * u * (3f - 2f * u);
    }

    private void PlanParticles(float stay)
    {
        particleCount = 0;
        if (kind == Kind.Heal)
            PlanHeal(stay);
        else if (kind == Kind.Steal)
            PlanSteal(stay);
        else if (kind == Kind.Poison)
            PlanPoison(stay);
    }

    private void PlanHeal(float stay)
    {
        float k = stay / AuthoredSeconds, pop = Pop * k;
        for (int i = 0; i < PlusCount; i++)
        {
            Vector2 offset = PlusOffsets[i];
            particles[particleCount++] = new Particle
            {
                Look = Look.Plus, Start = pop + 0.1f * i * k, Life = 0.95f * k,
                From = apexPixels + offset, Move = new Vector2(0.25f * offset.x, -160f),
                Size = 112f - 10f * i,
            };
        }
        for (int i = 0; i < BurstCount; i++)
        {
            float a = (-160f + i * 140f / 8f) * Mathf.Deg2Rad;
            var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            particles[particleCount++] = new Particle
            {
                Look = Look.Spark, Start = pop + 0.04f * (i % 3), Life = 0.6f * k,
                From = apexPixels + new Vector2(0f, 120f) + 240f * dir, Move = 90f * dir,
                Size = 46f + 10f * (i % 2), Spin = 90f,
            };
        }
        for (int i = 1; i < Beats.Length; i++)
            particles[particleCount++] = new Particle
            {
                Look = Look.Spark, Start = Beats[i].At * k, Life = 0.4f,
                From = windowPixels + new Vector2(-70f, -80f), Move = new Vector2(-20f, -40f),
                Size = 40f + 20f * Beats[i].Strength, Spin = 60f,
            };
    }

    private void PlanSteal(float stay)
    {
        float k = stay / AuthoredSeconds, grab = Grab * k, start = grab + FishDelay;
        particles[particleCount++] = new Particle
        {
            Look = Look.Spark, Start = grab, Life = GlintSeconds, From = windowPixels, Size = GlintCanvasPixels,
        };
        // Gone before the stay ends.
        particles[particleCount++] = new Particle
        {
            Look = Look.Fish, Start = start, Life = Mathf.Min(FishSeconds, stay - 0.05f - start),
            From = apexPixels + new Vector2(-40f, 60f), Move = new Vector2(150f, -170f), Size = FishCanvasPixels,
        };
    }

    private void PlanPoison(float stay)
    {
        float k = stay / AuthoredSeconds, b0 = BubblesStart * k, b1 = BubblesEnd * k, end = stay - PoisonBackLead;
        for (int i = 0; i < Bubbles.Length; i++)
        {
            var (jitter, x, life, rise, drift, size, phase) = Bubbles[i];
            float start = b0 + (b1 - b0) * i / (Bubbles.Length - 1) + jitter;
            // Popped before the stay ends.
            particles[particleCount++] = new Particle
            {
                Look = Look.Bubble, Start = start, Life = Mathf.Min(life, end - 0.2f - start),
                From = apexPixels + new Vector2(x, 70f + 0.35f * Mathf.Abs(x)), Move = new Vector2(drift, -rise),
                Size = size, Phase = phase,
            };
        }
    }

    private void ShowParticles(float time)
    {
        VisibleParticles = 0;
        if (particleRenderers == null)
            return;
        for (int i = 0; i < particleRenderers.Length; i++)
        {
            SpriteRenderer item = particleRenderers[i];
            if (item == null)
                continue;
            Particle p = particles[i];
            float u = i < particleCount && p.Life > 0f ? (time - p.Start) / p.Life : -1f;
            if (u < 0f || u > (p.Look == Look.Bubble ? 1f + PopShare : 1f))
            {
                item.enabled = false;
                continue;
            }
            Vector2 at;
            Sprite sprite;
            float width, alpha = 1f, angle = 0f, stretch = 1f;
            switch (p.Look)
            {
                case Look.Plus:
                {
                    float e = 1f - (1f - u) * (1f - u);
                    at = p.From + p.Move * e + new Vector2(14f * Mathf.Sin(2f * Mathf.PI * 1.4f * u), 0f);
                    width = p.Size * Mathf.Min(1f, u / 0.15f) * (1.15f - 0.15f * Mathf.Min(1f, u / 0.3f));
                    alpha = 1f - SmoothStep(0.6f, 1f, u);
                    angle = 12f * Mathf.Sin(2f * Mathf.PI * u);
                    sprite = art.Plus;
                    break;
                }
                case Look.Fish:
                {
                    float e = 1f - (1f - u) * (1f - u);
                    at = p.From + p.Move * e + new Vector2(10f * Mathf.Sin(2f * Mathf.PI * 1.2f * u), 0f);
                    width = p.Size * Mathf.Min(1f, u / 0.15f) * (1.1f - 0.1f * Mathf.Min(1f, u / 0.3f));
                    alpha = 1f - SmoothStep(0.6f, 1f, u);
                    sprite = art.Fish;
                    break;
                }
                case Look.Bubble:
                {
                    float e = 1f - (1f - Mathf.Min(u, 1f)) * (1f - Mathf.Min(u, 1f));
                    at = p.From + new Vector2(p.Move.x * e + 16f * Mathf.Sin(2f * Mathf.PI * 1.6f * u + p.Phase), p.Move.y * e);
                    if (u <= 1f)
                    {
                        float wobble = 1f + 0.07f * Mathf.Sin(2f * Mathf.PI * 4f * u);
                        width = p.Size * Mathf.Min(1f, u / 0.2f) * (0.8f + 0.3f * u) * wobble;
                        stretch = 1f / (wobble * wobble);
                        sprite = art.Bubble;
                    }
                    else
                    {
                        float v = (u - 1f) / PopShare;
                        width = p.Size * 1.1f * PopSpan * (1f + 0.9f * v);
                        alpha = 1f - v;
                        sprite = art.Pop;
                    }
                    break;
                }
                default:
                {
                    float e = 1f - (1f - u) * (1f - u) * (1f - u);
                    at = p.From + p.Move * e;
                    width = p.Size * Mathf.Sin(Mathf.PI * u);
                    angle = p.Spin * u;
                    sprite = art.Sparkle;
                    break;
                }
            }
            if (sprite == null)
            {
                item.enabled = false;
                continue;
            }
            if (item.sprite != sprite)
                item.sprite = sprite;
            // Divide by the sprite's own width in canvas pixels.
            float scale = width / (sprite.rect.width / sprite.pixelsPerUnit * canvasPixelsPerUnit);
            item.transform.localPosition = particleOrigin + new Vector2(at.x, -at.y) / canvasPixelsPerUnit;
            item.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
            item.transform.localScale = new Vector3(scale, scale * stretch, 1f);
            item.color = new Color(1f, 1f, 1f, alpha);
            item.enabled = scale > 0.001f && alpha > 0.001f;
            if (item.enabled)
                VisibleParticles++;
        }
    }

    private void Rest()
    {
        Apply(1f, 0f, 0f, 0f, Vector2.zero, 0f, Vector2.one, 0f);
        VisibleParticles = 0;
        if (particleRenderers != null)
            foreach (SpriteRenderer item in particleRenderers)
                if (item != null)
                    item.enabled = false;
    }

    // `spot`: the flashlight spot's offset from the window centre, canvas pixels (y down).
    private void Apply(float lamp, float glow, float toxic, float torch, Vector2 spot, float tilt, Vector2 scale, float lift)
    {
        Lamp = lamp;
        Glow = glow;
        Toxic = toxic;
        Torch = torch;
        TorchPoint = windowPoint + new Vector2(spot.x, -spot.y) / Mathf.Max(1f, canvasPixelsPerUnit);
        if (body != null)
        {
            body.localPosition = restPosition + Vector3.up * lift;
            body.localRotation = Quaternion.Euler(0f, 0f, tilt);
            body.localScale = new Vector3(scale.x, scale.y, 1f);
        }
        if (darkPane != null)
        {
            float dark = 1f - Mathf.Min(1f, lamp);
            darkPane.color = new Color(1f, 1f, 1f, dark);
            darkPane.enabled = dark > 0.001f;
        }
        if (healPane != null)
        {
            healPane.color = new Color(1f, 1f, 1f, glow);
            healPane.enabled = glow > 0.004f;
        }
        if (poisonPane != null)
        {
            poisonPane.color = new Color(1f, 1f, 1f, toxic);
            poisonPane.enabled = toxic > 0.004f;
        }
        if (torchSpot != null)
        {
            torchSpot.transform.localPosition = TorchPoint;
            torchSpot.color = new Color(1f, 1f, 1f, torch);
            torchSpot.enabled = torch > 0.004f;
        }
    }
}

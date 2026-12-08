using System;
using System.Collections.Generic;
using UnityEngine;

// Runs one penguin along ground routes. Home route: from its slot into its own igloo and back out. In:
// plays the run cycle, opens the door ahead of it, shows it only through the doorway once it is past the
// door plane, darkens it in the tunnel, hides it at the end and closes the door behind it. Out: the same
// route backwards; the door opens as it sets off from the tunnel and closes once it is clear of the leaf,
// and it stops on its slot facing the middle again. Either run can be reversed midway.
// Visit: from its own tunnel (or its slot) along a route around the domes into another igloo's tunnel,
// a wait inside, then back into its own igloo (the same route when it set off from there). Each door opens as the penguin comes
// near it or sets off inside it, and closes once the penguin is clear of the leaf or has gone in.
// Knocked out (KnockOut): it can no longer go in or visit. Run out of its igloo, it walks out dizzy (spiral
// eyes, stars circling its head) just far enough for its door to close behind it (the same distance for every
// igloo), faints backwards and lies there for good (Fainting, then Down); knocked out while standing on its
// slot, it faints there.
// Fishing (GoFishing): out of its own igloo (or from its slot) along a route to a stand point beside the ice
// hole, a catch or miss clip there facing the hole (rod, line and fish on a Tackle renderer in front; the
// catch's sparkles and "+1" unlit on a Fish Effect renderer), then back into its own igloo.
// Belly slide (SetupSlide, PenguinSlideClip): on a run whose way in the open (past the start door's leaf, up
// to the end door's leaf or the route's end) is long enough, it dives once it is out (intro, by time), slides
// on its belly the whole way along the route's bends (loop, frames by distance; the loop is stretched so a
// whole number of loops fits), then slows down and gets up where it arrives (outro, by time) and runs the last
// bit; shorter routes are run all the way. Lying, the sprite turns about PenguinSlideClip.PivotLift toward the
// way it slides on screen, following bends smoothly; it flips between facing right and left only once the way
// has turned well past straight up or down.
// In Edit mode it ticks from EditorApplication.update, so previews animate while the Editor is unfocused.
[ExecuteAlways]
public sealed class PenguinRunner : MonoBehaviour
{
    // Run art: 16 frames per 0.38 s cycle, feet planted at 0.5512 units/s; frames advance with distance.
    public const int RunFrames = 16;
    public const float CycleDistance = 0.5512f * 0.38f;
    public const float DoorSeconds = 0.45f;
    private static readonly Color InsideTint = new Color(0.22f, 0.25f, 0.32f);

    // Knocked-out art (PenguinDizzy/Faint/Down sheets, Tools/ArtGen/penguin/faint.py): the dizzy walk loop
    // (frames follow distance), the fall (by time) and lying down (looped by time). The fall starts from the
    // walk at loop position FaintStartLoop, so the walk out is stretched to end there.
    public const int DizzyFrames = 24, FaintFrames = 29, DownFrames = 36;
    public const float DizzyLoopDistance = 0.330667f;
    // The art's own pace (units/s); faster walks play the loop faster, since frames follow distance.
    public const float DizzyArtSpeed = 0.393651f;
    public const float FaintStartLoop = 0.275f;
    public const float FaintSeconds = 1.449f;
    public const float DownSeconds = 2.52f;
    // The name rises clear of the stars while dizzy and sits lower over the lying penguin.
    private const float DizzyNameLift = 0.08f, DownNameLift = -0.2f;
    // The walk out slows to a stop over this last stretch, this far past the point its door's leaf no
    // longer reaches (the door closes behind it as it stops).
    private const float DizzyStopDistance = 0.15f;
    public const float FaintPastDoorClear = 0.35f;

    // Fishing art (Tools/ArtGen/penguin/export_fishing.py), 15 frames/s by time. Body and outfit sheets hold
    // every frame; the tackle and effect sheets leave out their empty frames before First (and after).
    public const float FishFramesPerSecond = 15f;
    public const int CatchFrames = 81, MissFrames = 84;
    public const int CatchTackleFirst = 3, CatchTackleFrames = 74, MissTackleFirst = 3, MissTackleFrames = 71;
    public const int CatchEffectFirst = 61, CatchEffectFrames = 16;

    // Belly slide: run at least this far into the open before the dive, and keep the lying penguin's nose
    // (SlideNose ahead of the reference) this far short of where the way in the open ends.
    public const float SlideStartMargin = 0.1f, SlideEndMargin = 0.1f, SlideNose = 0.4f;
    // Shortest loop part worth a slide (units); shorter ways are run.
    public const float SlideMinLoop = 0.8f;
    // How fast a sliding penguin turns toward a bend (degrees per second), and how far past straight up or
    // down the way must turn before it flips to face the other side.
    private const float SlideTurnSpeed = 270f, SlideFlipMargin = 15f;
    // The name drops over the lying penguin.
    private const float SlideNameLift = -0.25f;

    // Visiting: on the way to another igloo; Guest: inside it; Returning: on the way back.
    // Fainting: falling over on its slot; Down: lying there, knocked out for good.
    // GoingFishing: on the way to the ice hole; Fishing: the clip there; FishReturning: on the way home.
    // GoingToAct: on the way to a spot to play a clip there (GoAct, e.g. a role action); Acting: the clip;
    // ActReturning: on the way home.
    public enum State
    {
        Idle, RunningIn, Inside, RunningOut, Visiting, Guest, Returning, Fainting, Down, GoingFishing, Fishing,
        FishReturning, GoingToAct, Acting, ActReturning,
    }

    // A ground route in the parent's local units. A door at either end belongs to the tunnel that end of
    // the route lies in; its Clear distance is the point in front of the door that the open leaf does not
    // reach.
    [Serializable]
    public sealed class Route
    {
        public Vector2[] Points;
        public float[] Distances;   // ground distance of each point from the start
        public bool[] Masked;       // past a doorway plane: only visible through the opening
        public float[] Shades;      // 0 at a doorway, 1 deep in a tunnel
        public IglooDoor StartDoor;
        public float StartClear;
        public IglooDoor EndDoor;
        public float EndClear;

        public float Length => Distances != null && Distances.Length > 0 ? Distances[Distances.Length - 1] : 0f;
        public bool Valid => Points != null && Points.Length >= 2;
    }

    private struct DoorDrive
    {
        public float Timer;
        public bool Opening, Closing, Released;
    }

    [SerializeField, HideInInspector] private SpriteRenderer body;
    [SerializeField, HideInInspector] private SpriteRenderer clothes;
    [SerializeField, HideInInspector] private Renderer label;
    [SerializeField, HideInInspector] private Sprite idleBody, idleClothes;
    [SerializeField, HideInInspector] private Sprite[] runBody, runClothes;
    [SerializeField, HideInInspector] private Color clothesColor = Color.white;
    [SerializeField, HideInInspector] private bool idleFlip;
    [SerializeField, HideInInspector] private Route home;
    [SerializeField, HideInInspector] private Sprite[] dizzyBody, dizzyClothes, faintBody, faintClothes, downBody, downClothes;
    [SerializeField, HideInInspector] private Vector3 labelRest;
    [SerializeField, HideInInspector] private SpriteRenderer tackle, effect;
    [SerializeField, HideInInspector] private Sprite[] catchBody, catchClothes, catchTackle, catchEffect, catchEffectFlipped;
    [SerializeField, HideInInspector] private Sprite[] missBody, missClothes, missTackle;
    private bool fishCatch, fishFlip;
    [SerializeField, HideInInspector] private Sprite[] slideBody, slideClothes;
    [SerializeField, HideInInspector] private bool slides = true;
    private enum SlidePart { None, Intro, Loop, Outro }
    private SlidePart slidePart;
    // Progress is the distance covered in the way the penguin runs (travelled, or Length - travelled walking
    // a route backwards). A planned slide dives once progress passes slideFrom on the run frame the intro
    // comes out of, and starts its outro at slideOutroAt.
    private bool slidePlanned, slideForward, slideFlip;
    private float slideFrom, slideOutroAt, slideOrigin, slideTime, slideLoop, slideLoopFrames, slideHeading;
    private float slideOutroStretch = 1f;
    private float[] slideDive;

    private Route route, returnRoute;
    private State state;
    private float travelled, stride, speed, waitLeft;
    private bool waitingForDoor, knockedOut;
    private float dizzyScale = 1f, clipTime;
    private Vector2 faintPosition;
    // Act (GoAct): the clip's frames and pace, where it plays (the feet pivot) and its facing.
    private Sprite[] actBody, actClothes;
    private float actFps, actSortY = float.NaN, actLabelLift;
    private Vector2 actPosition;
    private bool actFlip, actLoop, actWaiting;
    // Within this ground distance of an act's spot, its depth order may come from actSortY.
    private const float ActSortReach = 0.8f;
    private bool faintFlip;
    [SerializeField, HideInInspector] private float dizzySpeed = DizzyArtSpeed;
    private DoorDrive startDrive, endDrive;
    private double lastTick;

    public State Current => state;
    // Diving, sliding on its belly or getting up again (part of a run).
    public bool Sliding => slidePart != SlidePart.None;
    // Slide on long ways (off: always run).
    public bool Slides
    {
        get => slides;
        set
        {
            slides = value;
            if (!value)
                slidePlanned = false;
        }
    }
    public bool KnockedOut => knockedOut;
    // Voted out: it jumped into the ice hole (GameLayout.Eliminate) and is gone until the game ends; it never
    // runs, visits, fishes or acts again.
    private bool gone;
    public bool Gone => gone;
    public void MarkGone() => gone = true;
    // Distance along the home route (from the slot) where a dizzy walk out stops and the penguin faints.
    public float FaintDistance => Mathf.Max(0f, DoorClearDistance - FaintPastDoorClear);
    // Where it fainted (layout units), once Fainting or Down.
    public Vector2 FaintPosition => faintPosition;
    // Ground speed of the dizzy walk out, units/s.
    public float DizzySpeed
    {
        get => dizzySpeed;
        set
        {
            dizzySpeed = Mathf.Max(0.05f, value);
            if (Dizzy)
                speed = dizzySpeed;
        }
    }
    // Raised when a visitor has gone in at the end of a visit route: the igloo's door and the stay in seconds.
    public event Action<IglooDoor, float> GuestArrived;

    // A visitor seen by the owner of the igloo it visits: a black shape with no name (who it is stays hidden).
    private static readonly Color SilhouetteTint = new Color(0.05f, 0.05f, 0.07f);
    public bool Silhouette { get; set; }
    // Share of a segment's length that must go sideways before the penguin turns to face that way (~20°).
    private const float FlipMinSideways = 0.34f;
    // A silhouette's trip: it sets off from a point in the open while inside its igloo (its own door stays
    // shut) and, back at that point, vanishes, counted as inside again.
    public bool Phantom { get; set; }

    // While a guest: stays inside only `seconds` more (an ambush waits until its target is home).
    public void EndStayIn(float seconds)
    {
        if (state == State.Guest)
            waitLeft = Mathf.Max(0f, seconds);
    }
    public bool IsInside => state == State.Inside;
    public bool IsRunning => state == State.RunningIn || state == State.RunningOut
        || state == State.Visiting || state == State.Returning || state == State.GoingFishing
        || state == State.FishReturning || state == State.GoingToAct || state == State.ActReturning;
    public bool IsActing => state == State.GoingToAct || state == State.Acting || state == State.ActReturning;
    public bool IsVisiting => state == State.Visiting || state == State.Guest || state == State.Returning;
    public bool IsFishing => state == State.GoingFishing || state == State.Fishing || state == State.FishReturning;
    // The clip played at the hole: true a catch, false a miss (meaningful while IsFishing).
    public bool FishCatch => fishCatch;
    // Seconds into the clip at the hole (while Fishing).
    public float FishingTime => state == State.Fishing ? clipTime : 0f;
    // Seconds into the act's clip at its spot (0 while it waits there), or -1 when it is not acting.
    public float ActTime => state == State.Acting ? clipTime : -1f;
    public static float FishingSeconds(bool caught) => (caught ? CatchFrames : MissFrames) / FishFramesPerSecond;
    // Home route: own door, its length and clear distance, and its points (slot first).
    public IglooDoor Door => home?.EndDoor;
    public float PathLength => home?.Length ?? 0f;
    public float DoorClearDistance => home?.EndClear ?? 0f;
    public IReadOnlyList<Vector2> Path => home?.Points;
    // The visit under way (null otherwise) and the distance travelled along it.
    public Route VisitRoute => IsVisiting ? route : null;
    public float Travelled => travelled;
    // Hidden at the far end of a tunnel, waiting for its door to open before walking out.
    public bool WaitingForDoor => waitingForDoor;
    // Depth sorting shared with the igloos: lower on screen (nearer the camera) draws on top.
    // Steps of three: a penguin's outfit takes the next order and its fishing tackle the one after. About
    // 40..930 over the walk area: above the background (-10) and below the names (GameLayout.NameOrder).
    public static int DepthOrder(float y) => 450 - 3 * Mathf.RoundToInt(y * 30f);

    public void Setup(SpriteRenderer body, SpriteRenderer clothes, Renderer label, Sprite[] runBody,
        Sprite[] runClothes)
    {
        this.body = body;
        this.clothes = clothes;
        this.label = label;
        idleBody = body.sprite;
        idleClothes = clothes.sprite;
        this.runBody = runBody;
        this.runClothes = runClothes;
        clothesColor = clothes.color;
        idleFlip = body.flipX;
        if (label != null)
            labelRest = label.transform.localPosition;
    }

    // Knocked-out art: dizzy walk, fall and lying frames (body and outfit layers, same pivot as the others).
    public void SetupKnockOut(Sprite[] dizzyBody, Sprite[] dizzyClothes, Sprite[] faintBody, Sprite[] faintClothes,
        Sprite[] downBody, Sprite[] downClothes)
    {
        this.dizzyBody = dizzyBody;
        this.dizzyClothes = dizzyClothes;
        this.faintBody = faintBody;
        this.faintClothes = faintClothes;
        this.downBody = downBody;
        this.downClothes = downClothes;
    }

    // Fishing art and its two extra renderers (children of the penguin): the tackle in front of the outfit,
    // the effect unlit above everything (its order is set by the caller).
    public void SetupFishing(SpriteRenderer tackle, SpriteRenderer effect, Sprite[] catchBody, Sprite[] catchClothes,
        Sprite[] catchTackle, Sprite[] catchEffect, Sprite[] catchEffectFlipped, Sprite[] missBody, Sprite[] missClothes,
        Sprite[] missTackle)
    {
        this.tackle = tackle;
        this.effect = effect;
        this.catchBody = catchBody;
        this.catchClothes = catchClothes;
        this.catchTackle = catchTackle;
        this.catchEffect = catchEffect;
        this.catchEffectFlipped = catchEffectFlipped;
        this.missBody = missBody;
        this.missClothes = missClothes;
        this.missTackle = missTackle;
        tackle.enabled = effect.enabled = false;
    }

    // Goes fishing along `go` (from the own tunnel when inside, from the slot when idle there) to its stand
    // point beside the hole, plays the catch (`caught`) or miss clip there facing left when `faceLeft`, then
    // runs home along `back` (from that stand point into the own tunnel). False if the penguin is knocked
    // out, busy, or the routes do not start and end where it is.
    public bool GoFishing(Route go, Route back, float unitsPerSecond, bool caught, bool faceLeft)
    {
        if (knockedOut || gone || go == null || !go.Valid || go.EndDoor != null || back == null || !back.Valid
            || back.StartDoor != null || back.EndDoor != Door || tackle == null
            || Vector2.Distance(go.Points[go.Points.Length - 1], back.Points[0]) > 1e-4f)
            return false;
        if (state == State.Inside ? go.StartDoor != Door : state != State.Idle || go.StartDoor != null)
            return false;
        returnRoute = back;
        fishCatch = caught;
        fishFlip = faceLeft;
        travelled = 0f;
        Begin(go, State.GoingFishing, unitsPerSecond);
        return true;
    }

    // Belly slide art (PenguinSlide/PenguinOutfitSlide sheets, PenguinSlideClip.Frames each).
    public void SetupSlide(Sprite[] slideBody, Sprite[] slideClothes)
    {
        this.slideBody = slideBody;
        this.slideClothes = slideClothes;
    }

    // The part of `route` in the open a penguin may slide along (route distances): from past the start door's
    // leaf (or the start) to short of the end door's leaf (or the end).
    public static void SlideSpan(Route route, out float from, out float to)
    {
        from = route.StartDoor != null ? route.StartClear : 0f;
        to = route.EndDoor != null ? route.EndClear : route.Length;
    }

    // Speeds of a slide at run speed `run` (units/s). The dive comes out of the run at the run's speed, so the
    // art plays SlidePaceAt times faster than drawn (never slower than drawn). On the belly (user requirement:
    // sliding is the fast way across, at one even speed once lying) it goes BellyTopRun times the run, from
    // the moment it lies flat in the dive until the outro, whose slow-down starts from that speed.
    public const float BellyTopRun = 4f;
    public static float SlidePaceAt(float run) => Mathf.Max(1f, run / PenguinSlideClip.RunSpeed);
    public static float BellySpeedAt(float run) =>
        Mathf.Max(PenguinSlideClip.SlideSpeed * SlidePaceAt(run), run * BellyTopRun);

    // The dive: intro frames 0 .. LoopEntryFrame - 1 (out of the run, the dive, the landing settle). From
    // LoopEntryFrame on, the intro's poses are the loop's (intro frame i is loop frame i - (IntroFrames -
    // LoopFrames)), so the loop takes over there at loop frame LoopEntryPhase. Frames play by time at the
    // slide's pace; the ground the dive covers is stretched so its speed climbs from the run's (after
    // DiveRunFrames) to the belly speed at LyingFrame (flat on the belly) and stays there.
    public const int DiveRunFrames = 5, LyingFrame = 17, LoopEntryFrame = 25;
    public const int LoopEntryPhase = LoopEntryFrame - (PenguinSlideClip.IntroFrames - PenguinSlideClip.LoopFrames);
    public static float DiveSeconds => LoopEntryFrame / PenguinSlideClip.FramesPerSecond;

    // Ground (units) the dive has covered at each of its frames, at run speed `run`.
    public static float[] DiveDistances(float run)
    {
        float[] art = PenguinSlideClip.IntroDistance;
        float pace = SlidePaceAt(run), belly = BellySpeedAt(run);
        float frame = 1f / PenguinSlideClip.FramesPerSecond;
        float lyingStep = belly * frame / pace;
        float runStep = art[DiveRunFrames] - art[DiveRunFrames - 1];
        var d = new float[LoopEntryFrame + 1];
        for (int k = 0; k < LoopEntryFrame; k++)
        {
            // The art's dive surges past the lying step; here it only ever speeds up, never overshoots.
            float step = art[k + 1] - art[k];
            if (k >= LyingFrame)
                step = lyingStep;
            else if (k >= DiveRunFrames)
                step = Mathf.Lerp(runStep, lyingStep, (k - DiveRunFrames + 1) / (float)(LyingFrame - DiveRunFrames + 1));
            d[k + 1] = d[k] + step;
        }
        return d;
    }

    // The outro's slow-down on the belly is stretched to start at the belly speed; the rise keeps the art's
    // ground.
    public static float OutroStretchAt(float run)
    {
        float start = (PenguinSlideClip.OutroDistance[1] - PenguinSlideClip.OutroDistance[0])
            * PenguinSlideClip.FramesPerSecond * SlidePaceAt(run);
        return Mathf.Max(1f, BellySpeedAt(run) / Mathf.Max(1e-4f, start));
    }

    private static float OutroDistanceAt(float time, float stretch)
    {
        float d = ClipDistance(PenguinSlideClip.OutroDistance, time);
        if (time <= OutroRiseSeconds)
            return d * stretch;
        float rise = ClipDistance(PenguinSlideClip.OutroDistance, OutroRiseSeconds);
        return rise * stretch + (d - rise);
    }

    // Farthest the outro gets from where it starts (it comes back a little as it gets up).
    public static float OutroReachAt(float run)
    {
        float stretch = OutroStretchAt(run), reach = 0f;
        for (int i = 0; i < PenguinSlideClip.OutroDistance.Length; i++)
            reach = Mathf.Max(reach, OutroDistanceAt(i / PenguinSlideClip.FramesPerSecond, stretch));
        return reach;
    }

    // Shortest way in the open that a penguin running at `run` slides along rather than runs (units).
    public static float SlideMinSpanAt(float run) => SlideStartMargin + CycleDistance
        + DiveDistances(run)[LoopEntryFrame] + SlideMinLoop + OutroReachAt(run) + SlideNose + SlideEndMargin;

    // Whether a penguin running all of `route` at `run` slides along it.
    public static bool SlidesAlong(Route route, float run)
    {
        if (route == null || !route.Valid)
            return false;
        SlideSpan(route, out float from, out float to);
        return to - from >= SlideMinSpanAt(run);
    }

    private float Progress(float distance) => slideForward ? distance : route.Length - distance;

    // Plans a slide along the rest of the current route's way in the open, ahead of the penguin.
    private void PlanSlide(bool forward)
    {
        slidePlanned = false;
        if (!slides || knockedOut || slideBody == null || slideBody.Length != PenguinSlideClip.Frames
            || slideClothes == null || slideClothes.Length != PenguinSlideClip.Frames || !route.Valid)
            return;
        slideForward = forward;
        SlideSpan(route, out float from, out float to);
        float start = forward ? from : route.Length - to, end = forward ? to : route.Length - from;
        slideFrom = Mathf.Max(start + SlideStartMargin, Progress(travelled));
        slideDive = DiveDistances(speed);
        slideOutroStretch = OutroStretchAt(speed);
        slideOutroAt = end - SlideEndMargin - SlideNose - OutroReachAt(speed);
        slidePlanned = slideOutroAt - (slideFrom + CycleDistance + slideDive[LoopEntryFrame]) >= SlideMinLoop;
    }

    // Starts the planned slide once the penguin is past slideFrom, on the run frame the intro comes out of
    // (so the run hands over without a jump). A fast run moves several run frames per tick (2.5 at speed 2
    // and 60 fps), so it starts when this tick reached or passed that frame (from `strideBefore`), not only
    // when it lands on it: at some frame rates the run kept skipping it and slid late or never.
    private void TryStartSlide(float strideBefore)
    {
        if (!slidePlanned)
            return;
        float at = Progress(travelled);
        float from = strideBefore / CycleDistance * RunFrames - PenguinSlideClip.RunEndFrame;
        float to = stride / CycleDistance * RunFrames - PenguinSlideClip.RunEndFrame;
        bool onFrame = Mathf.FloorToInt(to) - RunFrames * Mathf.FloorToInt(to / RunFrames) == 0;
        bool passed = Mathf.FloorToInt(to / RunFrames) > Mathf.FloorToInt(from / RunFrames);
        if (at < slideFrom || !onFrame && !passed)
            return;
        slidePlanned = false;
        if (slideOutroAt - (at + slideDive[LoopEntryFrame]) < SlideMinLoop)
            return;
        slidePart = SlidePart.Intro;
        slideTime = 0f;
        slideOrigin = at;
        slideFlip = body.flipX;
        slideHeading = WayHeading(travelled);
    }

    // Moves a slide on by `seconds` and puts the penguin where it is (travelled).
    private void TickSlide(float seconds)
    {
        float at, pace = SlidePace;
        if (slidePart == SlidePart.Intro)
        {
            slideTime += seconds * pace;
            if (slideTime < DiveSeconds)
                at = slideOrigin + ClipDistance(slideDive, slideTime);
            else
            {
                // On the belly at one speed up to the outro; the loop's frames play by time at the slide's pace,
                // fitted so it ends on its last frame (whole loops counted from LoopEntryPhase).
                float loopStart = slideOrigin + slideDive[LoopEntryFrame];
                float length = Mathf.Max(0.01f, slideOutroAt - loopStart);
                float frames = length / BellySpeed * pace * PenguinSlideClip.FramesPerSecond;
                int loops = Mathf.Max(1, Mathf.RoundToInt((frames + LoopEntryPhase) / PenguinSlideClip.LoopFrames));
                slideLoopFrames = loops * PenguinSlideClip.LoopFrames - LoopEntryPhase;
                slideLoop = (slideTime - DiveSeconds) / pace * BellySpeed;
                slideOrigin = loopStart;
                slidePart = SlidePart.Loop;
                at = loopStart + slideLoop;
            }
        }
        else if (slidePart == SlidePart.Loop)
        {
            slideLoop += BellySpeed * seconds;
            at = slideOrigin + slideLoop;
        }
        else
        {
            slideTime = AdvanceOutro(slideTime, seconds, pace, RisePace);
            at = slideOrigin + OutroDistanceAt(slideTime, slideOutroStretch);
        }
        if (slidePart == SlidePart.Loop && slideOrigin + slideLoop >= slideOutroAt)
        {
            slideTime = (slideOrigin + slideLoop - slideOutroAt) / BellySpeed * pace;
            slideOrigin = slideOutroAt;
            slidePart = SlidePart.Outro;
            at = slideOrigin + OutroDistanceAt(slideTime, slideOutroStretch);
        }
        if (slidePart == SlidePart.Outro && slideTime >= PenguinSlideClip.OutroSeconds)
        {
            // Up again: the run goes on from the top of its cycle.
            slidePart = SlidePart.None;
            stride = 0f;
        }
        travelled = Mathf.Clamp(slideForward ? at : route.Length - at, 0f, route.Length);
        // Turn toward the way it goes; flip only well past straight up or down.
        slideHeading = Mathf.MoveTowardsAngle(slideHeading, WayHeading(travelled), SlideTurnSpeed * seconds);
        float side = Mathf.Abs(Mathf.DeltaAngle(0f, slideHeading));
        if (!slideFlip && side > 90f + SlideFlipMargin)
            slideFlip = true;
        else if (slideFlip && side < 90f - SlideFlipMargin)
            slideFlip = false;
    }

    // The sprite's turn toward the slide's heading: from facing right, or flipped from facing left.
    // How much faster than the art the slide plays: the intro comes out of the run at the run's speed, so the
    // belly part goes SlideSpeed / RunSpeed times the run (never slower than the art's own pace).
    public float SlidePace => SlidePaceAt(speed);

    // The game runs at 2 (user requirement), faster than the art's 1.1: the rise gains no ground, so at the
    // art's pace it would cost more than the belly saves. It speeds up with the run, but at most RiseMaxPace
    // so getting up never looks hurried.
    public const float RiseMaxPace = 1.5f;
    public float RisePace => Mathf.Min(SlidePace, RiseMaxPace);

    public float BellySpeed => BellySpeedAt(speed);

    // Clip time (s) of the outro's first frame that leaves the belly; the rise plays at RisePace.
    private static readonly float OutroRiseSeconds = FirstRiseFrame() / PenguinSlideClip.FramesPerSecond;

    private static int FirstRiseFrame()
    {
        for (int i = 0; i < PenguinSlideClip.OutroLying.Length; i++)
            if (PenguinSlideClip.OutroLying[i] < 1f)
                return Mathf.Max(0, i - 1);
        return PenguinSlideClip.OutroLying.Length;
    }

    // Moves outro clip time on by `seconds`: at the slide's pace while on the belly, at `rise` after.
    private static float AdvanceOutro(float time, float seconds, float pace, float rise)
    {
        if (time >= OutroRiseSeconds)
            return time + seconds * rise;
        float belly = time + seconds * pace;
        return belly <= OutroRiseSeconds ? belly : OutroRiseSeconds + (belly - OutroRiseSeconds) / pace * rise;
    }

    private float SlideAngle => slideFlip ? Mathf.DeltaAngle(180f, slideHeading) : Mathf.DeltaAngle(0f, slideHeading);

    // Screen direction (degrees from right, counterclockwise) of the route at `distance`, the way it runs.
    private float WayHeading(float distance)
    {
        float[] distances = route.Distances;
        int i = 1;
        while (i < distances.Length - 1 && distances[i] < distance)
            i++;
        Vector2 way = (route.Points[i] - route.Points[i - 1]) * (slideForward ? 1f : -1f);
        return Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg;
    }

    private static float ClipDistance(float[] distance, float seconds)
    {
        float f = Mathf.Clamp(seconds * PenguinSlideClip.FramesPerSecond, 0f, distance.Length - 1);
        int i = Mathf.Min(Mathf.FloorToInt(f), distance.Length - 2);
        return Mathf.Lerp(distance[i], distance[i + 1], f - i);
    }

    // Knocks the penguin out for good. Inside its igloo, it comes out dizzy on its next run out (one
    // already under way turns dizzy); standing on its slot, it faints there. Going in or visiting, it takes
    // effect once it is back inside.
    public void KnockOut()
    {
        if (knockedOut)
            return;
        knockedOut = true;
        if (state == State.Idle)
            StartFaint(home != null && home.Valid ? home.Points[0] : (Vector2)transform.localPosition, idleFlip);
        else if (state == State.RunningOut)
            Begin(home, State.RunningOut, dizzySpeed);
    }

    // Home route from the penguin's feet on its slot into its own tunnel (EndDoor is its own door).
    public void SetHome(Route path)
    {
        home = path;
        route = path;
        state = State.Idle;
        ShowIdle();
    }

    // Inspector preview only (GameLayout's Knock Out field): undoes a knock-out, so dragging the field
    // through other slots leaves only the chosen one knocked out. In a match a knock-out lasts until the end.
    internal void UndoKnockOutPreview()
    {
        if (!knockedOut)
            return;
        knockedOut = false;
        if (state == State.Fainting || state == State.Down)
        {
            state = State.Idle;
            route = home;
            ShowIdle();
        }
        else
            LiftLabel(0f);
    }

    // From the slot (or turning back from a run out) into the igloo.
    public void RunIntoIgloo(float unitsPerSecond)
    {
        if (knockedOut || gone || Sliding)
            return;
        if (state == State.Idle)
            travelled = 0f;
        else if (state != State.RunningOut)
            return;
        Begin(home, State.RunningIn, unitsPerSecond);
    }

    // From inside the igloo (or turning back from a run in) out to the slot.
    public void RunOutOfIgloo(float unitsPerSecond)
    {
        if (gone || Sliding)
            return;
        if (state == State.Inside)
            travelled = PathLength;
        else if (state != State.RunningIn)
            return;
        // Out of its own door it is itself again: a silhouette trip that ran into the morning ended inside and
        // was sent straight out, still black and nameless, and stayed so on its slot (idle frames never redraw
        // the tint).
        Silhouette = Phantom = false;
        Begin(home, State.RunningOut, knockedOut ? dizzySpeed : unitsPerSecond);
    }

    // Visit along `visit` (from the own tunnel when inside, from the slot when idle there), stay inside
    // for `waitSeconds`, then come back along `back` walked backwards (a route from the own tunnel into
    // the same igloo, so the penguin ends inside its own igloo), or along `visit` when `back` is null.
    // False if the penguin is busy or the routes do not start where it is.
    public bool Visit(Route visit, Route back, float unitsPerSecond, float waitSeconds)
    {
        if (knockedOut || gone || visit == null || !visit.Valid || visit.EndDoor == null)
            return false;
        bool fromOpen = Phantom && state == State.Inside && visit.StartDoor == null;
        if (!fromOpen && (state == State.Inside ? visit.StartDoor != Door : state != State.Idle || visit.StartDoor != null))
            return false;
        if (back != null && (!back.Valid || back.EndDoor != visit.EndDoor))
            return false;
        returnRoute = back;
        waitLeft = Mathf.Max(0f, waitSeconds);
        travelled = 0f;
        Begin(visit, State.Visiting, unitsPerSecond);
        return true;
    }

    private void Begin(Route next, State run, float unitsPerSecond)
    {
        if (next == null || !next.Valid)
            return;
        if (next != route)
        {
            // Door drives follow their doors to the new route; a door left mid-close finishes at once.
            DoorDrive oldStart = startDrive, oldEnd = endDrive;
            startDrive = Carry(route, oldStart, oldEnd, next.StartDoor);
            endDrive = Carry(route, oldStart, oldEnd, next.EndDoor);
            Release(route?.StartDoor, oldStart, next);
            Release(route?.EndDoor, oldEnd, next);
            route = next;
        }
        state = run;
        speed = Mathf.Max(0.01f, unitsPerSecond);
        slidePart = SlidePart.None;
        if (Dizzy)
        {
            if (travelled <= FaintDistance)
            {
                StartFaint(transform.localPosition, body.flipX);
                return;
            }
            // Stretch the dizzy stride so the walk stops exactly at the fall's start pose.
            float loops = (travelled - FaintDistance) / DizzyLoopDistance;
            float whole = Mathf.Max(0f, Mathf.Round(loops - FaintStartLoop));
            dizzyScale = loops > 1e-4f ? (whole + FaintStartLoop) / loops : 1f;
            stride = 0f;
        }
        startDrive.Opening = endDrive.Opening = false;
        startDrive.Released = endDrive.Released = false;
        // Setting off from the far end of a tunnel: wait there, hidden, until its door is fully open, then
        // walk out of the dark tunnel.
        bool fromStart = run == State.RunningIn || run == State.Visiting || run == State.GoingFishing
            || run == State.FishReturning || run == State.GoingToAct || run == State.ActReturning;
        IglooDoor exitDoor = fromStart ? route.StartDoor : route.EndDoor;
        waitingForDoor = exitDoor != null && exitDoor.Open < 0.999f
            && (fromStart ? route.Masked[0] && travelled <= 1e-4f
                : route.Masked[route.Masked.Length - 1] && travelled >= route.Length - 1e-4f);
        SetVisible(!waitingForDoor);
        PlanSlide(fromStart);
        lastTick = Now;
        Tick(0f);
#if UNITY_EDITOR
        SetEditorTicking(!Application.isPlaying);
#endif
    }

    private static DoorDrive Carry(Route old, DoorDrive oldStart, DoorDrive oldEnd, IglooDoor door)
    {
        if (door != null && old != null && old.StartDoor == door)
            return oldStart;
        if (door != null && old != null && old.EndDoor == door)
            return oldEnd;
        return default;
    }

    private static void Release(IglooDoor door, DoorDrive drive, Route next)
    {
        if (door != null && drive.Closing && door != next.StartDoor && door != next.EndDoor)
            door.Open = 0f;
    }

    // Raised when an act's clip starts at its spot, and when it ends there (before the way home).
    public event Action ActStarted, ActFinished;

    // Out of its own igloo (or from its slot) along `go` to a spot, the clip there (body and outfit frames,
    // same pivot as the others, at `fps`) with its feet pivot at `position` facing left if `flip`, then home
    // along `back` into its own igloo. `back` null: it is gone after the clip (hidden, counted as inside).
    // `loop`: the clip plays over and over until ReleaseAct, then ends with its current round. `sortY`: the
    // ground y its depth order follows near the spot (e.g. in front of an igloo it stands right against).
    // `labelLift`: units the name rises during the clip (over a clip that jumps). `wait`: at the spot it holds
    // the clip's first frame until BeginActClip (to start together with someone else). False if it is busy
    // or knocked out, or the routes do not fit.
    public bool GoAct(Route go, Route back, float unitsPerSecond, Sprite[] bodyFrames, Sprite[] clothesFrames,
        float fps, Vector2 position, bool flip, bool loop = false, float sortY = float.NaN, float labelLift = 0f,
        bool wait = false)
    {
        if (knockedOut || gone || go == null || !go.Valid || go.EndDoor != null || bodyFrames == null
            || clothesFrames == null || bodyFrames.Length == 0 || bodyFrames.Length != clothesFrames.Length || fps <= 0f
            || back != null && (!back.Valid || back.StartDoor != null || back.EndDoor != (Phantom ? null : Door)))
            return false;
        bool fromOpen = Phantom && state == State.Inside && go.StartDoor == null;
        if (!fromOpen && (state == State.Inside ? go.StartDoor != Door : state != State.Idle || go.StartDoor != null))
            return false;
        returnRoute = back;
        actBody = bodyFrames;
        actClothes = clothesFrames;
        actFps = fps;
        actPosition = position;
        actFlip = flip;
        actLoop = loop;
        actSortY = sortY;
        actLabelLift = labelLift;
        actWaiting = wait;
        travelled = 0f;
        Begin(go, State.GoingToAct, unitsPerSecond);
        return true;
    }

    // Lets a looping act end with the round it is playing.
    public void ReleaseAct() => actLoop = false;

    // Starts the clip of an act that waits at its spot (GoAct's `wait`).
    public void BeginActClip() => actWaiting = false;

    private void ShowAct()
    {
        int frame = Mathf.Min(actBody.Length - 1, Mathf.FloorToInt(clipTime * actFps + 1e-4f));
        Show(actPosition, actBody[frame], actClothes[frame], actFlip, false, 0f);
        LiftLabel(actLabelLift);
    }

    // Advances the run (or the wait inside) by `seconds`; Update calls it with the frame time.
    public void Tick(float seconds)
    {
        startDrive.Timer += seconds;
        endDrive.Timer += seconds;
        if (route == null || !route.Valid)
            return;
        bool forward = state == State.RunningIn || state == State.Visiting || state == State.GoingFishing
            || state == State.FishReturning || state == State.GoingToAct || state == State.ActReturning;
        bool backward = state == State.RunningOut || state == State.Returning;
        if (waitingForDoor && (forward || backward))
        {
            IglooDoor exitDoor = forward ? route.StartDoor : route.EndDoor;
            if (exitDoor == null || exitDoor.Open >= 0.999f)
                waitingForDoor = false;
            else
            {
                DriveDoor(route.EndDoor, ref endDrive, true, route.EndClear, forward);
                DriveDoor(route.StartDoor, ref startDrive, false, route.StartClear, forward);
                ApplyDoor(route.StartDoor, ref startDrive);
                ApplyDoor(route.EndDoor, ref endDrive);
                return;
            }
        }
        if (state == State.Fainting || state == State.Down)
        {
            clipTime += seconds;
            if (state == State.Fainting && clipTime >= FaintSeconds)
            {
                state = State.Down;
                clipTime -= FaintSeconds;
            }
            ShowKnockedOut();
        }
        else if (state == State.Acting)
        {
            clipTime = actWaiting ? 0f : clipTime + seconds;
            float length = actBody.Length / actFps;
            if (actLoop && clipTime >= length)
                clipTime -= length;
            if (clipTime >= length)
            {
                ActFinished?.Invoke();
                Route back = returnRoute;
                returnRoute = null;
                travelled = 0f;
                if (back != null)
                    Begin(back, State.ActReturning, speed);
                else
                {
                    // Gone (e.g. into the water): hidden, counted as inside its igloo.
                    state = State.Inside;
                    SetVisible(false);
                }
                return;
            }
            ShowAct();
        }
        else if (state == State.Fishing)
        {
            clipTime += seconds;
            if (clipTime >= FishingSeconds(fishCatch))
            {
                // Home from the stand point, where the fishing route ended.
                tackle.enabled = effect.enabled = false;
                Route back = returnRoute;
                returnRoute = null;
                travelled = 0f;
                Begin(back, State.FishReturning, speed);
                return;
            }
            ShowFishing();
        }
        if (Sliding && (forward || backward))
            TickSlide(seconds);
        else if (forward)
        {
            float next = Mathf.Min(travelled + speed * seconds, route.Length);
            float strideBefore = stride;
            stride += next - travelled;
            travelled = next;
            TryStartSlide(strideBefore);
        }
        else if (backward)
        {
            // Dizzy, it slows down over the last stretch to its slot.
            float stop = Dizzy ? FaintDistance : 0f;
            float pace = Dizzy
                ? Mathf.Lerp(0.35f, 1f, Mathf.SmoothStep(0f, 1f, (travelled - stop) / DizzyStopDistance))
                : 1f;
            float next = Mathf.Max(travelled - speed * pace * seconds, stop);
            float strideBefore = stride;
            stride += travelled - next;
            travelled = next;
            if (!Dizzy)
                TryStartSlide(strideBefore);
        }
        if (forward || backward)
        {
            DriveDoor(route.EndDoor, ref endDrive, true, route.EndClear, forward);
            DriveDoor(route.StartDoor, ref startDrive, false, route.StartClear, forward);
            Place(travelled, forward);
            if (backward && Dizzy && travelled <= FaintDistance)
                StartFaint(transform.localPosition, body.flipX);
            else if (forward && travelled >= route.Length && state == State.GoingToAct)
            {
                state = State.Acting;
                clipTime = 0f;
                ShowAct();
                ActStarted?.Invoke();
            }
            else if (forward && travelled >= route.Length && state == State.GoingFishing)
            {
                state = State.Fishing;
                clipTime = 0f;
                ShowFishing();
            }
            else if (forward && travelled >= route.Length)
            {
                bool guest = state == State.Visiting;
                Arrive(guest ? State.Guest : State.Inside, ref endDrive);
                if (guest)
                    GuestArrived?.Invoke(route.EndDoor, waitLeft);
            }
            else if (backward && travelled <= 0f)
            {
                if (route.StartDoor != null || Phantom)
                    Arrive(State.Inside, ref startDrive);
                else
                {
                    state = State.Idle;
                    route = home;
                    ShowIdle();
                }
            }
        }
        else if (state == State.Guest)
        {
            waitLeft -= seconds;
            if (waitLeft <= 0f)
            {
                // Both routes end deep in the same tunnel, so switching there is seamless.
                Route back = returnRoute ?? route;
                returnRoute = null;
                if (back != route)
                    travelled = back.Length;
                Begin(back, State.Returning, speed);
            }
        }
        ApplyDoor(route.StartDoor, ref startDrive);
        ApplyDoor(route.EndDoor, ref endDrive);
    }

    // Hidden inside a tunnel; the door there closes behind the penguin.
    private void Arrive(State inside, ref DoorDrive drive)
    {
        state = inside;
        if (inside == State.Inside)
            Phantom = false;
        SetVisible(false);
        StartDoor(ref drive, false);
    }

    // A door at one end of the route (`atEnd`: the end the route runs into). Moving toward it, it opens as
    // the penguin comes within a door's opening time of the clear point; moving away, it stays open while
    // the penguin is still between the door and the clear point and closes once it is past.
    private void DriveDoor(IglooDoor door, ref DoorDrive drive, bool atEnd, float clear, bool forward)
    {
        if (door == null)
            return;
        float beyond = atEnd ? travelled - clear : clear - travelled;
        if (forward == atEnd)
        {
            if (!drive.Opening && beyond > -(speed * DoorSeconds + 0.15f))
                StartDoor(ref drive, true);
        }
        else if (!drive.Released)
        {
            if (beyond > 0f)
            {
                if (!drive.Opening)
                    StartDoor(ref drive, true);
            }
            else
            {
                drive.Released = true;
                StartDoor(ref drive, false);
            }
        }
    }

    private static void StartDoor(ref DoorDrive drive, bool open)
    {
        if (open ? drive.Opening : drive.Closing)
            return;
        drive.Opening = open;
        drive.Closing = !open;
        drive.Timer = 0f;
    }

    // Opens over DoorSeconds, never closing a door that is already open, and closes the same way.
    private static void ApplyDoor(IglooDoor door, ref DoorDrive drive)
    {
        if (door == null)
            return;
        float eased = Mathf.SmoothStep(0f, 1f, drive.Timer / DoorSeconds);
        if (drive.Opening)
            door.Open = Mathf.Max(door.Open, eased);
        else if (drive.Closing)
        {
            door.Open = Mathf.Min(door.Open, 1f - eased);
            drive.Closing = drive.Timer < DoorSeconds;
        }
    }

    private static double Now =>
#if UNITY_EDITOR
        UnityEditor.EditorApplication.timeSinceStartup;
#else
        Time.realtimeSinceStartupAsDouble;
#endif

    private bool Active => IsRunning || state == State.Guest || state == State.Fainting || state == State.Down
        || state == State.Fishing || state == State.Acting || startDrive.Closing || endDrive.Closing;
    private bool Dizzy => knockedOut && state == State.RunningOut;

    private void Update()
    {
        if (Application.isPlaying && Active)
            Tick(Time.deltaTime);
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
        if (this == null || Application.isPlaying || !Active)
        {
            SetEditorTicking(false);
            return;
        }
        double now = Now;
        Tick(Mathf.Min((float)(now - lastTick), 0.1f));
        lastTick = now;
        UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
        UnityEditor.SceneView.RepaintAll();
    }

    private void OnDisable() => SetEditorTicking(false);
#endif

    // `forward`: moving along the route (toward its end) rather than back toward its start.
    private void Place(float distance, bool forward)
    {
        float[] distances = route.Distances;
        Vector2[] points = route.Points;
        int i = 1;
        while (i < distances.Length - 1 && distances[i] < distance)
            i++;
        float span = distances[i] - distances[i - 1];
        float t = span > 0f ? Mathf.Clamp01((distance - distances[i - 1]) / span) : 1f;
        Vector2 position = Vector2.Lerp(points[i - 1], points[i], t);
        float dx = (points[i].x - points[i - 1].x) * (forward ? 1f : -1f);
        // Turns to face left or right only on a segment that clearly goes sideways: on a nearly vertical way
        // the small left-right wiggles between route points flipped the penguin back and forth every segment.
        bool flip = Mathf.Abs(dx) > FlipMinSideways * span ? dx < 0f : body.flipX;
        Sprite bodySprite, clothesSprite;
        float lying = 0f;
        if (Sliding)
        {
            int slide;
            if (slidePart == SlidePart.Intro)
            {
                slide = Mathf.Min(LoopEntryFrame - 1,
                    Mathf.FloorToInt(slideTime * PenguinSlideClip.FramesPerSecond + 1e-4f));
                lying = PenguinSlideClip.IntroLying[slide];
            }
            else if (slidePart == SlidePart.Loop)
            {
                float length = Mathf.Max(0.01f, slideOutroAt - slideOrigin);
                int last = LoopEntryPhase + Mathf.RoundToInt(slideLoopFrames) - 1;
                int phase = Mathf.Min(last, LoopEntryPhase
                    + Mathf.FloorToInt(Mathf.Clamp01(slideLoop / length) * slideLoopFrames + 1e-4f));
                slide = PenguinSlideClip.IntroFrames + phase % PenguinSlideClip.LoopFrames;
                lying = 1f;
            }
            else
            {
                int k = Mathf.Min(PenguinSlideClip.OutroFrames - 1,
                    Mathf.FloorToInt(slideTime * PenguinSlideClip.FramesPerSecond + 1e-4f));
                slide = PenguinSlideClip.IntroFrames + PenguinSlideClip.LoopFrames + k;
                lying = PenguinSlideClip.OutroLying[k];
            }
            bodySprite = slideBody[slide];
            clothesSprite = slideClothes[slide];
            flip = slideFlip;
        }
        else if (Dizzy)
        {
            int dizzy = Mathf.FloorToInt(stride * dizzyScale / DizzyLoopDistance * DizzyFrames + 1e-3f) % DizzyFrames;
            bodySprite = dizzyBody[dizzy];
            clothesSprite = dizzyClothes[dizzy];
        }
        else
        {
            int frame = Mathf.FloorToInt(stride / CycleDistance * RunFrames) % RunFrames;
            bodySprite = runBody[frame];
            clothesSprite = runClothes[frame];
        }
        // A segment between a masked and an open point counts as outside, whichever way it is walked.
        bool inside = route.Masked[i] && route.Masked[i - 1]
            || route.Masked[i] && t >= 1f || route.Masked[i - 1] && t <= 0f;
        float shade = Mathf.Lerp(route.Shades[i - 1], route.Shades[i], t);
        Show(position, bodySprite, clothesSprite, flip, inside, shade);
        if (Sliding)
            Tilt(position, SlideAngle * lying);
        LiftLabel(Dizzy ? DizzyNameLift : SlideNameLift * lying);
        // The doorway mask draws the penguin in front of the igloo, over a closed or half-open leaf too, so
        // in a tunnel it shows only once that tunnel's door is fully open (e.g. setting off from inside).
        IglooDoor tunnelDoor = distance > route.Length * 0.5f ? route.EndDoor : route.StartDoor;
        body.enabled = clothes.enabled = !(inside && tunnelDoor != null && tunnelDoor.Open < 0.999f);
    }

    private void Show(Vector2 position, Sprite bodySprite, Sprite clothesSprite, bool flip, bool inside, float shade)
    {
        transform.localPosition = new Vector3(position.x, position.y, transform.localPosition.z);
        transform.localRotation = Quaternion.identity;
        var interaction = inside ? SpriteMaskInteraction.VisibleInsideMask : SpriteMaskInteraction.None;
        if (body.maskInteraction != interaction || clothes.maskInteraction != interaction)
        {
            body.maskInteraction = clothes.maskInteraction = interaction;
            // Unity 6000.6: after a mask interaction change the outfit kept drawing with the body's texture
            // (white parts in the player color, no hat or sweater) until its sprite was reassigned; later
            // frame changes did not fix it. Clearing the sprites makes the assignment below rebuild them.
            body.sprite = null;
            clothes.sprite = null;
        }
        body.sprite = bodySprite;
        clothes.sprite = clothesSprite;
        body.flipX = clothes.flipX = flip;
        Color tint = Color.Lerp(Color.white, InsideTint, shade);
        body.color = Silhouette ? SilhouetteTint : tint;
        clothes.color = Silhouette ? SilhouetteTint : clothesColor * tint;
        bool near = IsActing && !float.IsNaN(actSortY) && Vector2.Distance(position, actPosition) < ActSortReach;
        int order = DepthOrder(near ? actSortY : position.y);
        body.sortingOrder = order;
        clothes.sortingOrder = order + 1;
        if (tackle != null)
            tackle.sortingOrder = order + 2;
        if (label != null)
            label.enabled = !inside && !Silhouette;
    }

    // Standing on the slot: idle art, facing the middle.
    private void ShowIdle()
    {
        Show(home != null && home.Valid ? home.Points[0] : (Vector2)transform.localPosition,
            idleBody, idleClothes, idleFlip, false, 0f);
        LiftLabel(0f);
        stride = 0f;
    }

    // The fall at `position` facing as `flip` (it falls backwards), then lying down for good.
    private void StartFaint(Vector2 position, bool flip)
    {
        faintPosition = position;
        faintFlip = flip;
        state = State.Fainting;
        route = home;
        clipTime = 0f;
        SetVisible(true);
        ShowKnockedOut();
        lastTick = Now;
#if UNITY_EDITOR
        SetEditorTicking(!Application.isPlaying);
#endif
    }

    private void ShowKnockedOut()
    {
        if (state == State.Fainting)
        {
            int frame = Mathf.Min(FaintFrames - 1, Mathf.FloorToInt(clipTime / FaintSeconds * FaintFrames));
            Show(faintPosition, faintBody[frame], faintClothes[frame], faintFlip, false, 0f);
            LiftLabel(Mathf.Lerp(DizzyNameLift, DownNameLift, Mathf.SmoothStep(0f, 1f, clipTime / FaintSeconds)));
        }
        else
        {
            int frame = Mathf.FloorToInt(Mathf.Repeat(clipTime, DownSeconds) / DownSeconds * DownFrames) % DownFrames;
            Show(faintPosition, downBody[frame], downClothes[frame], faintFlip, false, 0f);
            LiftLabel(DownNameLift);
        }
    }

    // The clip at the hole: body and outfit, plus the tackle and the catch's effects while they draw.
    private void ShowFishing()
    {
        int frames = fishCatch ? CatchFrames : MissFrames;
        int frame = Mathf.Min(frames - 1, Mathf.FloorToInt(clipTime * FishFramesPerSecond + 1e-4f));
        Vector2 stand = route.Points[route.Points.Length - 1];
        Show(stand, (fishCatch ? catchBody : missBody)[frame], (fishCatch ? catchClothes : missClothes)[frame],
            fishFlip, false, 0f);
        LiftLabel(0f);
        int tackleFrame = frame - (fishCatch ? CatchTackleFirst : MissTackleFirst);
        Sprite[] tackleSprites = fishCatch ? catchTackle : missTackle;
        tackle.enabled = tackleFrame >= 0 && tackleFrame < tackleSprites.Length;
        if (tackle.enabled)
            tackle.sprite = tackleSprites[tackleFrame];
        tackle.flipX = fishFlip;
        int effectFrame = frame - CatchEffectFirst;
        effect.enabled = fishCatch && effectFrame >= 0 && effectFrame < CatchEffectFrames;
        if (effect.enabled)
            // Flipped penguins use the sheet whose "+1" is pre-mirrored, so it reads normally.
            effect.sprite = (fishFlip ? catchEffectFlipped : catchEffect)[effectFrame];
        effect.flipX = fishFlip;
    }

    // Turns the sprite `degrees` in the picture about PenguinSlideClip.PivotLift above `position` (its feet
    // or, lying, its middle), so a sliding penguin points the way it goes.
    private void Tilt(Vector2 position, float degrees)
    {
        Quaternion turn = Quaternion.Euler(0f, 0f, degrees);
        Vector3 lift = Vector3.up * PenguinSlideClip.PivotLift;
        transform.localPosition = new Vector3(position.x, position.y, transform.localPosition.z) + lift - turn * lift;
        transform.localRotation = turn;
    }

    // The name above the penguin, upright whatever the penguin's turn.
    private void LiftLabel(float lift)
    {
        if (label == null)
            return;
        Quaternion back = Quaternion.Inverse(transform.localRotation);
        label.transform.localRotation = back;
        label.transform.localPosition = back * (labelRest + Vector3.up * lift);
    }

    private void SetVisible(bool visible)
    {
        body.enabled = clothes.enabled = visible;
        if (label != null)
            label.enabled = visible && !Silhouette;
    }
}

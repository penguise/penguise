using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Serialization;

[ExecuteAlways]
public sealed class GameLayout : MonoBehaviour
{
    [SerializeField, Range(4, 8)] private int playerCount = 8;
    [SerializeField, HideInInspector] private Sprite igloo;
    // Door leaf faces, cropped from the igloo canvas with the pivot on the hinge (see IglooDoor).
    [SerializeField, HideInInspector] private Sprite doorFront;
    [SerializeField, HideInInspector] private Sprite doorBack;
    [FormerlySerializedAs("capsule"), SerializeField, HideInInspector] private Sprite character;
    // White outfit art drawn over the penguin (same canvas and pivot), tinted per player color.
    [SerializeField, HideInInspector] private Sprite outfit;
    // Run cycle frames for the penguin and its outfit (PenguinRun/PenguinOutfitRun sheets, same pivot).
    [SerializeField, HideInInspector] private Sprite[] runFrames;
    [SerializeField, HideInInspector] private Sprite[] runOutfitFrames;
    // Idle clips back to back (PenguinIdle0..3 / PenguinOutfitIdle0..3 sheets, same pivot), see PenguinIdle.
    [SerializeField, HideInInspector] private Sprite[] idleFrames;
    [SerializeField, HideInInspector] private Sprite[] idleOutfitFrames;
    // Knocked-out clips (PenguinDizzy/Faint/Down and their outfit sheets, same pivot), see PenguinRunner.
    [SerializeField, HideInInspector] private Sprite[] dizzyFrames, dizzyOutfitFrames;
    [SerializeField, HideInInspector] private Sprite[] faintFrames, faintOutfitFrames;
    [SerializeField, HideInInspector] private Sprite[] slideFrames, slideOutfitFrames;
    [SerializeField, HideInInspector] private Sprite[] downFrames, downOutfitFrames;
    // Fishing clips (Tools/ArtGen/penguin/export_fishing.py): body and outfit (same pivot as the others), the
    // tackle in front, and the catch's unlit sparkles and "+1" (a pre-mirrored sheet for flipped penguins).
    [SerializeField, HideInInspector] private Sprite[] fishCatchFrames, fishCatchOutfitFrames, fishCatchTackle;
    [SerializeField, HideInInspector] private Sprite[] fishCatchEffect, fishCatchEffectFlipped;
    [SerializeField, HideInInspector] private Sprite[] fishMissFrames, fishMissOutfitFrames, fishMissTackle;
    // Igloo doorway opening, pivot on the door hinge: masks penguins once they pass the door plane.
    [SerializeField, HideInInspector] private Sprite doorway;
    // Lamp-off window pane (centre pivot) shown while a visitor is inside, see IglooAction.
    [SerializeField, HideInInspector] private Sprite windowDark;
    // Heal action: mint window pane (same crop and pivot as windowDark) and the particles rising from the
    // dome (HealPlus/HealSparkle, centre pivot, igloo scale), drawn unlit with effectMaterial.
    [SerializeField, HideInInspector] private Sprite windowHeal, healPlus, healSparkle;
    // Poison action: lime window pane (same crop as windowDark) and the rising bubble and its pop. Steal
    // action: the flashlight spot (unlit, in the window) and the fish with "-1". All centre pivot, igloo scale.
    [SerializeField, HideInInspector] private Sprite windowPoison, poisonBubble, poisonPop, torchSpot, stealFish;
    [SerializeField, HideInInspector] private Material effectMaterial;
    // The closed igloo's outer outline as a white band (IglooOutline.png, Tools/ArtGen/igloo/export_outline.py;
    // same canvas, pivot and scale as the igloo), tinted and drawn unlit to mark night targets.
    [SerializeField, HideInInspector] private Sprite iglooOutlineArt;
    // Soft light in the ice hole's water (HoleGlow.png, Tools/ArtGen/hole/export_hole_glow.py; centre pivot on
    // FishingWater, 400 px per reference unit), tinted and drawn unlit to mark the hole as a night target.
    [SerializeField, HideInInspector] private Sprite holeGlowArt;
    // Role action clips (Tools/ArtGen/penguin/export_roles.py): body and outfit frames per clip, named
    // after NightAction (plus Startle, the Watchman's target, and Plunge, the voted-out jump), same pivot and
    // scale as the other penguin art. The shield is an igloo cue
    // (Tools/ArtGen/igloo/export_shield.py), drawn unlit over the igloo from its base pivot.
    [System.Serializable]
    public sealed class RoleClipArt
    {
        public string Name;
        public Sprite[] Body, Outfit;
        public float Fps = 20f;
    }
    [SerializeField, HideInInspector] private RoleClipArt[] roleClips;
    [SerializeField, HideInInspector] private Sprite[] shieldFrames;
    // The trapper's peel left on the snow (same pivot as the Trapper clip, placed where it plays).
    [SerializeField, HideInInspector] private Sprite trapPeel;
    // Tracker trail (Tools/ArtGen/penguin/tracker.py --export, 600 px/unit): a print (heel pivot), the glint
    // as one is spotted, a dash (start pivot), the arrowhead (tip pivot) and the "?" of the TrackerLost clip.
    [SerializeField, HideInInspector] private Sprite trackerPrint, trackerGlint, trackerDash, trackerArrow,
        trackerQuestion;
    [SerializeField, HideInInspector] private Material spriteMaterial;
    // Player names and vote counts: DynaPuff Bold (the UI heading font), already bold, so no bold style.
    [SerializeField, HideInInspector] private Font nameFont;
    private Transform generated;
    [SerializeField, HideInInspector] private Camera layoutCamera;
    [SerializeField, HideInInspector] private SpriteRenderer background;

    // Reference-image units (100 pixels/unit), mapped to the actual background sprite below.
    public static readonly Vector2 LayoutCenter = new Vector2(2f, -0.20f);
    public static readonly Vector2 IceRadii = new Vector2(3.6f, 2f);
    // Outfit tints, indexed by LobbyColor; keep in sync with the lobby swatches in Lobby.uss.
    private static readonly Color32[] PlayerColors =
    {
        new Color32(0xe5, 0x39, 0x35, 0xff), // Red
        new Color32(0xfb, 0x8c, 0x00, 0xff), // Orange
        new Color32(0xfd, 0xd8, 0x35, 0xff), // Yellow
        new Color32(0x43, 0xa0, 0x47, 0xff), // Green
        new Color32(0x1e, 0x88, 0xe5, 0xff), // Blue
        new Color32(0x8e, 0x24, 0xaa, 0xff), // Purple
        new Color32(0xec, 0x6f, 0xa9, 0xff), // Pink
        new Color32(0x8d, 0x6e, 0x63, 0xff), // Brown
    };

    public static Color PlayerColor(LobbyColor color) => PlayerColors[(int)color % PlayerColors.Length];

    // Visible penguin art size; the Penguin.png import (1250 PPU, feet pivot) produces it unscaled.
    public static readonly Vector2 CharacterSize = new Vector2(0.52f, 0.75f);
    public const float CharacterHeight = 0.75f;
    // Character gap: character bottom-center (feet) to the ice outline.
    // Igloo gap: nearest point of the igloo art to the outline; every igloo stays outside the ice.
    public const float CharacterGapUnits = 0.3f, IglooGapUnits = 0.3f;
    // Hours on a 24-hour clock: 0 midnight, ~6 dawn, 12 noon, ~19.5 sunset.
    [SerializeField, Range(0f, DayNightCycle.Hours)] private float timeOfDay = DayNightCycle.Noon;
    [SerializeField, HideInInspector] private Light2D globalLight;
    // Preview: on, every penguin runs into its own igloo; off, they run back out to their slots.
    // Runtime code uses RunIntoIgloo(slot) / RunOutOfIgloo(slot) or the RunAll... forms instead.
    [SerializeField] private bool runIntoIgloos;
    // Ground speed in layout units per second (user requirement: the game runs at 2); the run cycle keeps
    // pace (0.55 matches the art's stride).
    public const float GameRunSpeed = 2f;
    public float RunSpeed => GameRunSpeed;
    // Ground speed of a knocked-out penguin's dizzy walk out (units/s); the art's own pace is
    // PenguinRunner.DizzyArtSpeed, and frames follow distance, so faster plays the loop faster.
    public const float DizzySpeed = 0.6f;
    // Belly slide on long ways (always on in the game; the layout checks turn it off to time plain runs).
    public bool SlideOnLongRuns { get; set; } = true;
    // Preview without a session (Game opened directly in the Editor): mockSeats[slot] is the mock player
    // ("Player n+1" in LobbyColor n) on that igloo, shuffled on every Play-mode rebuild like a live match's
    // seats (LobbyRoster.ShuffleSeats); mock player 0 is the local player. Edit mode keeps them in order.
    private int[] mockSeats = new int[0];
    public int MockPlayerAt(int slot) => slot >= 0 && slot < mockSeats.Length ? mockSeats[slot] : slot;
    // A night clip: the first four are igloo cues seen from outside while the visitor is inside; the others
    // are role clips at the target igloo; Shield plays over its own igloo.
    public enum NightAction
    {
        KnockOut, Heal, Steal, Poison, Watchman, Trapper, TrapSlip, Detective, Lookout, Tracker, TrackerLost,
        Cleaner, Framer, Shield,
    }
    // Agreed fishing odds (FishRules, tuning value).
    public const float CatchChance = FishRules.CatchChance;
    private TrackerTrail trackerTrail;
    private readonly List<SpriteFlipbook> shields = new List<SpriteFlipbook>();
    private readonly List<SpriteRenderer> trapPeels = new List<SpriteRenderer>();
    public float CharacterGap => CharacterGapUnits;
    public float IglooGap => IglooGapUnits;
    private int renderedCount;
    private readonly List<IglooDoor> doors = new List<IglooDoor>();
    // Night target marks on the igloos' outer outline (see SetIglooMark), one per igloo.
    public enum IglooMark { None, Selectable, Selected }
    private static readonly Color SelectableMarkColor = new Color32(70, 210, 95, 255);
    private static readonly Color SelectedMarkColor = new Color32(235, 55, 45, 255);
    private readonly List<SpriteRenderer> iglooMarks = new List<SpriteRenderer>();
    // The hole has no outline: it glows from under the water instead, green and breathing while it can be
    // picked, red and steady once picked.
    private static readonly Color HoleSelectableColor = new Color32(110, 240, 130, 255);
    private static readonly Color HoleSelectedColor = new Color32(255, 80, 70, 255);
    private const float HoleGlowMin = 0.45f, HoleGlowMax = 0.85f, HoleGlowSelected = 0.9f, HoleGlowPeriod = 1.6f;
    private SpriteRenderer holeGlow;
    // ChosenTarget value for going fishing at the ice hole.
    public const int IceHoleTarget = -2;
    // Night target choice (user-approved): while it runs, igloos the local player may pick get a green
    // outline (not its own, not a knocked-out player's), the picked one a red outline; the others stay as
    // they are. The ice hole (fishing) glows instead. Clicks then pick a target instead of starting preview
    // visits. ChosenTarget: a slot, IceHoleTarget, or -1 for no pick yet.
    private bool choosingTarget;
    private int chosenTarget = -1;
    public bool ChoosingTarget => choosingTarget;
    public int ChosenTarget => chosenTarget;
    // Two ways to act on an igloo (user requirement: a red traitor uses its role or knocks out): set for the
    // choice by MatchTimeline. A click on an igloo then opens a menu over it (MenuTarget, drawn by
    // GameHudController) and the pick is made there; ChosenKnockOut tells which way was picked.
    private bool twoWays;
    private int menuTarget = -1;
    private bool chosenKnockOut;
    public bool TwoWays => twoWays;
    public int MenuTarget => menuTarget;
    public bool ChosenKnockOut => chosenKnockOut && chosenTarget >= 0;
    public IReadOnlyList<IglooDoor> Doors => doors;
    private readonly List<IglooAction> actions = new List<IglooAction>();
    // Per igloo: what the outside sees while a visitor is inside (knock-out or heal).
    public IReadOnlyList<IglooAction> Actions => actions;
    private readonly List<PenguinRunner> runners = new List<PenguinRunner>();
    public IReadOnlyList<PenguinRunner> Runners => runners;
    private readonly List<PenguinIdle> idles = new List<PenguinIdle>();
    public IReadOnlyList<PenguinIdle> Idles => idles;
    private bool renderedRun;

    public void RunIntoIgloo(int slot)
    {
        comeOutWhenHome.Remove(slot);
        if (slot >= 0 && slot < runners.Count && runners[slot] != null)
            runners[slot].RunIntoIgloo(GameRunSpeed);
    }

    // Penguins told to come out while still busy (on a visit, fishing, a role clip, a slide home): each runs
    // out as soon as it is back inside, so a late one never stays in its igloo all day.
    private readonly HashSet<int> comeOutWhenHome = new HashSet<int>();

    private void ComeOutWhenHome()
    {
        if (comeOutWhenHome.Count == 0)
            return;
        foreach (int slot in new List<int>(comeOutWhenHome))
        {
            PenguinRunner runner = slot < runners.Count ? runners[slot] : null;
            if (runner == null || runner.KnockedOut || runner.Gone || runner.Current == PenguinRunner.State.Idle
                || runner.Current == PenguinRunner.State.RunningOut)
                comeOutWhenHome.Remove(slot);
            else if (runner.Current == PenguinRunner.State.Inside)
            {
                comeOutWhenHome.Remove(slot);
                runner.RunOutOfIgloo(GameRunSpeed);
            }
        }
    }

    public void RunAllIntoIgloos()
    {
        for (int i = 0; i < runners.Count; i++)
            RunIntoIgloo(i);
    }

    public void RunOutOfIgloo(int slot)
    {
        comeOutWhenHome.Remove(slot);
        if (slot < 0 || slot >= runners.Count || runners[slot] == null)
            return;
        PenguinRunner runner = runners[slot];
        PenguinRunner.State state = runner.Current;
        bool ready = state == PenguinRunner.State.Inside || state == PenguinRunner.State.Idle
            || state == PenguinRunner.State.RunningOut || state == PenguinRunner.State.RunningIn && !runner.Sliding;
        if (!ready && !runner.KnockedOut)
            comeOutWhenHome.Add(slot);
        runner.RunOutOfIgloo(GameRunSpeed);
    }

    public void RunAllOutOfIgloos()
    {
        for (int i = 0; i < runners.Count; i++)
            RunOutOfIgloo(i);
    }

    // The match flow owns the penguins: turns the Inspector run preview off, so any penguin it sent in
    // comes back out to its slot.
    public void EndRunPreview() => runIntoIgloos = false;

    // Knocks out the penguin of `slot` for good (see PenguinRunner.KnockOut): it comes out of its igloo
    // dizzy and faints on its slot, or faints at once if it stands there.
    public void KnockOut(int slot)
    {
        if (slot >= 0 && slot < runners.Count && runners[slot] != null)
            runners[slot].KnockOut();
    }

    // Seconds a visitor stays inside the igloo it visits (user requirement: always exactly 3 s, never random);
    // that igloo's IglooAction, authored for 4 s, plays compressed to the stay.
    public const float VisitSeconds = 3f;
    // Ground area (reference units) where visit routes may turn: on screen, right of the chat panel, with
    // room for the penguin above its feet.
    public static readonly Rect WalkArea = Rect.MinMaxRect(-5.2f, -5.3f, 9.3f, 4.6f);
    // Ice hole in the background art (reference units) and the ground radius visit routes keep from it
    // (its snow rim plus half a penguin).
    public static readonly Vector2 IceHole = new Vector2(1.95f, -0.12f);
    public const float IceHoleClearance = 1.1f;
    // Fishing (reference units): the water's centre in the hole, the hole's opening (centre and radii, a
    // little wider than the art for clicks), and how far left or right of the water a fishing penguin's feet
    // stand (fish_catch.GAME_STAND: the float lands where the art casts it).
    public static readonly Vector2 FishingWater = new Vector2(1.975f, -0.195f);
    public static readonly Vector2 HoleOpening = new Vector2(1.97f, -0.095f);
    public static readonly Vector2 HoleClickRadii = new Vector2(0.6f, 0.45f);
    public const float FishingStand = 0.72f;

    private Vector2[] iglooPositions, feet, iglooOutline;
    private Vector2 domeCenter;
    private float unitsPerPixel;
    // The action each visiting slot plays in the igloo it visits.
    private readonly Dictionary<int, IglooAction.Kind> visitActions = new Dictionary<int, IglooAction.Kind>();
    private readonly Dictionary<(int, int, bool), PenguinRunner.Route> visitRoutes =
        new Dictionary<(int, int, bool), PenguinRunner.Route>();
    private readonly Dictionary<(int, int, bool), PenguinRunner.Route> fishingRoutes =
        new Dictionary<(int, int, bool), PenguinRunner.Route>();

    // Stand point (reference units) left (side -1) or right (+1) of the hole's water.
    public static Vector2 FishingStandPoint(int side) => FishingWater + new Vector2(side * FishingStand, 0f);

    // True if `point` (layout units) is on the ice hole's opening.
    public static bool OnIceHole(Vector2 point)
    {
        Vector2 d = point - HoleOpening;
        return d.x * d.x / (HoleClickRadii.x * HoleClickRadii.x)
            + d.y * d.y / (HoleClickRadii.y * HoleClickRadii.y) <= 1f;
    }

    // Sends the penguin of `slot` fishing: out of its own igloo when inside (or from its slot when standing
    // there) straight to the nearer side of the ice hole (whichever stand point its route reaches sooner),
    // the catch or miss clip there facing the water, then home into its own igloo. False if it is busy or
    // knocked out, or no route keeps clear of the igloos.
    public bool GoFishing(int slot, bool caught)
    {
        if (slot < 0 || slot >= runners.Count || runners[slot] == null)
            return false;
        PenguinRunner runner = runners[slot];
        bool inside = runner.Current == PenguinRunner.State.Inside;
        if (runner.KnockedOut || !inside && runner.Current != PenguinRunner.State.Idle)
            return false;
        int side = FishingSide(slot, !inside);
        if (side == 0)
        {
            Debug.LogWarning($"No route from igloo {slot + 1} to the ice hole.", this);
            return false;
        }
        return runner.GoFishing(FishingRoute(slot, side, !inside), FishingRoute(slot, side, null), GameRunSpeed, caught,
            side > 0);
    }

    // Route length (ground units) under which the other side of the hole does not count as shorter.
    public const float FishingSideTie = 0.3f;

    // The stand side (-1 left, +1 right, 0 none) whose route from igloo `slot` (its tunnel, or its slot) is
    // shorter.
    public int FishingSide(int slot, bool fromSlot)
    {
        // Nearly equal ways (within FishingSideTie) go to the side the igloo is on.
        int own = iglooPositions != null && slot >= 0 && slot < iglooPositions.Length
            && iglooPositions[slot].x + domeCenter.x > FishingWater.x ? 1 : -1;
        int best = 0;
        float shortest = float.PositiveInfinity;
        foreach (int side in new[] { own, -own })
        {
            PenguinRunner.Route go = FishingRoute(slot, side, fromSlot);
            if (go != null && FishingRoute(slot, side, null) != null
                && go.Length < shortest - (best == own ? FishingSideTie : 0f))
            {
                shortest = go.Length;
                best = side;
            }
        }
        return best;
    }

    // Route for igloo `slot` and hole side `side`: `fromSlot` true from its penguin's slot, false from its
    // tunnel, to the stand point; null from the stand point back into its tunnel. Cached until the next rebuild.
    public PenguinRunner.Route FishingRoute(int slot, int side, bool? fromSlot)
    {
        if (iglooPositions == null || slot < 0 || slot >= iglooPositions.Length || doors.Count != iglooPositions.Length
            || side != -1 && side != 1)
            return null;
        int key = fromSlot.HasValue ? (fromSlot.Value ? 1 : 0) : 2;
        if (fishingRoutes.TryGetValue((slot, key, side > 0), out PenguinRunner.Route cached))
            return cached;
        Vector2 origin = iglooPositions[slot] + domeCenter;
        var domes = new List<Vector2>();
        foreach (Vector2 position in iglooPositions)
            domes.Add((position - iglooPositions[slot]) / unitsPerPixel);
        Rect area = Rect.MinMaxRect((WalkArea.xMin - origin.x) / unitsPerPixel, (WalkArea.yMin - origin.y) / unitsPerPixel,
            (WalkArea.xMax - origin.x) / unitsPerPixel, (WalkArea.yMax - origin.y) / unitsPerPixel);
        var hole = new[] { ((IceHole - origin) / unitsPerPixel, IceHoleClearance / unitsPerPixel) };
        Vector2 stand = FishingStandPoint(side);
        Vector2 standOffset = (stand - origin) / unitsPerPixel;
        PenguinRunner.Route route;
        if (fromSlot.HasValue)
        {
            Vector2? start = fromSlot.Value ? (feet[slot] - origin) / unitsPerPixel : (Vector2?)null;
            List<IglooGround.Waypoint> path = IglooGround.PathBetween(start, slot, slot, domes, area, hole, standOffset);
            route = path == null ? null : MakeRoute(path, origin, fromSlot.Value ? null : doors[slot], null,
                fromSlot.Value ? feet[slot] : (Vector2?)null);
            if (route != null)
                route.Points[route.Points.Length - 1] = stand;
        }
        else
        {
            List<IglooGround.Waypoint> path = IglooGround.PathBetween(standOffset, slot, slot, domes, area, hole);
            route = path == null ? null : MakeRoute(path, origin, null, doors[slot], stand);
        }
        fishingRoutes[(slot, key, side > 0)] = route;
        return route;
    }

    // Sends the penguin of `slot` into igloo `target`: out of its own igloo when inside (or from its slot
    // when standing there), a stay of VisitSeconds while the igloo plays `action` (knock-out: its lamp flickers and
    // it shakes; heal: it beats with a mint glow and sparkles), then back into its own igloo. False if it is
    // busy, the slots are invalid or no route keeps clear of the igloos.
    public bool Visit(int slot, int target, IglooAction.Kind action = IglooAction.Kind.KnockOut) =>
        VisitFor(slot, target, action, VisitSeconds);

    private bool VisitFor(int slot, int target, IglooAction.Kind action, float stay)
    {
        if (slot < 0 || slot >= runners.Count || target < 0 || target >= runners.Count || slot == target
            || runners[slot] == null)
            return false;
        PenguinRunner runner = runners[slot];
        bool inside = runner.Current == PenguinRunner.State.Inside;
        if (!inside && runner.Current != PenguinRunner.State.Idle)
            return false;
        if (phantomRun)
        {
            // A silhouette: from beside the ice hole into the igloo and back the same way.
            PenguinRunner.Route trip = OpenRoute(target, PhantomPoint(target), null);
            if (trip == null || !runner.Visit(trip, null, GameRunSpeed, stay))
                return false;
            visitActions[slot] = action;
            silentVisitors.Remove(slot);
            ambushes.Remove(slot);
            return true;
        }
        PenguinRunner.Route back = VisitRoute(slot, target, false);
        PenguinRunner.Route visit = inside ? back : VisitRoute(slot, target, true);
        if (back == null || visit == null)
        {
            Debug.LogWarning($"No route from igloo {slot + 1} to igloo {target + 1}.", this);
            return false;
        }
        if (!runner.Visit(visit, inside ? null : back, GameRunSpeed, stay))
            return false;
        visitActions[slot] = action;
        silentVisitors.Remove(slot);
        ambushes.Remove(slot);
        return true;
    }

    // Route from igloo `slot` (its tunnel, or its penguin's slot) into igloo `target`'s tunnel; cached until
    // the next rebuild.
    public PenguinRunner.Route VisitRoute(int slot, int target, bool fromSlot)
    {
        if (iglooPositions == null || slot < 0 || slot >= iglooPositions.Length || target < 0
            || target >= iglooPositions.Length || slot == target || doors.Count != iglooPositions.Length)
            return null;
        if (visitRoutes.TryGetValue((slot, target, fromSlot), out PenguinRunner.Route cached))
            return cached;
        Vector2 origin = iglooPositions[slot] + domeCenter;
        var domes = new List<Vector2>();
        foreach (Vector2 position in iglooPositions)
            domes.Add((position - iglooPositions[slot]) / unitsPerPixel);
        Rect area = Rect.MinMaxRect((WalkArea.xMin - origin.x) / unitsPerPixel, (WalkArea.yMin - origin.y) / unitsPerPixel,
            (WalkArea.xMax - origin.x) / unitsPerPixel, (WalkArea.yMax - origin.y) / unitsPerPixel);
        Vector2? start = fromSlot ? (feet[slot] - origin) / unitsPerPixel : (Vector2?)null;
        var hole = new[] { ((IceHole - origin) / unitsPerPixel, IceHoleClearance / unitsPerPixel) };
        List<IglooGround.Waypoint> path = IglooGround.PathBetween(start, slot, target, domes, area, hole);
        PenguinRunner.Route route = path == null ? null
            : MakeRoute(path, origin, fromSlot ? null : doors[slot], doors[target], fromSlot ? feet[slot] : (Vector2?)null);
        visitRoutes[(slot, target, fromSlot)] = route;
        return route;
    }

    // Ground waypoints (canvas pixels around `origin`) as a route in layout units.
    private PenguinRunner.Route MakeRoute(List<IglooGround.Waypoint> path, Vector2 origin, IglooDoor startDoor,
        IglooDoor endDoor, Vector2? firstPoint)
    {
        var route = new PenguinRunner.Route
        {
            Points = new Vector2[path.Count],
            Distances = new float[path.Count],
            Masked = new bool[path.Count],
            Shades = new float[path.Count],
            StartDoor = startDoor,
            EndDoor = endDoor,
        };
        int firstClear = -1, lastClear = -1;
        for (int k = 0; k < path.Count; k++)
        {
            if (path[k].DoorClear)
            {
                if (firstClear < 0)
                    firstClear = k;
                lastClear = k;
            }
            route.Points[k] = origin + path[k].Pixels * unitsPerPixel;
            route.Distances[k] = k == 0 ? 0f
                : route.Distances[k - 1] + Vector3.Distance(path[k - 1].Frame, path[k].Frame) * unitsPerPixel;
            route.Masked[k] = path[k].Masked;
            route.Shades[k] = path[k].Shade;
        }
        if (firstPoint.HasValue)
            route.Points[0] = firstPoint.Value;
        route.StartClear = startDoor != null && firstClear >= 0 ? route.Distances[firstClear] : 0f;
        route.EndClear = lastClear >= 0 ? route.Distances[lastClear] : 0f;
        return route;
    }

    // Front-most igloo whose silhouette holds `point` (layout units), or -1.
    public int IglooAt(Vector2 point)
    {
        if (iglooPositions == null || iglooOutline == null)
            return -1;
        int hit = -1;
        for (int i = 0; i < iglooPositions.Length; i++)
        {
            Vector2 local = point - iglooPositions[i];
            bool positive = false, negative = false;
            for (int k = 0; k < iglooOutline.Length; k++)
            {
                float side = Cross(iglooOutline[k], iglooOutline[(k + 1) % iglooOutline.Length], local);
                positive |= side > 0f;
                negative |= side < 0f;
            }
            if (!(positive && negative) && (hit < 0 || iglooPositions[i].y < iglooPositions[hit].y))
                hit = i;
        }
        return hit;
    }

    // Colors the outer outline of `slot`'s igloo (None hides it). Runtime code that does not use the
    // target choice below may set marks itself.
    public void SetIglooMark(int slot, IglooMark mark)
    {
        if (slot < 0 || slot >= iglooMarks.Count || iglooMarks[slot] == null)
            return;
        var renderer = iglooMarks[slot];
        renderer.enabled = mark != IglooMark.None;
        if (mark != IglooMark.None)
            renderer.color = mark == IglooMark.Selected ? SelectedMarkColor : SelectableMarkColor;
    }

    // The local player's slot: its place in the session roster, else mock player 0's seat; -1 if none.
    public int LocalSlot
    {
        get
        {
            var session = Application.isPlaying ? RoomSessionManager.Instance : null;
            if (session != null && session.Profiles.IsConnected)
            {
                var players = session.Profiles.Roster.Players;
                for (int i = 0; i < players.Count; i++)
                    if (players[i].ClientId == session.Profiles.LocalClientId)
                        return i;
                return -1;
            }
            int seat = System.Array.IndexOf(mockSeats, 0);
            return seat >= 0 && seat < runners.Count ? seat : -1;
        }
    }

    // A night target: the ice hole, or any igloo but the local player's own and those of knocked-out players.
    public bool CanTarget(int slot)
    {
        int self = LocalSlot;
        if (slot == IceHoleTarget)
            return !IsOut(self);
        if (shieldChoice)
            return slot == self && shieldUsable && !IsOut(self);
        return !IsOut(self) && !IsOut(slot) && slot != self;
    }

    // Shieldbearer (user requirement): it either shields its own igloo or goes fishing, so only its own igloo
    // (while shields are left) and the ice hole can be picked.
    private bool shieldChoice, shieldUsable;
    public bool ShieldChoice => shieldChoice;

    // `twoWays`: a red traitor (role or knock-out, see TwoWays). `shield`: the Shieldbearer's choice, own igloo
    // (if `shieldsLeft`) or the ice hole.
    public void BeginTargetChoice(bool twoWays = false, bool shield = false, bool shieldsLeft = true)
    {
        choosingTarget = true;
        chosenTarget = -1;
        shieldChoice = shield;
        shieldUsable = shield && shieldsLeft;
        this.twoWays = twoWays && !shield;
        menuTarget = -1;
        chosenKnockOut = false;
        RefreshTargetMarks();
    }

    public void EndTargetChoice()
    {
        choosingTarget = false;
        menuTarget = -1;
        RefreshTargetMarks();
    }

    // Picks `slot` or IceHoleTarget (or clears the pick with -1); a target that cannot be picked is ignored.
    // `knockOut`: with two ways to act, the igloo is picked to knock out instead of for the role.
    public void ChooseTarget(int slot, bool knockOut = false)
    {
        if (!choosingTarget || slot != -1 && !CanTarget(slot))
            return;
        chosenTarget = slot;
        chosenKnockOut = knockOut && twoWays && slot >= 0;
        menuTarget = -1;
        RefreshTargetMarks();
    }

    public void CloseTargetMenu() => menuTarget = -1;

    // Screen point (bottom-left origin) just above the top of igloo `slot`, or null.
    public Vector2? IglooScreenTop(int slot)
    {
        if (layoutCamera == null || generated == null || iglooPositions == null || iglooOutline == null
            || slot < 0 || slot >= iglooPositions.Length)
            return null;
        float top = float.MinValue;
        foreach (Vector2 point in iglooOutline)
            top = Mathf.Max(top, point.y);
        Vector3 world = generated.TransformPoint(iglooPositions[slot] + new Vector2(domeCenter.x, top));
        return layoutCamera.WorldToScreenPoint(world);
    }

    // Screen point under igloo `slot`: the lowest point of its outline, below the dome's centre. Null without a layout.
    public Vector2? IglooScreenBottom(int slot)
    {
        if (layoutCamera == null || generated == null || iglooPositions == null || iglooOutline == null
            || slot < 0 || slot >= iglooPositions.Length)
            return null;
        float bottom = float.MaxValue;
        foreach (Vector2 point in iglooOutline)
            bottom = Mathf.Min(bottom, point.y);
        Vector3 world = generated.TransformPoint(iglooPositions[slot] + new Vector2(domeCenter.x, bottom));
        return layoutCamera.WorldToScreenPoint(world);
    }

    // Screen point beside igloo `slot` at mid-dome height, on the side facing the middle of the ring
    // (`onLeft`: the point is the igloo's left edge, so things placed there go to its left). Null without a layout.
    public Vector2? IglooScreenSide(int slot, out bool onLeft)
    {
        onLeft = false;
        if (layoutCamera == null || generated == null || iglooPositions == null || iglooOutline == null
            || slot < 0 || slot >= iglooPositions.Length)
            return null;
        float left = float.MaxValue, right = float.MinValue, bottom = float.MaxValue, top = float.MinValue;
        foreach (Vector2 point in iglooOutline)
        {
            left = Mathf.Min(left, point.x);
            right = Mathf.Max(right, point.x);
            bottom = Mathf.Min(bottom, point.y);
            top = Mathf.Max(top, point.y);
        }
        Vector2 middle = Vector2.zero;
        foreach (Vector2 position in iglooPositions)
            middle += position;
        middle /= iglooPositions.Length;
        onLeft = iglooPositions[slot].x + domeCenter.x > middle.x;
        var local = new Vector2(onLeft ? left : right, (bottom + top) * 0.5f);
        return layoutCamera.WorldToScreenPoint(generated.TransformPoint(iglooPositions[slot] + local));
    }

    // Detective result (user requirement): once the local Detective's clip at its target is over, the two roles
    // it saw show beside that igloo (GameHudController) until morning (ClearNightMarks).
    public int DetectiveTarget { get; private set; } = -1;
    public DealtRole[] DetectiveRoles { get; private set; }

    public void ShowDetectiveResult(int target, DealtRole[] roles)
    {
        if (target < 0 || target >= runners.Count || roles == null || roles.Length != 2)
            return;
        DetectiveTarget = target;
        DetectiveRoles = roles;
    }

    private void RefreshTargetMarks()
    {
        if (chosenTarget != -1 && !CanTarget(chosenTarget))
            chosenTarget = -1;
        if (menuTarget != -1 && (!choosingTarget || !CanTarget(menuTarget)))
            menuTarget = -1;
        int self = LocalSlot, vote = LocalVote;
        for (int i = 0; i < iglooMarks.Count; i++)
            SetIglooMark(i, choosingTarget
                ? i == chosenTarget ? IglooMark.Selected : CanTarget(i) ? IglooMark.Selectable : IglooMark.None
                : voting
                ? i == vote ? IglooMark.Selected : CanVote(self, i) ? IglooMark.Selectable : IglooMark.None
                : IglooMark.None);
        if (holeGlow == null)
            return;
        bool picked = choosingTarget && chosenTarget == IceHoleTarget;
        holeGlow.enabled = picked || choosingTarget && CanTarget(IceHoleTarget);
        if (!holeGlow.enabled)
            return;
        Color color = picked ? HoleSelectedColor : HoleSelectableColor;
        float breath = 0.5f - 0.5f * Mathf.Cos(Time.time * 2f * Mathf.PI / HoleGlowPeriod);
        color.a = picked ? HoleGlowSelected : Mathf.Lerp(HoleGlowMin, HoleGlowMax, breath);
        holeGlow.color = color;
    }

    // Set while a screen UI window (help, role card) is open: clicks then never reach the world.
    public static bool WorldInputBlocked { get; set; }
    // Set while the role dialog (RoleDialogController) is open; blocks world clicks like WorldInputBlocked.
    public static bool RoleDialogOpen { get; set; }

    // Set by the screen UI (GameHudController): true when a screen point (bottom-left origin) is over a UI
    // control, such as the Skip key, so a click there never also picks the igloo underneath.
    public static System.Func<Vector2, bool> ScreenPointOverUI { get; set; }

    // Night target choice and day vote input (Play mode): clicking an igloo (or, at night, the ice hole)
    // picks it, clicking the pick again takes it back. The night action starts by itself once the choice ends
    // (StartNightAction).
    private void HandleClick()
    {
        if (!Application.isPlaying || layoutCamera == null || generated == null || !choosingTarget && !voting)
            return;
        var pointer = UnityEngine.InputSystem.Pointer.current;
        if (WorldInputBlocked || RoleDialogOpen || pointer == null || !pointer.press.wasPressedThisFrame)
            return;
        Vector2 screen = pointer.position.ReadValue();
        if (ScreenPointOverUI != null && ScreenPointOverUI(screen))
            return;
        Vector3 world = layoutCamera.ScreenToWorldPoint(screen);
        Vector2 point = generated.InverseTransformPoint(world);
        if (voting)
        {
            int self = LocalSlot, igloo = IglooAt(point);
            if (CanVote(self, igloo))
                CastVote(self, igloo == LocalVote ? -1 : igloo);
            return;
        }
        int pick = OnIceHole(point) ? IceHoleTarget : IglooAt(point);
        if (twoWays && pick >= 0)
        {
            // Two ways to act: the menu over the igloo picks (a second click on the igloo closes it).
            if (CanTarget(pick))
                menuTarget = menuTarget == pick ? -1 : pick;
            return;
        }
        menuTarget = -1;
        if (pick != -1 && CanTarget(pick))
            ChooseTarget(pick == chosenTarget ? -1 : pick);
    }

    // The local player's night action on its pick, started by the match clock when the choice ends: the ice
    // hole goes fishing (a catch at CatchChance), an igloo gets `visitAction` (its role's clip; Shield: over
    // its own igloo, when that was picked). No pick: it stays home. False if nothing started.
    public bool StartNightAction(NightAction visitAction)
    {
        int slot = LocalSlot;
        if (IsOut(slot))
            return false;
        if (chosenTarget == IceHoleTarget)
            return GoFishing(slot, Random.value < CatchChance);
        if (chosenTarget < 0 || !CanTarget(chosenTarget))
            return false;
        if (visitAction == NightAction.Shield || chosenTarget == slot)
            return chosenTarget == slot && PlayShield(slot);
        if (ChosenKnockOut)
            return Visit(slot, chosenTarget, IglooAction.Kind.KnockOut);
        switch (visitAction)
        {
            case NightAction.KnockOut: return Visit(slot, chosenTarget, IglooAction.Kind.KnockOut);
            case NightAction.Heal: return Visit(slot, chosenTarget, IglooAction.Kind.Heal);
            case NightAction.Steal: return Visit(slot, chosenTarget, IglooAction.Kind.Steal);
            case NightAction.Poison: return Visit(slot, chosenTarget, IglooAction.Kind.Poison);
            default: return StartRoleAct(slot, chosenTarget, visitAction);
        }
    }

    // Night playback (NightPlayback, from NightResolver's result): ways to show a resolved night as the local
    // player sees it. Visitors to the local igloo show as nameless black shapes (ShowAsSilhouette).
    private readonly HashSet<int> silentVisitors = new HashSet<int>();
    private readonly HashSet<int> silhouettes = new HashSet<int>();
    private readonly Dictionary<int, int> ambushes = new Dictionary<int, int>();
    // Where the Tracker clip's trail leads: an igloo, IceHoleTarget, or the next igloo (preview).
    public const int TrackNextIgloo = int.MinValue;
    private int trackerDestination = TrackNextIgloo;
    private bool trackerTrailShown = true;
    // An ambush gives up waiting for its target after this long.
    private const float AmbushMaxWait = 30f;

    // `clip` by the penguin of `slot` at igloo `target`: the igloo cues (KnockOut, Heal, Steal, Poison) as a
    // visit, Shield over its own igloo, the others as role clips. `trackedTo` is where the Tracker's trail
    // leads (see TrackNextIgloo); `trail` false plays the Tracker clip without it. False if nothing started.
    public bool PlayNightClip(int slot, int target, NightAction clip, int trackedTo = TrackNextIgloo, bool trail = true)
    {
        if (slot < 0 || slot >= runners.Count || runners[slot] == null || IsOut(slot))
            return false;
        if (clip == NightAction.Shield)
            return PlayShield(slot);
        if (target < 0 || target >= runners.Count || target == slot)
            return false;
        switch (clip)
        {
            case NightAction.KnockOut: return Visit(slot, target, IglooAction.Kind.KnockOut);
            case NightAction.Heal: return Visit(slot, target, IglooAction.Kind.Heal);
            case NightAction.Steal: return Visit(slot, target, IglooAction.Kind.Steal);
            case NightAction.Poison: return Visit(slot, target, IglooAction.Kind.Poison);
        }
        trackerDestination = trackedTo;
        trackerTrailShown = trail;
        bool started = StartRoleAct(slot, target, clip);
        trackerDestination = TrackNextIgloo;
        trackerTrailShown = true;
        return started;
    }

    // A visit with no cue at the igloo: seen going in, staying VisitSeconds and coming out.
    public bool VisitQuietly(int slot, int target)
    {
        if (!Visit(slot, target))
            return false;
        silentVisitors.Add(slot);
        return true;
    }

    // A knock-out that waits for its target (user-approved ambush): the visitor goes in while the owner is out
    // on its own action and stays until the owner is back inside; then the knock-out cue plays and the
    // visitor leaves after VisitSeconds.
    public bool Ambush(int slot, int target)
    {
        if (!VisitFor(slot, target, IglooAction.Kind.KnockOut, AmbushMaxWait))
            return false;
        silentVisitors.Add(slot);
        ambushes[slot] = target;
        return true;
    }

    // A visitor seen only as someone who came (user-approved: a role used outside the igloo, or a slip on a
    // peel the owner must not know about): it runs to the door, stands there one breath and runs home.
    public bool ComeToDoor(int slot, int target)
    {
        if (slot < 0 || slot >= runners.Count || target < 0 || target >= runners.Count || slot == target
            || runners[slot] == null || IsOut(slot) || idleFrames == null || idleOutfitFrames == null
            || idleFrames.Length < PenguinIdle.FramesPerBreath || idleOutfitFrames.Length < PenguinIdle.FramesPerBreath)
            return false;
        PenguinRunner runner = runners[slot];
        bool inside = runner.Current == PenguinRunner.State.Inside;
        if (!inside && runner.Current != PenguinRunner.State.Idle)
            return false;
        // One breath of the idle sheet (its first clip is Breathe, from the top).
        var body = new Sprite[PenguinIdle.FramesPerBreath];
        var outfit = new Sprite[PenguinIdle.FramesPerBreath];
        System.Array.Copy(idleFrames, body, body.Length);
        System.Array.Copy(idleOutfitFrames, outfit, outfit.Length);
        Vector2 door = iglooPositions[target] + IglooPoint(RoleDoorFront);
        if (phantomRun)
            door += new Vector2(PhantomSpotOffset * DoorSpotGap, -0.06f * Mathf.Abs(PhantomSpotOffset));
        PenguinRunner.Route go = ActRoute(slot, target, door, !inside), back = ActRoute(slot, target, door, null);
        return go != null && back != null
            && runner.GoAct(go, back, GameRunSpeed, body, outfit, PenguinIdle.FramesPerSecond, door, false);
    }

    // Starts `start` once `ready` holds (checked every frame), unless `timeout` seconds pass first. Used to
    // show a slip on the local Trapper's peel only once the peel lies there.
    public void When(System.Func<bool> ready, System.Func<bool> start, float timeout)
    {
        if (ready != null && start != null)
            pendingStarts.Add((ready, start, Time.time + timeout));
    }

    private readonly Dictionary<int, float> cueFreeAt = new Dictionary<int, float>();
    // Pause between two igloo cues at one igloo.
    public const float CueGap = 0.2f;
    private readonly List<(System.Func<bool> Ready, System.Func<bool> Start, float Until)> pendingStarts =
        new List<(System.Func<bool>, System.Func<bool>, float)>();

    // The trapper's peel lies at igloo `igloo`'s door.
    public bool TrapPeelLaid(int igloo) =>
        igloo >= 0 && igloo < trapPeels.Count && trapPeels[igloo] != null && trapPeels[igloo].enabled;

    // A visitor stopped by the Shieldbearer's shield: it runs to the door, startles at the shield and runs home;
    // the shield shows over that igloo.
    public bool BounceOffShield(int slot, int target)
    {
        if (slot < 0 || slot >= runners.Count || target < 0 || target >= runners.Count || slot == target
            || runners[slot] == null || IsOut(slot))
            return false;
        PenguinRunner runner = runners[slot];
        bool inside = runner.Current == PenguinRunner.State.Inside;
        if (!inside && runner.Current != PenguinRunner.State.Idle)
            return false;
        RoleClipArt startle = RoleArt("Startle");
        if (startle == null)
            return false;
        Vector2 door = iglooPositions[target] + IglooPoint(RoleDoorFront);
        PenguinRunner.Route go = ActRoute(slot, target, door, !inside), back = ActRoute(slot, target, door, null);
        if (go == null || back == null || !runner.GoAct(go, back, GameRunSpeed, startle.Body, startle.Outfit,
                startle.Fps, door, false))
            return false;
        PlayShield(target);
        return true;
    }

    // Starts `start` for the penguin of `slot` as a silhouette (user requirement: who it is and where it came
    // from stay hidden): a nameless black shape that appears beside the ice hole, on the side of the igloo it
    // goes to, and vanishes there again on the way back. False if nothing started.
    // `spot` of `spots`: several shapes at one igloo appear at their own points along the hole's rim and stand
    // at their own places by the door, so they never overlap (user-approved).
    public bool AsSilhouette(int slot, System.Func<bool> start, int spot = 0, int spots = 1)
    {
        if (slot < 0 || slot >= runners.Count || runners[slot] == null
            || runners[slot].Current != PenguinRunner.State.Inside)
            return false;
        PenguinRunner runner = runners[slot];
        runner.Silhouette = runner.Phantom = true;
        phantomRun = true;
        phantomSpots = Mathf.Max(1, spots);
        phantomSpot = Mathf.Clamp(spot, 0, phantomSpots - 1);
        bool started;
        try
        {
            started = start();
        }
        finally
        {
            phantomRun = false;
            phantomSpot = 0;
            phantomSpots = 1;
        }
        if (started)
            silhouettes.Add(slot);
        else
            runner.Silhouette = runner.Phantom = false;
        return started;
    }

    private bool phantomRun;
    private int phantomSpot, phantomSpots = 1;
    // Where shapes appear around the ice hole (an ellipse on its snow rim, ground perspective) and how far
    // apart neighbouring spots sit on it (radians); at the door, neighbouring shapes stand this far apart.
    private static readonly Vector2 PhantomRim = new Vector2(0.72f, 0.45f);
    private const float PhantomSpread = 0.55f;
    // The spots of all shapes together span at most this angle (radians), so none starts on the far side.
    private const float PhantomMaxSpan = 2f;
    private const float DoorSpotGap = 0.32f;

    // Sideways offset of the current shape's spot from the middle one (-1 .. 1 per neighbour).
    private float PhantomSpotOffset => phantomSpot - (phantomSpots - 1) * 0.5f;

    // Starts `start` after `seconds` (night playback: several visitors to one igloo set off one after another).
    public void After(float seconds, System.Func<bool> start)
    {
        float at = Time.time + seconds;
        When(() => Time.time >= at, start, seconds + 30f);
    }

    // Where a silhouette appears and vanishes: the stand beside the ice hole on the side of igloo `target`.
    private Vector2 PhantomPoint(int target)
    {
        Vector2 toward = iglooPositions[target] + domeCenter - FishingWater;
        float spread = phantomSpots > 1 ? Mathf.Min(PhantomSpread, PhantomMaxSpan / (phantomSpots - 1)) : 0f;
        float angle = Mathf.Atan2(toward.y / PhantomRim.y, toward.x / PhantomRim.x) + PhantomSpotOffset * spread;
        return FishingWater + new Vector2(Mathf.Cos(angle) * PhantomRim.x, Mathf.Sin(angle) * PhantomRim.y);
    }

    // A route in the open around igloo `target`: from `from` to its tunnel (`to` null) or to the point `to`.
    // Null when no way keeps clear of the igloos.
    private PenguinRunner.Route OpenRoute(int target, Vector2 from, Vector2? to)
    {
        if (iglooPositions == null || target < 0 || target >= iglooPositions.Length || doors.Count != iglooPositions.Length)
            return null;
        Vector2 origin = iglooPositions[target] + domeCenter;
        var domes = new List<Vector2>();
        foreach (Vector2 position in iglooPositions)
            domes.Add((position - iglooPositions[target]) / unitsPerPixel);
        Rect area = Rect.MinMaxRect((WalkArea.xMin - origin.x) / unitsPerPixel, (WalkArea.yMin - origin.y) / unitsPerPixel,
            (WalkArea.xMax - origin.x) / unitsPerPixel, (WalkArea.yMax - origin.y) / unitsPerPixel);
        var hole = new[] { ((IceHole - origin) / unitsPerPixel, IceHoleClearance / unitsPerPixel) };
        Vector2? end = to.HasValue ? (to.Value - origin) / unitsPerPixel : (Vector2?)null;
        List<IglooGround.Waypoint> path = IglooGround.PathBetween((from - origin) / unitsPerPixel, target, target,
            domes, area, hole, end);
        PenguinRunner.Route route = path == null ? null
            : MakeRoute(path, origin, null, to.HasValue ? null : doors[target], from);
        if (route != null && to.HasValue)
            route.Points[route.Points.Length - 1] = to.Value;
        return route;
    }

    // A role clip's way to `point` at igloo `near` (`fromSlot` as PointRoute; null: back home). A silhouette
    // comes from and goes back to the ice hole instead.
    private PenguinRunner.Route ActRoute(int slot, int near, Vector2 point, bool? fromSlot)
    {
        if (!phantomRun)
            return PointRoute(slot, near, point, fromSlot);
        Vector2 phantom = PhantomPoint(near);
        return fromSlot.HasValue ? OpenRoute(near, phantom, point) : OpenRoute(near, point, phantom);
    }

    private void TickNightPlayback()
    {
        for (int i = pendingStarts.Count - 1; i >= 0; i--)
        {
            var (ready, start, until) = pendingStarts[i];
            if (Time.time > until)
                pendingStarts.RemoveAt(i);
            else if (ready())
            {
                pendingStarts.RemoveAt(i);
                start();
            }
        }
        if (silhouettes.Count > 0)
            foreach (int slot in new List<int>(silhouettes))
            {
                PenguinRunner runner = slot < runners.Count ? runners[slot] : null;
                if (runner != null && runner.Current != PenguinRunner.State.Inside
                    && runner.Current != PenguinRunner.State.Idle)
                    continue;
                if (runner != null)
                    runner.Silhouette = false;
                silhouettes.Remove(slot);
            }
        if (ambushes.Count == 0)
            return;
        foreach (var pair in new List<KeyValuePair<int, int>>(ambushes))
        {
            PenguinRunner visitor = pair.Key < runners.Count ? runners[pair.Key] : null;
            PenguinRunner owner = pair.Value < runners.Count ? runners[pair.Value] : null;
            if (visitor == null || owner == null || !visitor.IsVisiting)
            {
                ambushes.Remove(pair.Key);
                continue;
            }
            if (visitor.Current != PenguinRunner.State.Guest || owner.Current != PenguinRunner.State.Inside
                || cueFreeAt.TryGetValue(pair.Value, out float free) && Time.time < free)
                continue;
            // One cue at a time: a second ambush at the same igloo waits for the first to end.
            cueFreeAt[pair.Value] = Time.time + VisitSeconds + CueGap;
            ambushes.Remove(pair.Key);
            if (pair.Value < actions.Count && actions[pair.Value] != null)
                actions[pair.Value].Play(VisitSeconds, IglooAction.Kind.KnockOut);
            visitor.EndStayIn(VisitSeconds);
        }
    }

    // Day vote (user-approved): while it runs, clicking an igloo votes for its owner (clicking it again takes
    // the vote back, another igloo moves it); the igloos the local player may vote for get the green outline,
    // its vote the red one, as at night. A counter over each igloo shows how many votes it has (hidden at 0)
    // and pops when it changes. Votes are kept per voter (CastVote), so other players' votes can be fed in
    // once the vote is networked; locally only the local player votes. Not its own igloo, not a knocked-out
    // player's, and a knocked-out player cannot vote.
    // Skip (user-approved): a player still in may press Skip instead of voting (the two exclude each other:
    // skipping takes the vote back, a vote takes the skip back; pressing Skip again takes it back). Once more
    // than half of the players still in vote for one player, or press Skip, the result is settled and the day
    // ends early (DecidedVote; MatchTimeline). At the end of the day, skips and players who did not vote count
    // together as Skip (VoteWinner).
    private bool voting;
    private readonly Dictionary<int, int> votes = new Dictionary<int, int>();
    private readonly HashSet<int> skips = new HashSet<int>();
    public bool Voting => voting;

    public void BeginVote()
    {
        voting = true;
        votes.Clear();
        skips.Clear();
        RefreshTargetMarks();
        RefreshVoteBadges();
    }

    public void EndVote()
    {
        voting = false;
        votes.Clear();
        skips.Clear();
        RefreshTargetMarks();
        RefreshVoteBadges();
    }

    // The igloo the local player voted for, or -1.
    public int LocalVote => votes.TryGetValue(LocalSlot, out int target) ? target : -1;
    public bool LocalSkipped => skips.Contains(LocalSlot);
    // Whether any voter pressed Skip (LLM players in the local preview; VoteOf below gives the full choice).
    public bool HasSkipped(int voter) => skips.Contains(voter);

    public bool CanVote(int voter, int target) =>
        CanSkip(voter) && target >= 0 && target < runners.Count && target != voter && !IsOut(target);

    public bool CanSkip(int voter) => voting && !IsOut(voter);

    // Out of the game: knocked out, or voted out into the ice hole (or no penguin there).
    public bool IsOut(int slot) =>
        slot < 0 || slot >= runners.Count || runners[slot] == null || runners[slot].KnockedOut || runners[slot].Gone;

    // Players still in (neither knocked out nor voted out).
    public int PlayersIn
    {
        get
        {
            int count = 0;
            for (int i = 0; i < runners.Count; i++)
                if (!IsOut(i))
                    count++;
            return count;
        }
    }

    // `voter` presses Skip (true) or takes it back (false).
    public void SetSkip(int voter, bool skip)
    {
        if (!skip)
            skips.Remove(voter);
        else if (CanSkip(voter))
        {
            skips.Add(voter);
            votes.Remove(voter);
        }
        else
            return;
        RefreshTargetMarks();
        RefreshVoteBadges();
    }

    // Players still in who pressed Skip.
    public int SkipCount
    {
        get
        {
            int count = 0;
            foreach (int voter in skips)
                if (CanSkip(voter))
                    count++;
            return count;
        }
    }

    // A settled vote (user-approved): more than half of the players still in voted for one player (it goes
    // whatever the rest do) or pressed Skip (nobody can go); the day may end early. The player's slot, -1 for
    // Skip, Undecided otherwise. Players who did not vote count as Skip only when the day runs out.
    public const int Undecided = -2;
    public int DecidedVote
    {
        get
        {
            if (!voting)
                return Undecided;
            int playersIn = PlayersIn;
            if (2 * SkipCount > playersIn)
                return -1;
            for (int i = 0; i < runners.Count; i++)
                if (!IsOut(i) && 2 * VoteCount(i) > playersIn)
                    return i;
            return Undecided;
        }
    }

    // The vote's result (agreed rule): skips and players still in who did not vote count together as Skip, a
    // candidate like the players. A player is voted out only with strictly more votes than Skip and than every
    // other player; otherwise (a tie, or Skip level or ahead) -1, nobody.
    public int VoteWinner()
    {
        int winner = -1, most = 0, cast = 0;
        bool tie = false;
        for (int i = 0; i < runners.Count; i++)
        {
            int count = VoteCount(i);
            cast += count;
            if (count > most)
            {
                (winner, most, tie) = (i, count, false);
            }
            else if (count == most && count > 0)
                tie = true;
        }
        int skip = PlayersIn - cast;
        return tie || most <= skip ? -1 : winner;
    }

    // Voted out (agreed rule): the penguin of `slot` runs from its slot (or out of its igloo) to the nearer
    // side of the ice hole and jumps in (the Plunge clip); it is gone until the game ends. False if it is
    // already out, busy, or there is no route or art.
    public bool Eliminate(int slot)
    {
        if (IsOut(slot))
            return false;
        PenguinRunner runner = runners[slot];
        bool inside = runner.Current == PenguinRunner.State.Inside;
        if (!inside && runner.Current != PenguinRunner.State.Idle)
            return false;
        RoleClipArt art = RoleArt("Plunge");
        int side = FishingSide(slot, !inside);
        if (art == null || side == 0)
            return false;
        if (!runner.GoAct(FishingRoute(slot, side, !inside), null, GameRunSpeed, art.Body, art.Outfit, art.Fps,
                FishingStandPoint(side), side > 0))
            return false;
        runner.MarkGone();
        comeOutWhenHome.Remove(slot);
        if (chosenTarget == slot)
            chosenTarget = -1;
        RefreshTargetMarks();
        RefreshVoteBadges();
        return true;
    }

    // `voter` votes for igloo `target`'s owner, or takes its vote back with -1.
    public void CastVote(int voter, int target)
    {
        if (target == -1)
            votes.Remove(voter);
        else if (CanVote(voter, target))
        {
            votes[voter] = target;
            skips.Remove(voter);
        }
        else
            return;
        RefreshTargetMarks();
        RefreshVoteBadges();
    }

    // A voter's current choice for the live vote table: a slot, MatchFlowService.SkipVote or NoVote.
    public int VoteOf(int voter) => skips.Contains(voter) ? MatchFlowService.SkipVote
        : votes.TryGetValue(voter, out int target) ? target : MatchFlowService.NoVote;

    // Applies a VoteOf value for `voter` (the live vote table from the host).
    public void ApplyVote(int voter, int value)
    {
        if (value == VoteOf(voter))
            return;
        if (value == MatchFlowService.SkipVote)
            SetSkip(voter, true);
        else
        {
            SetSkip(voter, false);
            CastVote(voter, value >= 0 ? value : -1);
        }
    }

    // A player who left a live match: its penguin and name disappear, and it is out like a voted-out one.
    public void RemovePlayer(int slot)
    {
        if (slot < 0 || slot >= runners.Count || runners[slot] == null || runners[slot].Gone)
            return;
        runners[slot].MarkGone();
        runners[slot].gameObject.SetActive(false);
        if (slot < nameLabels.Count && nameLabels[slot] != null)
            nameLabels[slot].gameObject.SetActive(false);
        votes.Remove(slot);
        skips.Remove(slot);
        comeOutWhenHome.Remove(slot);
        if (chosenTarget == slot)
            chosenTarget = -1;
        RefreshTargetMarks();
        RefreshVoteBadges();
    }

    public int VoteCount(int slot)
    {
        int count = 0;
        foreach (KeyValuePair<int, int> vote in votes)
            if (vote.Value == slot && CanVote(vote.Key, slot))
                count++;
        return count;
    }

    // Vote counter: a white snow bubble with a thicker rim at the bottom (themed like the UI, drawn in code,
    // no image asset) and the number, unlit, above the igloos and under the names.
    private sealed class VoteBadge
    {
        public Transform Root;
        public TextMesh Text;
        public int Shown;
        public float Pop;
    }
    private readonly List<VoteBadge> voteBadges = new List<VoteBadge>();
    private const float VoteBadgeSize = 0.6f, VoteBadgeLift = 0.38f, VotePopSeconds = 0.3f, VotePopScale = 0.4f;
    private static readonly Color VoteRimColor = new Color32(0x2b, 0x4a, 0x6b, 0xff);
    private static readonly Color VoteTextColor = new Color32(0x1f, 0x3a, 0x5c, 0xff);
    private static Sprite voteDisc;

    private static Sprite VoteDisc()
    {
        if (voteDisc != null)
            return voteDisc;
        const int size = 128;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave,
        };
        var pixels = new Color[size * size];
        float centre = size / 2f, radius = size / 2f - 2f, inner = radius - 9f, lift = 4f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float outer = Mathf.Clamp01(radius - Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f),
                    new Vector2(centre, centre)) + 0.5f);
                float fill = Mathf.Clamp01(inner - Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f),
                    new Vector2(centre, centre + lift)) + 0.5f);
                Color color = Color.Lerp(VoteRimColor, Color.white, fill);
                color.a = outer;
                pixels[y * size + x] = color;
            }
        texture.SetPixels(pixels);
        texture.Apply();
        voteDisc = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size / VoteBadgeSize,
            0, SpriteMeshType.FullRect);
        voteDisc.hideFlags = HideFlags.DontSave;
        return voteDisc;
    }

    private VoteBadge MakeVoteBadge(int slot, Vector2 position)
    {
        var root = new GameObject("Vote Count " + (slot + 1)).transform;
        root.SetParent(generated, false);
        root.localPosition = new Vector3(position.x, position.y, -0.1f);
        var disc = root.gameObject.AddComponent<SpriteRenderer>();
        disc.sprite = VoteDisc();
        disc.sharedMaterial = effectMaterial;
        disc.sortingOrder = NameOrder - 3;
        var label = new GameObject("Count");
        label.transform.SetParent(root, false);
        label.transform.localPosition = new Vector3(0f, 0.01f, -0.01f);
        var text = label.AddComponent<TextMesh>();
        text.font = nameFont;
        text.fontSize = 96;
        text.characterSize = 0.043f;
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.richText = false;
        text.color = VoteTextColor;
        var renderer = label.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = nameFont.material;
        renderer.sortingOrder = NameOrder - 2;
        root.gameObject.SetActive(false);
        return new VoteBadge { Root = root, Text = text };
    }

    private void RefreshVoteBadges()
    {
        for (int i = 0; i < voteBadges.Count; i++)
        {
            VoteBadge badge = voteBadges[i];
            if (badge == null || badge.Root == null)
                continue;
            int count = voting ? VoteCount(i) : 0;
            if (count == badge.Shown)
                continue;
            badge.Shown = count;
            badge.Root.gameObject.SetActive(count > 0);
            badge.Text.text = count.ToString();
            badge.Pop = count > 0 ? 1f : 0f;
        }
    }

    private void AnimateVoteBadges(float seconds)
    {
        foreach (VoteBadge badge in voteBadges)
        {
            if (badge == null || badge.Root == null || badge.Pop <= 0f)
                continue;
            badge.Pop = Mathf.Max(0f, badge.Pop - seconds / VotePopSeconds);
            badge.Root.localScale = Vector3.one * (1f + VotePopScale * Mathf.Sin(badge.Pop * Mathf.PI) * badge.Pop);
        }
    }

    // Clears what a night's role clips left on the ground (shields, trap peels, the tracker trail); the match
    // clock calls it when morning comes.
    public void ClearNightMarks()
    {
        DetectiveTarget = -1;
        DetectiveRoles = null;
        ambushes.Clear();
        pendingStarts.Clear();
        cueFreeAt.Clear();
        foreach (SpriteFlipbook shield in shields)
            if (shield != null)
                shield.Stop();
        foreach (SpriteRenderer peel in trapPeels)
            if (peel != null)
                peel.enabled = false;
        if (trackerTrail != null)
            trackerTrail.Stop();
    }

    // Window glow: texture fractions (y up) of the igloo art's round window, plus light shape and color.
    private static readonly Vector2 IglooWindow = new Vector2(0.2587f, 0.4336f);
    // Centre of the lamp-off pane's crop (IglooWindowDark.png; IglooWindowHeal.png shares it) as a texture
    // fraction of the igloo art.
    private static readonly Vector2 IglooWindowDark = new Vector2(0.261164f, 0.433812f);
    // Door hinge (bottom of the leaf's right edge) as a texture fraction of the igloo art, y up.
    private static readonly Vector2 IglooDoorHinge = new Vector2(0.775521f, 0.231698f);
    // Top of the dome as a texture fraction of the igloo art: heal particles rise from here.
    private static readonly Vector2 IglooApex = new Vector2(0.505582f, 0.797970f);
    // Names draw above every igloo and penguin (depth orders stay well below this).
    public const int NameOrder = 1000;
    private const float WindowLightRadius = 0.75f;
    private const float WindowLightIntensity = 1.4f;
    private static readonly Color WindowLightColor = new Color(1f, 0.78f, 0.45f);
    // Mint light at the window while a heal glows (scaled by IglooAction.Glow).
    private const float HealLightIntensity = 1.5f;
    private static readonly Color HealLightColor = new Color(0.45f, 1f, 0.7f);
    // Lime light at the window while a poisoning glows (scaled by IglooAction.Toxic).
    private const float PoisonLightIntensity = 1.3f;
    private static readonly Color PoisonLightColor = new Color(0.62f, 1f, 0.2f);
    // The thief's flashlight: a small light following the spot in the window (scaled by IglooAction.Torch).
    private const float TorchLightIntensity = 0.8f, TorchLightRadius = 0.5f;
    private static readonly Color TorchLightColor = new Color(1f, 0.95f, 0.72f);
    private static readonly Color DayBackground = new Color(0.863f, 0.929f, 0.957f);
    private static readonly Color DayNameColor = new Color32(32, 55, 73, 255);
    private static readonly Color NightNameColor = new Color32(236, 241, 250, 255);
    private readonly List<Light2D> windowLights = new List<Light2D>();
    private readonly List<Light2D> healLights = new List<Light2D>();
    private readonly List<Light2D> poisonLights = new List<Light2D>();
    private readonly List<Light2D> torchLights = new List<Light2D>();
    private readonly List<TextMesh> nameLabels = new List<TextMesh>();
    private readonly List<LobbyColor> slotColors = new List<LobbyColor>();

    // A slot's player name and outfit color as drawn (roster, else the mock player on that seat).
    public string SlotName(int slot) => slot >= 0 && slot < nameLabels.Count && nameLabels[slot] != null
        ? nameLabels[slot].text : "Player " + (slot + 1);
    public LobbyColor SlotColor(int slot) => slot >= 0 && slot < slotColors.Count ? slotColors[slot] : (LobbyColor)0;

    // The standing penguin and its white outfit (same canvas and pivot), for screen UI portraits.
    public Sprite CharacterArt => character;
    public Sprite OutfitArt => outfit;

    private bool transitioning;
    private float transitionFrom, transitionSpan, transitionDuration, transitionElapsed;

    public float TimeOfDay
    {
        get => timeOfDay;
        set
        {
            transitioning = false;
            timeOfDay = Mathf.Repeat(value, DayNightCycle.Hours);
            ApplyLighting();
        }
    }

    public bool IsTransitioning => transitioning;

    // Advances the clock forward (wrapping past midnight) to `hour` over `seconds` of play time.
    public void TransitionTimeOfDay(float hour, float seconds)
    {
        transitionFrom = timeOfDay;
        transitionSpan = Mathf.Repeat(hour - timeOfDay, DayNightCycle.Hours);
        transitionDuration = Mathf.Max(0f, seconds);
        transitionElapsed = 0f;
        transitioning = true;
    }

    public static Vector2 BoundaryPoint(float angle)
    {
        return LayoutCenter + new Vector2(IceRadii.x * Mathf.Sin(angle), IceRadii.y * Mathf.Cos(angle));
    }

    public static Vector2 SlotDirection(float angle) => new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));

    // Bottom-center of the character on the slot ray, with shortest distance `gap` inside the outline.
    public static Vector2 FootPosition(float angle, float gap)
    {
        Vector2 direction = SlotDirection(angle);
        float low = 0, high = Mathf.Max(IceRadii.x, IceRadii.y);
        for (int i = 0; i < 40; i++)
        {
            float middle = (low + high) / 2;
            if (OutsideDistance(LayoutCenter + direction * middle) < -gap)
                low = middle;
            else
                high = middle;
        }
        return LayoutCenter + direction * low;
    }

    // Body center for a character standing on its foot point.
    public static Vector2 CharacterPosition(float angle, float gap)
    {
        return FootPosition(angle, gap) + Vector2.up * CharacterHeight / 2f;
    }

    // Convex hull of Igloo.png's visible art (alpha >= 64) as texture fractions, y up.
    // Regenerate if the igloo art changes.
    private static readonly Vector2[] IglooHull =
    {
        new Vector2(0.0941f, 0.3620f), new Vector2(0.0973f, 0.3453f), new Vector2(0.1077f, 0.3206f),
        new Vector2(0.1372f, 0.2919f), new Vector2(0.1571f, 0.2775f), new Vector2(0.1898f, 0.2584f),
        new Vector2(0.2400f, 0.2384f), new Vector2(0.2823f, 0.2265f), new Vector2(0.5144f, 0.1659f),
        new Vector2(0.6300f, 0.1778f), new Vector2(0.7879f, 0.2073f), new Vector2(0.8788f, 0.2329f),
        new Vector2(0.8804f, 0.2344f), new Vector2(0.9163f, 0.3549f), new Vector2(0.9171f, 0.3620f),
        new Vector2(0.9147f, 0.4171f), new Vector2(0.9091f, 0.4585f), new Vector2(0.8995f, 0.5016f),
        new Vector2(0.8876f, 0.5399f), new Vector2(0.8740f, 0.5742f), new Vector2(0.8581f, 0.6069f),
        new Vector2(0.8429f, 0.6332f), new Vector2(0.8254f, 0.6595f), new Vector2(0.7959f, 0.6962f),
        new Vector2(0.7703f, 0.7225f), new Vector2(0.7488f, 0.7416f), new Vector2(0.7249f, 0.7600f),
        new Vector2(0.6994f, 0.7767f), new Vector2(0.6635f, 0.7959f), new Vector2(0.6372f, 0.8070f),
        new Vector2(0.6164f, 0.8142f), new Vector2(0.5869f, 0.8222f), new Vector2(0.5622f, 0.8270f),
        new Vector2(0.5215f, 0.8309f), new Vector2(0.4896f, 0.8309f), new Vector2(0.4490f, 0.8270f),
        new Vector2(0.4242f, 0.8222f), new Vector2(0.3947f, 0.8142f), new Vector2(0.3565f, 0.7998f),
        new Vector2(0.3317f, 0.7879f), new Vector2(0.3054f, 0.7727f), new Vector2(0.2863f, 0.7600f),
        new Vector2(0.2624f, 0.7416f), new Vector2(0.2408f, 0.7225f), new Vector2(0.2153f, 0.6962f),
        new Vector2(0.1858f, 0.6595f), new Vector2(0.1683f, 0.6332f), new Vector2(0.1531f, 0.6069f),
        new Vector2(0.1372f, 0.5742f), new Vector2(0.1236f, 0.5399f), new Vector2(0.1116f, 0.5016f),
        new Vector2(0.1021f, 0.4585f), new Vector2(0.0965f, 0.4171f),
    };

    // Igloo silhouette in layout units, relative to the sprite pivot.
    public static Vector2[] IglooOutline(Sprite sprite)
    {
        var outline = new Vector2[IglooHull.Length];
        for (int i = 0; i < outline.Length; i++)
            outline[i] = (Vector2.Scale(IglooHull[i], sprite.rect.size) - sprite.pivot) / sprite.pixelsPerUnit;
        return outline;
    }

    // Shortest distance to the ice outline: positive outside, negative inside.
    public static float OutsideDistance(Vector2 point)
    {
        // Newton's method on the ellipse parameter, from the point's scaled angle. Reliable for points
        // near the outline (feet and igloos); layout checks verify it against a dense scan.
        Vector2 relative = point - LayoutCenter;
        float t = Mathf.Atan2(relative.x / IceRadii.x, relative.y / IceRadii.y);
        for (int i = 0; i < 12; i++)
        {
            float sin = Mathf.Sin(t), cos = Mathf.Cos(t);
            Vector2 offset = new Vector2(IceRadii.x * sin, IceRadii.y * cos) - relative;
            Vector2 tangent = new Vector2(IceRadii.x * cos, -IceRadii.y * sin);
            Vector2 curvature = new Vector2(-IceRadii.x * sin, -IceRadii.y * cos);
            float slope = tangent.sqrMagnitude + Vector2.Dot(offset, curvature);
            t -= Mathf.Clamp(Vector2.Dot(offset, tangent) / slope, -0.3f, 0.3f);
        }
        float nearest = Vector2.Distance(BoundaryPoint(t), point);
        bool inside = relative.x * relative.x / (IceRadii.x * IceRadii.x)
            + relative.y * relative.y / (IceRadii.y * IceRadii.y) < 1;
        return inside ? -nearest : nearest;
    }

    public static float IglooClearance(Vector2 pivot, Vector2[] outline)
    {
        float clearance = float.PositiveInfinity;
        foreach (Vector2 point in outline)
            clearance = Mathf.Min(clearance, OutsideDistance(pivot + point));
        return clearance;
    }

    // Igloo pivot such that the whole igloo is outside the ice and its nearest point is exactly `gap`
    // from the line. The igloo's visual center slides outward along the slot ray.
    public static Vector2 IglooPosition(float angle, float gap, Vector2[] outline)
    {
        Vector2 min = outline[0], max = outline[0];
        foreach (Vector2 point in outline)
        {
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        Vector2 start = LayoutCenter - (min + max) / 2, normal = SlotDirection(angle);
        float low = 0, high = 12;
        for (int i = 0; i < 26; i++)
        {
            float middle = (low + high) / 2;
            if (IglooClearance(start + normal * middle, outline) < gap)
                low = middle;
            else
                high = middle;
        }
        return start + normal * high;
    }

    // Igloo pivots sampled by ray angle around the ring, cached per gap and igloo size.
    private const int RingSamples = 120;
    private static Vector2[] ringCache;
    private static float ringGap = float.NaN;
    private static Vector2 ringKey;

    private static Vector2[] IglooRing(float gap, Vector2[] outline)
    {
        Vector2 key = outline[0] + outline[outline.Length / 2] * 3.7f;
        if (ringCache != null && ringGap == gap && ringKey == key)
            return ringCache;
        var ring = new Vector2[RingSamples];
        for (int i = 0; i < RingSamples; i++)
            ring[i] = IglooPosition(2 * Mathf.PI * i / RingSamples, gap, outline);
        ringCache = ring;
        ringGap = gap;
        ringKey = key;
        return ring;
    }

    private static Vector2 RingAt(Vector2[] ring, float position)
    {
        int index = Mathf.FloorToInt(position);
        return Vector2.Lerp(ring[index % ring.Length], ring[(index + 1) % ring.Length], position - index);
    }

    // Two igloos pivoted at a and b are exactly as far apart, edge to edge, as the point (b - a) is from
    // the Minkowski sum K + (-K) of the silhouette K (https://cp-algorithms.com/geometry/minkowski.html).
    private static Vector2[] pairShapeCache;
    private static Vector2 pairShapeKey;

    private static Vector2[] PairShape(Vector2[] outline)
    {
        Vector2 key = outline[0] + outline[outline.Length / 2] * 3.7f;
        if (pairShapeCache != null && pairShapeKey == key)
            return pairShapeCache;
        var points = new System.Collections.Generic.List<Vector2>();
        foreach (Vector2 p in outline)
            foreach (Vector2 q in outline)
                points.Add(p - q);
        pairShapeCache = ConvexHull(points);
        pairShapeKey = key;
        return pairShapeCache;
    }

    // Andrew's monotone chain; counter-clockwise result.
    private static Vector2[] ConvexHull(System.Collections.Generic.List<Vector2> points)
    {
        points.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
        var hull = new Vector2[points.Count * 2];
        int k = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            int start = k;
            for (int i = 0; i < points.Count; i++)
            {
                Vector2 point = points[pass == 0 ? i : points.Count - 1 - i];
                while (k >= start + 2 && Cross(hull[k - 2], hull[k - 1], point) <= 0)
                    k--;
                hull[k++] = point;
            }
            k--;
        }
        System.Array.Resize(ref hull, k);
        return hull;
    }

    private static float Cross(Vector2 o, Vector2 a, Vector2 b) =>
        (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

    // Edge-to-edge gap between two igloos whose pivots differ by `offset`; 0 when they touch.
    public static float SilhouetteGap(Vector2 offset, Vector2[] outline)
    {
        Vector2[] shape = PairShape(outline);
        bool inside = true;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < shape.Length; i++)
        {
            Vector2 a = shape[i], b = shape[(i + 1) % shape.Length];
            inside &= Cross(a, b, offset) >= 0;
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(offset - a, ab) / ab.sqrMagnitude);
            nearest = Mathf.Min(nearest, Vector2.Distance(offset, a + ab * t));
        }
        return inside ? 0 : nearest;
    }

    // Walk clockwise along the ring from `position` to the first point whose igloo is `gap` away
    // from this one, edge to edge.
    private static float Step(Vector2[] ring, Vector2[] outline, float position, float gap)
    {
        Vector2 origin = RingAt(ring, position);
        int first = Mathf.FloorToInt(position);
        for (int i = first; i < first + ring.Length; i++)
        {
            if (SilhouetteGap(ring[(i + 1) % ring.Length] - origin, outline) < gap)
                continue;
            float low = Mathf.Max(i, position), high = i + 1;
            for (int iteration = 0; iteration < 20; iteration++)
            {
                float middle = (low + high) / 2;
                if (SilhouetteGap(RingAt(ring, middle) - origin, outline) < gap)
                    low = middle;
                else
                    high = middle;
            }
            return high;
        }
        return float.PositiveInfinity;
    }

    // Slot ray angles: the first igloo at the top, then each next one clockwise with the same
    // edge-to-edge gap, chosen so the last igloo is also that gap from the first.
    public static float[] SlotAngles(int count, float gap, Vector2[] outline)
    {
        if (count < 4 || count > 8)
            throw new System.ArgumentOutOfRangeException(nameof(count));
        Vector2[] ring = IglooRing(gap, outline);
        var positions = new float[count];
        float low = 0, high = 0;
        for (int i = 0; i < RingSamples; i++)
            high += Vector2.Distance(ring[i], ring[(i + 1) % RingSamples]);
        high /= count;
        for (int iteration = 0; iteration < 30; iteration++)
        {
            float spacing = (low + high) / 2;
            for (int i = 1; i < count; i++)
                positions[i] = Step(ring, outline, positions[i - 1], spacing);
            bool fits = positions[count - 1] < RingSamples
                && SilhouetteGap(ring[0] - RingAt(ring, positions[count - 1]), outline) >= spacing;
            if (fits)
                low = spacing;
            else
                high = spacing;
        }
        var angles = new float[count];
        for (int i = 1; i < count; i++)
        {
            positions[i] = Step(ring, outline, positions[i - 1], low);
            angles[i] = 2 * Mathf.PI * positions[i] / RingSamples;
        }
        return angles;
    }

    public static Vector2[] CharacterPositions(float[] angles, float gap)
    {
        var positions = new Vector2[angles.Length];
        for (int i = 0; i < angles.Length; i++)
            positions[i] = CharacterPosition(angles[i], gap);
        return positions;
    }

    public Vector3 ReferenceToWorld(Vector2 point)
    {
        Bounds bounds = background.sprite.bounds;
        Vector3 local = bounds.center + new Vector3(point.x / 19.2f * bounds.size.x,
            point.y / 10.8f * bounds.size.y, 0);
        return background.transform.TransformPoint(local);
    }

    private void AlignWithBackground()
    {
        if (generated == null || background == null || background.sprite == null)
            return;
        generated.position = ReferenceToWorld(Vector2.zero);
        generated.rotation = background.transform.rotation;
        Vector3 size = background.sprite.bounds.size;
        Vector3 scale = background.transform.lossyScale;
        Vector3 parentScale = transform.lossyScale;
        generated.localScale = new Vector3(size.x / 19.2f * scale.x / parentScale.x,
            size.y / 10.8f * scale.y / parentScale.y, 1);
    }

    private void OnDrawGizmosSelected()
    {
        if (background == null || background.sprite == null)
            return;
        Gizmos.color = Color.green;
        for (int i = 0; i < 96; i++)
            Gizmos.DrawLine(ReferenceToWorld(BoundaryPoint(i * Mathf.PI * 2 / 96)),
                ReferenceToWorld(BoundaryPoint((i + 1) * Mathf.PI * 2 / 96)));
        if (igloo == null)
            return;
        Gizmos.color = Color.yellow;
        foreach (float angle in SlotAngles(Mathf.Clamp(playerCount, 4, 8), IglooGapUnits, IglooOutline(igloo)))
        {
            // Slot ray from the center, through the feet, out past the ice line.
            Gizmos.DrawLine(ReferenceToWorld(LayoutCenter),
                ReferenceToWorld(LayoutCenter + SlotDirection(angle) * (IceRadii.x + 1f)));
        }
    }

    private void OnEnable() => renderedCount = 0;
    private void OnDisable() => ObserveRoster(null);

    private LobbyProfiles observedProfiles;
    private bool rosterDirty;
    // What the layout drew from the roster (count, order, ids, names, colors). A roster message with the same
    // content (the host re-sends the locked roster when a player leaves mid-match) must not rebuild: a rebuild
    // resets every penguin, so knocked-out or voted-out players would stand up again.
    private string drawnRoster;

    private static string RosterSignature(LobbyProfiles profiles)
    {
        if (profiles == null)
            return null;
        var text = new System.Text.StringBuilder();
        foreach (var player in profiles.Roster.Players)
            text.Append(player.ClientId).Append('\u001f').Append(player.Name).Append('\u001f')
                .Append((int)player.Color).Append('\u001e');
        return text.ToString();
    }

    private void ObserveRoster(LobbyProfiles profiles)
    {
        if (observedProfiles == profiles)
            return;
        if (observedProfiles != null)
            observedProfiles.Changed -= MarkRosterDirty;
        observedProfiles = profiles;
        if (profiles != null)
            profiles.Changed += MarkRosterDirty;
        rosterDirty = true;
    }

    private void MarkRosterDirty()
    {
        if (RosterSignature(observedProfiles) != drawnRoster)
            rosterDirty = true;
    }
    // Layout settings rebuild in Update; time-of-day changes only relight, so scrubbing stays cheap.
    private void OnValidate()
    {
        ApplyLighting();
#if UNITY_EDITOR
        // Edit-mode Update only follows scene changes; apply the toggles on the next Editor tick.
        if (!Application.isPlaying)
        {
            UnityEditor.EditorApplication.update -= ApplySettingsOnce;
            UnityEditor.EditorApplication.update += ApplySettingsOnce;
        }
#endif
    }

#if UNITY_EDITOR
    private void ApplySettingsOnce()
    {
        UnityEditor.EditorApplication.update -= ApplySettingsOnce;
        if (this == null || Application.isPlaying)
            return;
        ApplyRunSetting();
    }
#endif

    // Role preview stand points in front of an igloo (texture fractions, feet). Side: just left of the door,
    // facing it (framer.py's IGLOO_FEET, so the paint hits the door). Trap: the trapper, whose peel lands in
    // front of the door's left edge; TrapVictim: the visitor who slips on that peel (slip.py's peel 600
    // canvas px ahead of trapper.py's). DoorFront: in front of the door's middle, where its owner comes out.
    private static readonly Vector2 RoleSideStand = new Vector2(0.430622f, 0.142743f);
    private static readonly Vector2 RoleTrapStand = new Vector2(0.510367f, 0.142743f);
    private static readonly Vector2 RoleTrapVictim = new Vector2(0.625199f, 0.142743f);
    private static readonly Vector2 RoleDoorFront = new Vector2(0.695375f, 0.140351f);
    // Lookout: behind the dome at its right edge, where it peeks out toward the ice (lookout.py's STAND, feet);
    // igloos whose ice lies to their left use the mirrored left edge. It hides LookoutHide units further in
    // (lookout.py's HIDE) and comes and goes there straight from LookoutApproach behind the dome, unseen.
    private static readonly Vector2 RoleLookoutStand = new Vector2(0.885167f, 0.441786f);
    private const float LookoutHide = 0.264f;
    private static readonly Vector2 LookoutApproach = new Vector2(0f, 0.6f);
    // Detective: below the window, in front of the dome (detective.py's STAND); it hops up to peek in, as
    // high as RoleWindowHop (detective.py's APEX, units), so its name stays above the window.
    private static readonly Vector2 RoleWindowStand = new Vector2(0.216906f, 0.222488f);
    private const float RoleWindowHop = 0.3f;

    private RoleClipArt RoleArt(string role)
    {
        if (roleClips != null)
            foreach (RoleClipArt clip in roleClips)
                if (clip != null && clip.Name == role)
                    return clip;
        Debug.LogWarning($"GameLayout: no art for the {role} clip.", this);
        return null;
    }

    // Role clips (StartRoleAct): out of its igloo, to its spot at the target igloo, the clip, back home into
    // its igloo. Watchman: the target's owner comes out to its door front as the watchman arrives, startles
    // and goes back in. Tracker: beside the target's door; TrackerTrail draws the way the owner went (to the
    // igloo after it, as a preview, until the match records real ways), TrackerLost a "?".
    // Feet offset (layout units, facing right) of the TrapSlip clip's first frame from its pivot: the front
    // foot landing on the peel (slip.py run_x(RUN)); its last frame stands about on the pivot. The victim's
    // route ends with a straight run of TrapSlipRunUp from the left into that pose.
    private static readonly Vector2 TrapSlipStart = new Vector2(-0.267f, 0f);
    private const float TrapSlipRunUp = 0.6f;
    // The Shieldbearer's shield over its own igloo (it stays inside). False if it is not inside or has no art.
    private bool PlayShield(int slot)
    {
        if (slot >= shields.Count || shields[slot] == null || shieldFrames == null || shieldFrames.Length == 0
            || runners[slot].Current != PenguinRunner.State.Inside)
            return false;
        // Once (user requirement): the badge pops, the bubble rises, holds and fades.
        shields[slot].Play(shieldFrames, 20f, 0f, true);
        return true;
    }

    private bool StartRoleAct(int slot, int target, NightAction role)
    {
        PenguinRunner actor = runners[slot];
        if (actor.Current != PenguinRunner.State.Inside && actor.Current != PenguinRunner.State.Idle)
            return false;
        RoleClipArt art = RoleArt(role.ToString());
        if (art == null)
            return false;
        Vector2 position = iglooPositions[target] + IglooPoint(RoleSideStand);
        Vector2 start = position;
        bool flip = false, loop = false, wait = false;
        float sortY = float.NaN, labelLift = 0f;
        PenguinRunner.Route go, back;
        switch (role)
        {
            default:
                if (role == NightAction.Trapper)
                    position = start = iglooPositions[target] + IglooPoint(RoleTrapStand);
                else if (role == NightAction.Detective)
                {
                    // Right against the dome: drawn in front of the igloo it peeks into.
                    position = start = iglooPositions[target] + IglooPoint(RoleWindowStand);
                    sortY = iglooPositions[target].y + domeCenter.y - 0.1f;
                    labelLift = RoleWindowHop;
                }
                else if (role == NightAction.Lookout)
                {
                    // At the dome's edge on the ice's side, facing the ice; the clip starts and ends hidden.
                    Vector2 stand = IglooPoint(RoleLookoutStand);
                    flip = LayoutCenter.x < iglooPositions[target].x + domeCenter.x;
                    if (flip)
                        stand.x = 2f * domeCenter.x - stand.x;
                    position = iglooPositions[target] + stand;
                    start = position + new Vector2(flip ? LookoutHide : -LookoutHide, 0f);
                    Vector2 approach = start + LookoutApproach;
                    go = WithStraightEnd(ActRoute(slot, target, approach, false), start);
                    back = WithStraightStart(start, ActRoute(slot, target, approach, null));
                    break;
                }
                else if (role == NightAction.TrapSlip)
                {
                    position = iglooPositions[target] + IglooPoint(RoleTrapVictim);
                    start = position + TrapSlipStart;
                }
                if (role == NightAction.TrapSlip)
                    go = WithStraightEnd(ActRoute(slot, target, start - new Vector2(TrapSlipRunUp, 0f), false), start);
                else
                    go = ActRoute(slot, target, start, false);
                back = ActRoute(slot, target, position, null);
                break;
        }
        if (go == null || back == null)
        {
            Debug.LogWarning($"GameLayout: no route for the {role} clip of slot {slot + 1}.", this);
            return false;
        }
        if (role == NightAction.Watchman)
        {
            // The watchman holds the target's door: once it is in place (standing still) the owner comes out to
            // its door; the watchman's clip and the owner's startle start together, and the watchman keeps blocking
            // until the owner has turned back.
            loop = wait = true;
            void OwnerComesOut()
            {
                actor.ActStarted -= OwnerComesOut;
                RoleClipArt startle = RoleArt("Startle");
                Vector2 door = iglooPositions[target] + IglooPoint(RoleDoorFront);
                PenguinRunner owner = runners[target];
                void OwnerAtDoor()
                {
                    owner.ActStarted -= OwnerAtDoor;
                    actor.BeginActClip();
                }
                void OwnerTurnsBack()
                {
                    owner.ActFinished -= OwnerTurnsBack;
                    actor.ReleaseAct();
                }
                if (startle != null && owner != null)
                {
                    owner.ActStarted += OwnerAtDoor;
                    owner.ActFinished += OwnerTurnsBack;
                }
                if (startle == null || owner == null || owner.Current != PenguinRunner.State.Inside
                    || !owner.GoAct(PointRoute(target, target, door, false), PointRoute(target, target, door, null),
                        GameRunSpeed, startle.Body, startle.Outfit, startle.Fps, door, true))
                {
                    if (owner != null)
                    {
                        owner.ActStarted -= OwnerAtDoor;
                        owner.ActFinished -= OwnerTurnsBack;
                    }
                    actor.BeginActClip();
                    actor.ReleaseAct();
                }
            }
            actor.ActStarted += OwnerComesOut;
        }
        else if (role == NightAction.Trapper)
        {
            // The peel stays on the snow once the trapper has laid it.
            void PeelLaid()
            {
                actor.ActFinished -= PeelLaid;
                if (role == NightAction.Trapper)
                    ShowTrapPeel(target, true);
            }
            actor.ActFinished += PeelLaid;
        }
        else if (role == NightAction.TrapSlip)
        {
            // The peel lies there until the victim steps on it (the clip draws it from then on).
            ShowTrapPeel(target, true);
            void SteppedOn()
            {
                actor.ActStarted -= SteppedOn;
                ShowTrapPeel(target, false);
            }
            actor.ActStarted += SteppedOn;
        }
        bool going = actor.GoAct(go, back, GameRunSpeed, art.Body, art.Outfit, art.Fps, position, flip, loop, sortY,
            labelLift, wait);
        if (going && trackerTrail != null && trackerTrailShown
            && (role == NightAction.Tracker || role == NightAction.TrackerLost))
        {
            Transform wentInto = null;
            List<Vector2> trail = role == NightAction.Tracker ? TrackerTrailPoints(target, out wentInto) : null;
            trackerTrail.Play(actor, trail, wentInto, position);
        }
        return going;
    }

    // The way the owner of igloo `target` went for the Tracker clip (trackerDestination: an igloo, the ice hole,
    // or the next igloo as a preview), from where it comes out of its door to where it goes in (or stands at the
    // hole): the route's points outside the tunnels. Null if there is no route.
    private List<Vector2> TrackerTrailPoints(int target, out Transform wentInto)
    {
        wentInto = null;
        int to = trackerDestination == TrackNextIgloo ? (target + 1) % iglooPositions.Length : trackerDestination;
        PenguinRunner.Route route;
        if (to == IceHoleTarget)
        {
            int side = FishingSide(target, false);
            route = side == 0 ? null : FishingRoute(target, side, false);
        }
        else
        {
            route = to >= 0 && to < iglooPositions.Length && to != target ? VisitRoute(target, to, false) : null;
            if (to >= 0 && to < actions.Count && actions[to] != null)
                wentInto = actions[to].transform;
        }
        if (route == null || !route.Valid)
            return null;
        var points = new List<Vector2>();
        for (int i = 0; i < route.Points.Length; i++)
            if (!route.Masked[i])
                points.Add(route.Points[i]);
        return points.Count >= 2 ? points : null;
    }

    // `route` with a straight stretch on the ground from `start` (layout units) before it, or null.
    private static PenguinRunner.Route WithStraightStart(Vector2 start, PenguinRunner.Route route)
    {
        if (route == null || !route.Valid)
            return null;
        int n = route.Points.Length;
        var points = new Vector2[n + 1];
        var distances = new float[n + 1];
        var masked = new bool[n + 1];
        var shades = new float[n + 1];
        System.Array.Copy(route.Points, 0, points, 1, n);
        System.Array.Copy(route.Masked, 0, masked, 1, n);
        System.Array.Copy(route.Shades, 0, shades, 1, n);
        points[0] = start;
        masked[0] = route.Masked[0];
        shades[0] = route.Shades[0];
        float lead = Vector2.Distance(start, route.Points[0]);
        for (int i = 0; i < n; i++)
            distances[i + 1] = route.Distances[i] + lead;
        return new PenguinRunner.Route
        {
            Points = points, Distances = distances, Masked = masked, Shades = shades,
            StartDoor = route.StartDoor, StartClear = route.StartClear + lead, EndDoor = route.EndDoor,
            EndClear = route.EndClear + lead,
        };
    }

    // `route` with one more straight stretch on the ground to `end` (layout units), or null.
    private static PenguinRunner.Route WithStraightEnd(PenguinRunner.Route route, Vector2 end)
    {
        if (route == null || !route.Valid)
            return null;
        int n = route.Points.Length;
        var points = new Vector2[n + 1];
        var distances = new float[n + 1];
        var masked = new bool[n + 1];
        var shades = new float[n + 1];
        System.Array.Copy(route.Points, points, n);
        System.Array.Copy(route.Distances, distances, n);
        System.Array.Copy(route.Masked, masked, n);
        System.Array.Copy(route.Shades, shades, n);
        points[n] = end;
        distances[n] = distances[n - 1] + Vector2.Distance(points[n - 1], end);
        return new PenguinRunner.Route
        {
            Points = points, Distances = distances, Masked = masked, Shades = shades,
            StartDoor = route.StartDoor, StartClear = route.StartClear, EndDoor = route.EndDoor, EndClear = route.EndClear,
        };
    }

    private void ShowTrapPeel(int igloo, bool shown)
    {
        if (igloo >= 0 && igloo < trapPeels.Count && trapPeels[igloo] != null)
            trapPeels[igloo].enabled = shown && trapPeel != null;
    }

    // Route between igloo `slot` and `point` (layout units) beside igloo `near` (which keeps its full
    // clearance): `fromSlot` true from the penguin's slot, false out of its own igloo, null from the point
    // back into its own igloo. Null when no way keeps clear of the igloos.
    public PenguinRunner.Route PointRoute(int slot, int near, Vector2 point, bool? fromSlot)
    {
        if (iglooPositions == null || slot < 0 || slot >= iglooPositions.Length || near < 0
            || near >= iglooPositions.Length || doors.Count != iglooPositions.Length)
            return null;
        Vector2 origin = iglooPositions[slot] + domeCenter;
        var domes = new List<Vector2>();
        foreach (Vector2 position in iglooPositions)
            domes.Add((position - iglooPositions[slot]) / unitsPerPixel);
        Rect area = Rect.MinMaxRect((WalkArea.xMin - origin.x) / unitsPerPixel, (WalkArea.yMin - origin.y) / unitsPerPixel,
            (WalkArea.xMax - origin.x) / unitsPerPixel, (WalkArea.yMax - origin.y) / unitsPerPixel);
        var hole = new[] { ((IceHole - origin) / unitsPerPixel, IceHoleClearance / unitsPerPixel) };
        Vector2 offset = (point - origin) / unitsPerPixel;
        if (fromSlot.HasValue)
        {
            Vector2? start = fromSlot.Value ? (feet[slot] - origin) / unitsPerPixel : (Vector2?)null;
            List<IglooGround.Waypoint> path = IglooGround.PathBetween(start, slot, near, domes, area, hole, offset);
            PenguinRunner.Route route = path == null ? null : MakeRoute(path, origin, fromSlot.Value ? null : doors[slot],
                null, fromSlot.Value ? feet[slot] : (Vector2?)null);
            if (route != null)
                route.Points[route.Points.Length - 1] = point;
            return route;
        }
        List<IglooGround.Waypoint> home = IglooGround.PathBetween(offset, near, slot, domes, area, hole);
        return home == null ? null : MakeRoute(home, origin, null, doors[slot], point);
    }

    // Inspector run toggle: on sends every penguin into its igloo, off brings them back out to their slots
    // (a penguin still on its way turns around).
    private void ApplyRunSetting()
    {
        if (runIntoIgloos == renderedRun || generated == null)
            return;
        renderedRun = runIntoIgloos;
        if (runIntoIgloos)
            RunAllIntoIgloos();
        else
            RunAllOutOfIgloos();
    }

    private static bool Frames(Sprite[] body, Sprite[] outfit, int count) =>
        body != null && body.Length == count && outfit != null && outfit.Length == count;

    private void Update()
    {
        if (transitioning && Application.isPlaying)
        {
            transitionElapsed += Time.deltaTime;
            float t = transitionDuration > 0f ? Mathf.Clamp01(transitionElapsed / transitionDuration) : 1f;
            timeOfDay = Mathf.Repeat(transitionFrom + transitionSpan * Mathf.SmoothStep(0, 1, t), DayNightCycle.Hours);
            transitioning = t < 1f;
        }
        ApplyLighting();

        int count = Mathf.Clamp(playerCount, 4, 8);
        var session = Application.isPlaying ? RoomSessionManager.Instance : null;
        ObserveRoster(session != null ? session.Profiles : null);
        if (session != null)
        {
            // Lobby roster drives the match: player count, order, names and colors.
            // A late snapshot (or an invalid count, which clears the layout) triggers a rebuild.
            if (rosterDirty || generated == null)
                Rebuild();
        }
#if !UNITY_EDITOR
        else
            return;
#else
        else if (renderedCount != count || generated == null)
            Rebuild();
#endif

        AlignWithBackground();
        ApplyRunSetting();
        ComeOutWhenHome();
        TickNightPlayback();
        if (choosingTarget || voting)
            RefreshTargetMarks();
        if (voting)
            RefreshVoteBadges();
        AnimateVoteBadges(Time.deltaTime);
        HandleClick();

        if (layoutCamera != null && background != null)
        {
            Bounds bounds = background.bounds;
            layoutCamera.orthographicSize = Mathf.Max(bounds.extents.y, bounds.extents.x / layoutCamera.aspect);
            layoutCamera.transform.position = new Vector3(bounds.center.x, bounds.center.y,
                layoutCamera.transform.position.z);
        }
    }

    public void Rebuild()
    {
        if (igloo == null || doorFront == null || doorBack == null || character == null || outfit == null
            || doorway == null || windowDark == null || windowHeal == null || healPlus == null || healSparkle == null
            || windowPoison == null || poisonBubble == null || poisonPop == null || torchSpot == null || stealFish == null
            || effectMaterial == null || runFrames == null || runFrames.Length != PenguinRunner.RunFrames
            || runOutfitFrames == null || runOutfitFrames.Length != PenguinRunner.RunFrames
            || idleFrames == null || idleFrames.Length != PenguinIdle.TotalFrames
            || idleOutfitFrames == null || idleOutfitFrames.Length != PenguinIdle.TotalFrames
            || !Frames(dizzyFrames, dizzyOutfitFrames, PenguinRunner.DizzyFrames)
            || !Frames(faintFrames, faintOutfitFrames, PenguinRunner.FaintFrames)
            || !Frames(downFrames, downOutfitFrames, PenguinRunner.DownFrames)
            || !Frames(fishCatchFrames, fishCatchOutfitFrames, PenguinRunner.CatchFrames)
            || !Frames(fishMissFrames, fishMissOutfitFrames, PenguinRunner.MissFrames)
            || fishCatchTackle == null || fishCatchTackle.Length != PenguinRunner.CatchTackleFrames
            || fishMissTackle == null || fishMissTackle.Length != PenguinRunner.MissTackleFrames
            || !Frames(fishCatchEffect, fishCatchEffectFlipped, PenguinRunner.CatchEffectFrames)
            || spriteMaterial == null || nameFont == null)
            return;
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            var child = transform.GetChild(i);
            if (child.name != "Layout")
                continue;
            child.gameObject.SetActive(false);
            if (Application.isPlaying)
                Destroy(child.gameObject);
            else
                DestroyImmediate(child.gameObject);
        }

        rosterDirty = false;
        windowLights.Clear();
        healLights.Clear();
        poisonLights.Clear();
        torchLights.Clear();
        nameLabels.Clear();
        slotColors.Clear();
        doors.Clear();
        iglooMarks.Clear();
        voteBadges.Clear();
        votes.Clear();
        skips.Clear();
        comeOutWhenHome.Clear();
        actions.Clear();
        runners.Clear();
        idles.Clear();
        visitRoutes.Clear();
        fishingRoutes.Clear();
        visitActions.Clear();
        silentVisitors.Clear();
        pendingStarts.Clear();
        cueFreeAt.Clear();
        silhouettes.Clear();
        ambushes.Clear();
        iglooPositions = feet = null;
        renderedRun = false;
        shields.Clear();
        trapPeels.Clear();
        trackerTrail = null;
        generated = new GameObject("Layout").transform;
        generated.SetParent(transform, false);
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            generated.gameObject.tag = "EditorOnly";
            // Edit-mode layouts are regenerated on load, so keep them out of the scene file.
            generated.gameObject.hideFlags = HideFlags.DontSave;
        }
#endif
        var session = Application.isPlaying ? RoomSessionManager.Instance : null;
        var players = session != null ? session.Profiles.Roster.Players : null;
        drawnRoster = session != null ? RosterSignature(session.Profiles) : null;
        int count = players != null ? players.Count : Mathf.Clamp(playerCount, 4, 8);
        renderedCount = count;
        if (count < 4 || count > 8)
            return;
        mockSeats = new int[count];
        for (int i = 0; i < count; i++)
            mockSeats[i] = i;
        if (players == null && Application.isPlaying)
            for (int i = count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (mockSeats[i], mockSeats[j]) = (mockSeats[j], mockSeats[i]);
            }
        AlignWithBackground();
        iglooOutline = IglooOutline(igloo);
        float[] angles = SlotAngles(count, IglooGapUnits, iglooOutline);
        if (trackerPrint != null && trackerGlint != null && trackerDash != null && trackerArrow != null
            && trackerQuestion != null)
        {
            trackerTrail = new GameObject("Tracker Trail").AddComponent<TrackerTrail>();
            trackerTrail.transform.SetParent(generated, false);
            trackerTrail.Setup(new TrackerTrail.Art
            {
                Print = trackerPrint, Glint = trackerGlint, Dash = trackerDash, Arrow = trackerArrow,
                Question = trackerQuestion, Lit = spriteMaterial, Unlit = effectMaterial, OverlayOrder = NameOrder - 1,
            });
        }
        domeCenter = IglooPoint(IglooGround.DomeCenter);
        unitsPerPixel = 1f / IglooCanvasPixelsPerUnit(igloo);
        holeGlow = null;
        if (holeGlowArt != null)
        {
            // Over the background's water, under everything standing on the ground.
            holeGlow = new GameObject("Hole Glow").AddComponent<SpriteRenderer>();
            holeGlow.transform.SetParent(generated, false);
            holeGlow.transform.localPosition = FishingWater;
            holeGlow.sprite = holeGlowArt;
            holeGlow.sharedMaterial = effectMaterial;
            holeGlow.sortingOrder = -5;
            holeGlow.enabled = false;
        }
        iglooPositions = new Vector2[count];
        feet = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            iglooPositions[i] = IglooPosition(angles[i], IglooGapUnits, iglooOutline);
            feet[i] = FootPosition(angles[i], CharacterGapUnits);
        }
        for (int i = 0; i < count; i++)
        {
            // The igloo import sets its size (pixels per unit) and a base pivot, so place it unscaled.
            Vector2 iglooPosition = iglooPositions[i];
            var iglooRenderer = MakeSprite("Igloo " + (i + 1), igloo, iglooPosition,
                igloo.bounds.size, Color.white, 0, true);
            // The igloo and its door sort as one unit, by depth with the penguins: a penguin whose feet are
            // above the dome's base center on screen is behind the igloo.
            var group = iglooRenderer.gameObject.AddComponent<SortingGroup>();
            group.sortingOrder = PenguinRunner.DepthOrder(iglooPosition.y + domeCenter.y);
            var door = IglooDoor.Create(iglooRenderer.transform, IglooPoint(IglooDoorHinge), doorFront, doorBack,
                spriteMaterial, 5);
            doors.Add(door);
            SpriteRenderer mark = null;
            if (iglooOutlineArt != null)
            {
                // Above the body, under the door leaf (an open leaf covers the line).
                mark = new GameObject("Target Mark").AddComponent<SpriteRenderer>();
                mark.transform.SetParent(iglooRenderer.transform, false);
                mark.sprite = iglooOutlineArt;
                mark.sharedMaterial = effectMaterial;
                mark.sortingOrder = 1;
                mark.enabled = false;
            }
            iglooMarks.Add(mark);
            voteBadges.Add(MakeVoteBadge(i, iglooPosition + IglooPoint(IglooApex) + Vector2.up * VoteBadgeLift));
            // Warm window glow that fades in as the ambient light drops.
            var window = new GameObject("Window Light").AddComponent<Light2D>();
            window.transform.SetParent(iglooRenderer.transform, false);
            window.transform.localPosition = IglooPoint(IglooWindow);
            window.lightType = Light2D.LightType.Point;
            window.shadowsEnabled = false;
            window.color = WindowLightColor;
            // Point radii are world units and ignore the transform's scale.
            window.pointLightOuterRadius = WindowLightRadius * generated.lossyScale.x;
            window.pointLightInnerRadius = 0.08f * generated.lossyScale.x;
            window.falloffIntensity = 0.6f;
            windowLights.Add(window);
            var healLight = Instantiate(window, iglooRenderer.transform, false);
            healLight.name = "Heal Light";
            healLight.color = HealLightColor;
            healLight.enabled = false;
            healLights.Add(healLight);
            var poisonLight = Instantiate(window, iglooRenderer.transform, false);
            poisonLight.name = "Poison Light";
            poisonLight.color = PoisonLightColor;
            poisonLight.enabled = false;
            poisonLights.Add(poisonLight);
            var torchLight = Instantiate(window, iglooRenderer.transform, false);
            torchLight.name = "Torch Light";
            torchLight.color = TorchLightColor;
            torchLight.pointLightOuterRadius = TorchLightRadius * WindowLightRadius * generated.lossyScale.x;
            torchLight.enabled = false;
            torchLights.Add(torchLight);
            var pane = new GameObject("Window Dark").AddComponent<SpriteRenderer>();
            pane.transform.SetParent(iglooRenderer.transform, false);
            pane.transform.localPosition = IglooPoint(IglooWindowDark);
            pane.sprite = windowDark;
            pane.sharedMaterial = spriteMaterial;
            pane.sortingOrder = 1;
            var action = iglooRenderer.gameObject.AddComponent<IglooAction>();
            action.Setup(iglooRenderer.transform, pane, 1f / unitsPerPixel);
            var healPane = new GameObject("Window Heal").AddComponent<SpriteRenderer>();
            healPane.transform.SetParent(iglooRenderer.transform, false);
            healPane.transform.localPosition = IglooPoint(IglooWindowDark);
            healPane.sprite = windowHeal;
            healPane.sharedMaterial = spriteMaterial;
            healPane.sortingOrder = 2;
            var poisonPane = new GameObject("Window Poison").AddComponent<SpriteRenderer>();
            poisonPane.transform.SetParent(iglooRenderer.transform, false);
            poisonPane.transform.localPosition = IglooPoint(IglooWindowDark);
            poisonPane.sprite = windowPoison;
            poisonPane.sharedMaterial = spriteMaterial;
            poisonPane.sortingOrder = 3;
            // The flashlight spot glows (unlit) and wanders inside the window hole, about the window centre.
            var spot = new GameObject("Torch Spot").AddComponent<SpriteRenderer>();
            spot.transform.SetParent(iglooRenderer.transform, false);
            spot.transform.localPosition = IglooPoint(IglooWindow);
            spot.sprite = torchSpot;
            spot.sharedMaterial = effectMaterial;
            spot.sortingOrder = 4;
            // Particles stay out of the igloo's sorting group and its motion: unlit, above igloos and penguins.
            var particles = new GameObject("Action Particles " + (i + 1)).transform;
            particles.SetParent(generated, false);
            action.SetupEffects(new IglooAction.EffectArt
            {
                HealPane = healPane, PoisonPane = poisonPane, TorchSpot = spot,
                Plus = healPlus, Sparkle = healSparkle, Fish = stealFish, Bubble = poisonBubble, Pop = poisonPop,
                Material = effectMaterial, SortingOrder = NameOrder - 1,
            }, particles, iglooPosition, IglooPoint(IglooApex), IglooPoint(IglooWindow));
            actions.Add(action);
            // Shield preview: frames over the whole igloo, unlit, in front of its door within its group.
            var shield = new GameObject("Shield").AddComponent<SpriteRenderer>();
            shield.transform.SetParent(iglooRenderer.transform, false);
            shield.sharedMaterial = effectMaterial;
            shield.sortingOrder = 10;
            var flipbook = shield.gameObject.AddComponent<SpriteFlipbook>();
            flipbook.Setup(shield);
            shields.Add(flipbook);
            // Trap preview: the peel left in front of this igloo's door (behind penguins at the same depth).
            var peel = new GameObject("Trap Peel " + (i + 1)).AddComponent<SpriteRenderer>();
            peel.transform.SetParent(generated, false);
            Vector2 peelAt = iglooPosition + IglooPoint(RoleTrapStand);
            peel.transform.localPosition = peelAt;
            peel.sprite = trapPeel;
            peel.sharedMaterial = spriteMaterial;
            peel.sortingOrder = PenguinRunner.DepthOrder(peelAt.y) - 1;
            peel.enabled = false;
            trapPeels.Add(peel);
            // Penguin pivot is its feet; the penguin stays untinted and its outfit carries the player color.
            Vector2 foot = FootPosition(angles[i], CharacterGapUnits);
            var penguin = MakeSprite("Character " + (i + 1), character, foot,
                character.bounds.size, Color.white, PenguinRunner.DepthOrder(foot.y), true);
            // The art faces right: penguins on the right half turn left, toward the middle.
            penguin.flipX = SlotDirection(angles[i]).x > 0.001f;

            // Mock players keep the lobby's default pairing (Player n+1 in color n), on shuffled seats.
            LobbyColor color = players != null ? players[i].Color : (LobbyColor)mockSeats[i];
            slotColors.Add(color);
            var clothes = new GameObject("Outfit").AddComponent<SpriteRenderer>();
            clothes.transform.SetParent(penguin.transform, false);
            clothes.sprite = outfit;
            clothes.sharedMaterial = spriteMaterial;
            clothes.color = PlayerColor(color);
            clothes.flipX = penguin.flipX;
            clothes.sortingOrder = penguin.sortingOrder + 1;

            var label = new GameObject("Name");
            label.transform.SetParent(penguin.transform, false);
            label.transform.localPosition = new Vector3(0, CharacterHeight / 2f + 0.55f, -0.1f);
            var text = label.AddComponent<TextMesh>();
            text.font = nameFont;
            text.fontSize = 64;
            text.characterSize = 0.04f;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.richText = false;
            text.text = players != null ? players[i].Name : "Player " + (mockSeats[i] + 1);
            nameLabels.Add(text);
            var renderer = label.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = nameFont.material;
            renderer.sortingOrder = NameOrder;

            // Doorway mask outside the igloo's sorting group, so it reaches the penguin's renderers.
            var mask = new GameObject("Doorway " + (i + 1)).AddComponent<SpriteMask>();
            mask.transform.SetParent(generated, false);
            mask.transform.localPosition = iglooPosition + IglooPoint(IglooDoorHinge);
            mask.sprite = doorway;

            var runner = penguin.gameObject.AddComponent<PenguinRunner>();
            runner.Setup(penguin, clothes, renderer, runFrames, runOutfitFrames);
            runner.SetupKnockOut(dizzyFrames, dizzyOutfitFrames, faintFrames, faintOutfitFrames, downFrames,
                downOutfitFrames);
            runner.DizzySpeed = DizzySpeed;
            runner.SetupSlide(slideFrames, slideOutfitFrames);
            runner.Slides = SlideOnLongRuns;
            // Fishing: the tackle in front of the outfit (lit, by depth), the catch's sparkles and "+1" unlit
            // above every igloo and penguin.
            var tackle = new GameObject("Tackle").AddComponent<SpriteRenderer>();
            tackle.transform.SetParent(penguin.transform, false);
            tackle.sharedMaterial = spriteMaterial;
            var effect = new GameObject("Fish Effect").AddComponent<SpriteRenderer>();
            effect.transform.SetParent(penguin.transform, false);
            effect.sharedMaterial = effectMaterial;
            effect.sortingOrder = NameOrder - 1;
            runner.SetupFishing(tackle, effect, fishCatchFrames, fishCatchOutfitFrames, fishCatchTackle,
                fishCatchEffect, fishCatchEffectFlipped, fishMissFrames, fishMissOutfitFrames, fishMissTackle);
            var otherDomes = new List<Vector2>();
            for (int other = 0; other < count; other++)
                if (other != i)
                    otherDomes.Add((iglooPositions[other] - iglooPosition) / unitsPerPixel);
            var route = IglooGround.PathToDoor((foot - iglooPosition - domeCenter) / unitsPerPixel, otherDomes);
            runner.SetHome(MakeRoute(route, iglooPosition + domeCenter, null, door, foot));
            int visitor = i;
            runner.GuestArrived += (door, seconds) => PlayAction(visitor, door, seconds);
            runners.Add(runner);

            // Each penguin gets its own random breath phase, speed and clip order.
            var idle = penguin.gameObject.AddComponent<PenguinIdle>();
            idle.Setup(penguin, clothes, runner, idleFrames, idleOutfitFrames,
                unchecked(System.Environment.TickCount * 31 + i * 7919), true);
            idles.Add(idle);
        }
#if UNITY_EDITOR
        if (!Application.isPlaying)
            foreach (Transform part in generated.GetComponentsInChildren<Transform>(true))
                part.gameObject.hideFlags = HideFlags.DontSave;
#endif
        ApplyLighting();
    }

    // The penguin of `visitor` went in through `door`: that igloo plays the visit's action for the stay.
    private void PlayAction(int visitor, IglooDoor door, float seconds)
    {
        int igloo = doors.IndexOf(door);
        if (igloo < 0 || igloo >= actions.Count || actions[igloo] == null)
            return;
        if (silentVisitors.Remove(visitor))
            return;
        if (!visitActions.TryGetValue(visitor, out IglooAction.Kind action))
            action = IglooAction.Kind.KnockOut;
        actions[igloo].Play(seconds, action);
    }

    // Igloo art point (texture fraction, y up) in the igloo sprite's local units.
    private Vector2 IglooPoint(Vector2 fraction) => IglooArtPoint(igloo, fraction);

    public static Vector2 IglooArtPoint(Sprite sprite, Vector2 fraction) =>
        (Vector2.Scale(fraction, sprite.rect.size) - sprite.pivot) / sprite.pixelsPerUnit;

    // Igloo art canvas pixels (IglooGround's units) per layout unit.
    public static float IglooCanvasPixelsPerUnit(Sprite sprite) =>
        IglooGround.CanvasPixels * sprite.pixelsPerUnit / sprite.rect.width;

    // Ambient light, window glow, letterbox color, and name contrast for the current time of day.
    // Names stay unlit, switching to a light color at night so they remain readable.
    private void ApplyLighting()
    {
        DayNightCycle.Evaluate(timeOfDay, out Color ambient, out float intensity);
        float darkness = DayNightCycle.Darkness(intensity);
        if (globalLight != null)
        {
            globalLight.color = ambient;
            globalLight.intensity = intensity;
        }
        if (layoutCamera != null)
        {
            Color background = DayBackground * ambient * intensity;
            background.a = 1f;
            layoutCamera.backgroundColor = background;
        }
        for (int i = 0; i < windowLights.Count; i++)
        {
            Light2D window = windowLights[i];
            if (window == null)
                continue;
            float lamp = i < actions.Count && actions[i] != null ? actions[i].Lamp : 1f;
            window.intensity = WindowLightIntensity * darkness * lamp;
            window.enabled = darkness * lamp > 0.001f;
            IglooAction action = i < actions.Count ? actions[i] : null;
            if (action == null)
                continue;
            SetLight(i < healLights.Count ? healLights[i] : null, HealLightIntensity * darkness * action.Glow);
            SetLight(i < poisonLights.Count ? poisonLights[i] : null, PoisonLightIntensity * darkness * action.Toxic);
            Light2D torch = i < torchLights.Count ? torchLights[i] : null;
            if (torch != null)
                torch.transform.localPosition = action.TorchPoint;
            SetLight(torch, WindowLightIntensity * TorchLightIntensity * darkness * action.Torch);
        }
        Color nameColor = Color.Lerp(DayNameColor, NightNameColor, darkness);
        foreach (TextMesh label in nameLabels)
            if (label != null)
                label.color = nameColor;
    }

    private static void SetLight(Light2D light, float intensity)
    {
        if (light == null)
            return;
        light.intensity = intensity;
        light.enabled = intensity > 0.001f;
    }

    private SpriteRenderer MakeSprite(string objectName, Sprite sprite, Vector2 position,
        Vector2 size, Color color, int order, bool anchorAtPivot = false)
    {
        var item = new GameObject(objectName);
        item.transform.SetParent(generated, false);
        item.transform.localPosition = position;
        item.transform.localScale = new Vector3(size.x / sprite.bounds.size.x,
            size.y / sprite.bounds.size.y, 1);
        // Keep the visual center stable unless the sprite's pivot is the intended anchor.
        if (!anchorAtPivot)
            item.transform.localPosition -= Vector3.Scale(sprite.bounds.center, item.transform.localScale);
        var renderer = item.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sharedMaterial = spriteMaterial;
        renderer.color = color;
        renderer.sortingOrder = order;
        return renderer;
    }
}

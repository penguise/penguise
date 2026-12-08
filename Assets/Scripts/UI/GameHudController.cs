using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.UIElements;

// Match HUD (Hud.uxml, instanced in Chat.uxml on the same panel): a phase sign at the top right
// showing MatchTimeline (get ready, or night/day and its number, the current step, seconds left, and
// a PhaseClock ring around a sun or a moon) and the local player's card at the top of the left
// column, above the chat, where it never covers an igloo: one row of penguin badge, role and fish at
// home as FishSlots (red outlines when the igloo is out of fish), no explanatory text. Roles and fish
// do not exist yet, so those come from the preview fields; the badge uses the local roster color in
// a live session. Under the phase sign, while talking and voting, the Skip key (user-approved) shows how
// many players still in pressed it out of how many are still in; pressing it skips (takes the local vote
// back), pressing it again takes the skip back. A player who is out sees it disabled.
[RequireComponent(typeof(PanelRenderer))]
public sealed class GameHudController : MonoBehaviour
{
    public const int MaxFish = FishRules.MaxFish;
    private const string TableName = "Game";
    private const float LowSeconds = 5;

    // The role sign shows the dealt role (MatchTimeline.LocalRole); the preview role only stands in before
    // one is dealt (edit mode). Fish do not exist yet.
    [Header("Preview (role before dealing; no fish yet)")]
    [SerializeField] private MatchRole previewRole = MatchRole.Detective;
    // Watchman, Trapper, Detective, Tracker and Lookout: dealt in their traitor form.
    [SerializeField] private bool previewTraitorForm;
    [SerializeField, Range(0, MaxFish)] private int previewFish = 3;
    [SerializeField] private LobbyColor previewColor = LobbyColor.Red;

    private PanelRenderer panel;
    private VisualElement hud;
    private VisualElement phaseSign;
    private VisualElement selfCard;
    private Label phaseWord;
    private Label phaseRound;
    private Label phaseStep;
    private Label phaseTime;
    private Label role;
    private PhaseClock clock;
    private VisualElement skipSlot;
    private Button skip;
    private Label skipCount;
    // Menu over the clicked igloo when the local player has two ways to act (GameLayout.TwoWays).
    private VisualElement actMenu;
    private VisualElement detect;
    private readonly VisualElement[] detectRows = new VisualElement[2];
    private readonly Label[] detectRoles = new Label[2];
    private readonly Label[] detectSides = new Label[2];
    private DealtRole[] shownDetectRoles;
    private Button actRole;
    private Button actKnock;
    private MatchRole shownActRole;
    private bool actRoleShown;
    private readonly FishSlot[] fish = new FishSlot[MaxFish];
    private VisualElement badgeSlot;
    private PenguinBadge badge;
    private LobbyColor badgeColor;
    private GameLayout layout;
    private MatchTimeline timeline;
    private readonly SurfaceTint tint = new SurfaceTint();

    // Last values pushed to the UI; -1/null force the first refresh.
    private int shownRound = -1;
    private MatchTimeline.Step shownStep;
    private bool stepShown;
    private MatchRole shownRole;
    private bool roleShown;
    private int shownFish = -1;
    private int shownSeconds = -1;
    private int shownSkips = -1;
    private int shownPlayersIn = -1;

    private void OnEnable()
    {
        panel = GetComponent<PanelRenderer>();
        panel.RegisterUIReloadCallback(OnUIReload);
    }

    private void OnDisable()
    {
        panel.UnregisterUIReloadCallback(OnUIReload);
        UnhookKeys();
        if (GameLayout.ScreenPointOverUI == (System.Func<Vector2, bool>)OverControls)
            GameLayout.ScreenPointOverUI = null;
    }

    private void UnhookKeys()
    {
        if (skip != null)
            skip.clicked -= OnSkip;
        if (actRole != null)
            actRole.clicked -= OnActRole;
        if (actKnock != null)
            actKnock.clicked -= OnActKnock;
    }

    private void OnValidate()
    {
        // Redraw whatever the Inspector changed.
        shownRound = -1;
        stepShown = roleShown = actRoleShown = false;
        shownFish = shownSeconds = shownSkips = shownPlayersIn = -1;
    }

    private void OnUIReload(PanelRenderer renderer, VisualElement root, int version)
    {
        hud = root.Q<VisualElement>("hud");
        phaseSign = root.Q<VisualElement>("hud-phase");
        selfCard = root.Q<VisualElement>("hud-self");
        phaseWord = root.Q<Label>("hud-phase-word");
        phaseRound = root.Q<Label>("hud-phase-round");
        phaseStep = root.Q<Label>("hud-phase-step");
        phaseTime = root.Q<Label>("hud-phase-time");
        role = root.Q<Label>("hud-role");
        var clockSlot = root.Q<VisualElement>("hud-clock-slot");
        badgeSlot = root.Q<VisualElement>("hud-badge-slot");
        var fishRow = root.Q<VisualElement>("hud-fish");
        UnhookKeys();
        actMenu = root.Q<VisualElement>("hud-act-menu");
        actRole = root.Q<Button>("hud-act-role");
        actKnock = root.Q<Button>("hud-act-knock");
        detect = root.Q<VisualElement>("hud-detect");
        var detectTitle = root.Q<Label>("hud-detect-title");
        for (int i = 0; i < 2; i++)
        {
            detectRows[i] = root.Q<VisualElement>("hud-detect-row-" + i);
            detectRoles[i] = root.Q<Label>("hud-detect-role-" + i);
            detectSides[i] = root.Q<Label>("hud-detect-side-" + i);
        }
        shownDetectRoles = null;
        skipSlot = root.Q<VisualElement>("hud-skip-slot");
        skip = root.Q<Button>("hud-skip");
        skipCount = root.Q<Label>("hud-skip-count");
        var skipWord = root.Q<Label>("hud-skip-word");
        if (hud == null || phaseSign == null || selfCard == null || phaseWord == null || phaseRound == null
            || phaseStep == null || phaseTime == null || role == null || clockSlot == null
            || badgeSlot == null || fishRow == null || skipSlot == null || skip == null || skipCount == null
            || skipWord == null || actMenu == null || actRole == null || actKnock == null || detect == null
            || detectTitle == null || System.Array.IndexOf(detectRows, null) >= 0
            || System.Array.IndexOf(detectRoles, null) >= 0 || System.Array.IndexOf(detectSides, null) >= 0)
        {
            hud = null;
            Debug.LogError("HUD elements were not found.", this);
            return;
        }

        clockSlot.Clear();
        clock = new PhaseClock();
        clock.style.flexGrow = 1;
        clockSlot.Add(clock);
        fishRow.Clear();
        for (int i = 0; i < MaxFish; i++)
        {
            fish[i] = new FishSlot();
            fish[i].AddToClassList("hud-fish-slot");
            fishRow.Add(fish[i]);
        }
        if (selfCard.Q<SnowCap>() == null)
        {
            var snow = new SnowCap();
            snow.AddToClassList("hud-snow-cap");
            selfCard.Add(snow);
        }
        badgeSlot.Clear();
        badge = null;
        skip.clicked += OnSkip;
        skipWord.SetBinding(nameof(Label.text), new LocalizedString(TableName, "hud.skip"));
        actRole.clicked += OnActRole;
        actKnock.clicked += OnActKnock;
        actKnock.SetBinding(nameof(Button.text), new LocalizedString(TableName, "hud.act.knock_out"));
        detectTitle.SetBinding(nameof(Label.text), new LocalizedString(TableName, "hud.detect.title"));
        GameLayout.ScreenPointOverUI = OverControls;

        tint.SetRoots(phaseSign, selfCard, actMenu, detect);
        OnValidate();
        Refresh();
    }

    private void Update() => Refresh();

    private void Refresh()
    {
        if (hud == null)
            return;

        if (timeline == null)
            timeline = FindFirstObjectByType<MatchTimeline>();
        var step = timeline != null ? timeline.CurrentStep : MatchTimeline.Step.GetReady;
        bool night = MatchTimeline.IsNight(step);
        int round = timeline != null ? timeline.Round : 0;
        if (round != shownRound)
        {
            shownRound = round;
            phaseRound.text = round > 0 ? round.ToString() : string.Empty;
        }
        if (!stepShown || step != shownStep)
        {
            stepShown = true;
            shownStep = step;
            string word = step == MatchTimeline.Step.GetReady ? "hud.get_ready" : night ? "hud.night" : "hud.day";
            phaseWord.SetBinding(nameof(Label.text), new LocalizedString(TableName, word));
            phaseStep.SetBinding(nameof(Label.text), new LocalizedString(TableName, StepKey(step)));
        }

        float total = timeline != null ? timeline.StepSeconds : 1f;
        float left = timeline != null ? timeline.SecondsLeft : 1f;
        // Before a live match's clock starts there is no time to show (the placeholder read as a frozen 1).
        bool waiting = timeline != null && timeline.WaitingForClock;
        int seconds = waiting ? -1 : Mathf.CeilToInt(left);
        // The short dusk and dawn pauses never turn red.
        bool low = left <= LowSeconds && total > LowSeconds;
        if (seconds != shownSeconds)
        {
            shownSeconds = seconds;
            phaseTime.text = waiting ? string.Empty : seconds.ToString();
            phaseTime.EnableInClassList("hud-phase-time-low", low);
        }
        clock.Set(left / total, night, low);
        // The sign wobbles during the last seconds.
        float wobble = low ? Mathf.Sin(Time.time * 18f) * 2.5f : 0f;
        phaseSign.style.rotate = new Rotate(Angle.Degrees(2f + wobble));

        MatchRole current = Role;
        if (!roleShown || current != shownRole)
        {
            roleShown = true;
            shownRole = current;
            role.SetBinding(nameof(Label.text), new LocalizedString(TableName, "role." + MatchRoles.Key(current)));
        }

        var color = PlayerColor;
        if (badge == null || color != badgeColor)
        {
            badgeSlot.Clear();
            badgeColor = color;
            badge = new PenguinBadge(GameLayout.PlayerColor(color));
            badge.style.flexGrow = 1;
            badgeSlot.Add(badge);
        }

        // The local match logic's fish once known, else the preview value.
        int fishNow = timeline != null && timeline.LocalFish.HasValue ? timeline.LocalFish.Value : previewFish;
        if (fishNow != shownFish)
        {
            shownFish = fishNow;
            for (int i = 0; i < MaxFish; i++)
                fish[i].Set(i < fishNow, fishNow == 0);
        }

        RefreshSkip(step);
        RefreshActMenu(current);
        RefreshDetective();
        ApplyDayNight();
    }

    private void RefreshSkip(MatchTimeline.Step step)
    {
        if (layout == null)
            layout = FindFirstObjectByType<GameLayout>();
        bool shown = step == MatchTimeline.Step.TalkAndVote && layout != null && layout.Voting;
        skipSlot.EnableInClassList("hud-hidden", !shown);
        if (!shown)
            return;
        int skips = layout.SkipCount, playersIn = layout.PlayersIn;
        if (skips != shownSkips || playersIn != shownPlayersIn)
        {
            shownSkips = skips;
            shownPlayersIn = playersIn;
            skipCount.text = $"{skips}/{playersIn}";
        }
        skip.EnableInClassList("pg-key-primary", layout.LocalSkipped);
        skip.SetEnabled(layout.CanSkip(layout.LocalSlot));
    }

    private void OnSkip()
    {
        if (layout != null && layout.Voting)
            layout.SetSkip(layout.LocalSlot, !layout.LocalSkipped);
    }

    // While a red traitor chooses (GameLayout.TwoWays): the menu over the clicked igloo, two actions: its
    // role's (hud.act.<role>, e.g. Track) or a knock-out; the way already picked for that igloo is beak orange, pressing it again takes the pick back.
    private void RefreshActMenu(MatchRole current)
    {
        int target = layout != null && layout.ChoosingTarget && layout.TwoWays ? layout.MenuTarget : -1;
        Vector2? top = target >= 0 ? layout.IglooScreenTop(target) : null;
        bool shown = top.HasValue && actMenu.panel != null;
        actMenu.EnableInClassList("hud-hidden", !shown);
        if (!shown)
            return;
        if (!actRoleShown || current != shownActRole)
        {
            actRoleShown = true;
            shownActRole = current;
            actRole.SetBinding(nameof(Button.text), new LocalizedString(TableName, "hud.act." + MatchRoles.Key(current)));
        }
        // Over the igloo; below it when the screen has no room above (the top igloo), always inside the screen.
        Vector2 point = RuntimePanelUtils.ScreenToPanel(actMenu.panel,
            new Vector2(top.Value.x, Screen.height - top.Value.y));
        Vector2 size = actMenu.layout.size;
        float y = point.y - MenuGap - size.y;
        if (y < ScreenMargin && layout.IglooScreenBottom(target) is Vector2 bottom)
            y = RuntimePanelUtils.ScreenToPanel(actMenu.panel, new Vector2(bottom.x, Screen.height - bottom.y)).y + MenuGap;
        PlaceInside(actMenu, point.x - size.x * 0.5f, y);
        bool picked = layout.ChosenTarget == target;
        actRole.EnableInClassList("pg-key-primary", picked && !layout.ChosenKnockOut);
        actKnock.EnableInClassList("pg-key-primary", picked && layout.ChosenKnockOut);
    }

    // The local Detective's result (GameLayout.DetectiveTarget/Roles): the two roles it saw, each with its side,
    // beside the checked igloo on the side facing the ring's middle, until morning.
    private void RefreshDetective()
    {
        int target = layout != null && layout.DetectiveRoles != null ? layout.DetectiveTarget : -1;
        bool onLeft = false;
        Vector2? side = target >= 0 ? layout.IglooScreenSide(target, out onLeft) : null;
        bool shown = side.HasValue && detect.panel != null;
        detect.EnableInClassList("hud-hidden", !shown);
        if (!shown)
            return;
        if (shownDetectRoles != layout.DetectiveRoles)
        {
            shownDetectRoles = layout.DetectiveRoles;
            for (int i = 0; i < 2; i++)
            {
                DealtRole seen = shownDetectRoles[i];
                string sideName = seen.Side.ToString().ToLowerInvariant();
                foreach (string name in new[] { "innocent", "traitor", "neutral" })
                    detectRows[i].EnableInClassList("hud-detect-" + name, name == sideName);
                detectRoles[i].SetBinding(nameof(Label.text),
                    new LocalizedString(TableName, "role." + MatchRoles.Key(seen.Role)));
                detectSides[i].SetBinding(nameof(Label.text), new LocalizedString(TableName, "help.side." + sideName));
            }
            // New side chips: the night tint must read them again.
            tint.Forget(detect);
        }
        Vector2 point = RuntimePanelUtils.ScreenToPanel(detect.panel, new Vector2(side.Value.x, Screen.height - side.Value.y));
        Vector2 size = detect.layout.size;
        PlaceInside(detect, onLeft ? point.x - 8f - size.x : point.x + 8f, point.y - size.y * 0.5f);
    }

    private const float MenuGap = 6f, ScreenMargin = 8f;

    // Puts a floating box (left/top: its top-left corner in panel units) where asked, moved back inside the
    // screen if it would stick out. Its size is known only after a layout pass: until then it stays invisible,
    // so it never shows for a frame off the screen.
    private static void PlaceInside(VisualElement element, float left, float top)
    {
        Vector2 size = element.layout.size;
        bool measured = size.x > 0f && size.y > 0f && !float.IsNaN(size.x) && !float.IsNaN(size.y);
        element.style.visibility = measured ? Visibility.Visible : Visibility.Hidden;
        if (!measured)
            return;
        Rect screen = element.panel.visualTree.layout;
        element.style.left = Mathf.Clamp(left, ScreenMargin, Mathf.Max(ScreenMargin, screen.width - size.x - ScreenMargin));
        element.style.top = Mathf.Clamp(top, ScreenMargin, Mathf.Max(ScreenMargin, screen.height - size.y - ScreenMargin));
    }

    private void OnActRole() => PickWay(false);

    private void OnActKnock() => PickWay(true);

    private void PickWay(bool knockOut)
    {
        if (layout == null || !layout.ChoosingTarget || layout.MenuTarget < 0)
            return;
        int target = layout.MenuTarget;
        bool same = layout.ChosenTarget == target && layout.ChosenKnockOut == knockOut;
        layout.ChooseTarget(same ? -1 : target, knockOut);
    }

    // A click on a HUD key (Skip, the igloo menu) must not also reach the igloo underneath
    // (GameLayout.ScreenPointOverUI).
    private bool OverControls(Vector2 screen) =>
        !skipSlot.ClassListContains("hud-hidden") && Over(skip, screen)
        || !actMenu.ClassListContains("hud-hidden") && Over(actMenu, screen);

    private static bool Over(VisualElement element, Vector2 screen)
    {
        if (element == null || element.panel == null)
            return false;
        Vector2 point = RuntimePanelUtils.ScreenToPanel(element.panel, new Vector2(screen.x, Screen.height - screen.y));
        for (VisualElement picked = element.panel.Pick(point); picked != null; picked = picked.parent)
            if (picked == element)
                return true;
        return false;
    }

    // The local player's role as they see it (a Fool would see its believed role) and its form.
    public MatchRole Role => Dealt?.Role ?? previewRole;
    public bool TraitorForm => Dealt.HasValue ? Dealt.Value.TraitorForm
        : previewTraitorForm && MatchRoles.HasTraitorForm(previewRole);

    private DealtRole? Dealt
    {
        get
        {
            if (timeline == null && Application.isPlaying)
                timeline = FindFirstObjectByType<MatchTimeline>();
            return timeline != null ? timeline.LocalRole : null;
        }
    }
    public LobbyColor PlayerColor => LocalColor();

    private LobbyColor LocalColor()
    {
        var manager = Application.isPlaying ? RoomSessionManager.Instance : null;
        if (manager != null && manager.Profiles.IsConnected
            && manager.Profiles.Roster.TryGet(manager.Profiles.LocalClientId, out var self))
            return self.Color;
        return previewColor;
    }

    private static string StepKey(MatchTimeline.Step step) => step switch
    {
        MatchTimeline.Step.GetReady => "hud.step.see_role",
        MatchTimeline.Step.NightFalls => "hud.step.night_falls",
        MatchTimeline.Step.ChooseTarget => "hud.step.choose_target",
        MatchTimeline.Step.UseRole => "hud.step.use_role",
        MatchTimeline.Step.MorningComes => "hud.step.morning_comes",
        MatchTimeline.Step.VoteResult => "hud.step.vote_result",
        _ => "hud.step.talk_vote",
    };

    // Same dimming as the chat panel (DayNightCycle.InterfaceTint): surfaces only, text keeps its color.
    private void ApplyDayNight()
    {
        if (layout == null)
            layout = FindFirstObjectByType<GameLayout>();
        tint.Apply(layout != null ? layout.TimeOfDay : DayNightCycle.Noon);
    }
}

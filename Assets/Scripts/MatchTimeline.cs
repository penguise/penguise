using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

// Match clock with the agreed timers (local only: every player runs it from Game's load; host sync
// comes with the match logic). Get ready first (the first day: everyone stands on their slot and
// sees their role, no vote), then night and day in turn with a short pause between them (dusk,
// dawn). Night: choose a target, then use the role. Day: chat and vote in one window, then the vote
// result: the most voted runs to the ice hole and jumps in (user-approved pause, long enough for the
// farthest igloo's ~8.2 s jump) before dusk. Dusk (user-approved 5 s) lets every penguin get into its
// igloo (up to ~4.6 s) before the night's steps start.
// GameLayout.TimeOfDay follows the clock: every segment sweeps its own span of hours, so the light
// moves continuously through the whole match. Penguins run into their igloos when night falls and
// back out to their slots when morning comes. While a target is chosen, GameLayout's target choice
// runs (green outlines on the igloos the player may pick, red on the pick); when it ends, the local
// penguin acts on its pick by itself (GameLayout.StartNightAction; user requirement: no second click), and
// the longest action (~17 s at run speed 2) fits the 20 s role step. During the day, GameLayout's vote runs
// (clicking an igloo votes for it; a counter over each igloo). When every player still in presses Skip
// (user-approved), the day ends at once: the vote result is skipped (nobody is voted out) and dusk starts,
// sweeping from the hour the day had reached. Play mode only.
// Roles: in a live match the host deals them (MatchRoleService) and this client only learns its own (as it
// believes it) and those revealed to everyone. Without a live match (Game opened in the Editor) every slot
// is dealt here with RoleDeck, remembering the previous deal as the previous match, and the local slot is
// GameLayout's Play As. An out player's role is revealed (RoleRevealed): a voted-out player once its jump
// into the ice hole is over, players knocked out at night when morning comes.
// Live match (MatchFlowService, host-authoritative): the host keeps the MatchState and starts the clock (NGO
// server time) once every player has loaded Game; every client runs the same steps from it. Clients send
// their night pick and their vote; the host resolves the night when the role step starts (a short grace for
// late picks) and sends each player only its own view, then each morning the knock-outs, reveals and the
// player's own fish; at the end of the day who was voted out; when a side wins, every real role. A client
// waits for the host at morning (and plays a vote result only once its own day is over), so what it shows
// never runs ahead of the host. A player who leaves is out (Left). The end screen sends everyone back to the
// lobby (host).
// Local preview of the match logic (no live match): a MatchState is kept for the local deal. When the role
// step starts, the local player's pick and random picks for every other slot (bots, biased toward the
// local igloo so its cues show) are resolved with NightResolver and played as the local player sees it
// (NightPlayback); the night's results are logged to the Console. Morning knocks out the night's victims
// (they come out dizzy and faint) and reveals their roles as resolved (hidden by a Cleaner, disguised by a
// Framer); the vote's loser is out too, and the match stops when MatchRules finds a winner (logged; the end
// screen follows). The live host runs the same logic with the players' picks instead of bots. LLM players
// (LlmPlayers) may replace the random bot picks through BotPick and follow the match through the events.
public sealed class MatchTimeline : MonoBehaviour
{
    public enum Step { GetReady, NightFalls, ChooseTarget, UseRole, MorningComes, TalkAndVote, VoteResult }

    [SerializeField, Min(1f)] private float getReadySeconds = 15f;
    [SerializeField, Min(1f)] private float chooseTargetSeconds = 15f;
    [SerializeField, Min(1f)] private float useRoleSeconds = 20f;
    [SerializeField, Min(1f)] private float daySeconds = 120f;
    [SerializeField, Min(0.5f)] private float duskSeconds = 5f;
    [FormerlySerializedAs("pauseSeconds"), SerializeField, Min(0.5f)] private float dawnSeconds = 3f;
    [SerializeField, Min(0.5f)] private float voteResultSeconds = 9f;

    // Hours each segment sweeps (24-hour clock; DayNightCycle: ~19.5 sunset, 21-4.5 night).
    private const float GetReadyFrom = 10f, GetReadyTo = 16f;
    private const float DuskTo = 21f;
    private const float NightTo = 28f; // 4:00 next morning
    private const float DawnTo = 32f;  // 8:00
    private const float DayTo = 40f;   // 16:00
    private const float ResultTo = 41f; // 17:00

    private GameLayout layout;
    private float started;
    // Separate from `started`: a Skip moves `started` back, below zero early in a match (and NGO server time starts
    // near zero).
    private bool running;
    // Live host: when this Game started waiting for every player to load it. A player whose browser does not
    // run the page (a covered or hidden window) never finishes loading, and the match waited for it (NGO's
    // scene timeout is 120 s); after LoadWaitSeconds the clock starts anyway and that player catches up from
    // the shared server time once its page runs again.
    private float loadWaitFrom;
    private const float LoadWaitSeconds = 10f;
    private bool wasNight;
    private float hour;
    // After a day ended by Skip: that round's dusk starts from the hour the day had reached.
    private int skippedDuskRound = -1;
    private float skippedDuskFrom;
    // After a day ended early by a majority: that round's vote result starts from the hour the day had reached.
    private int shortDayRound = -1;
    private float shortDayFrom;
    // A settled vote (GameLayout.DecidedVote) ends the day once it has held this long, without any countdown
    // on screen (user-approved): a last change of mind can still break it.
    private const float DecidedHoldSeconds = 5f;
    private int heldDecision = GameLayout.Undecided;
    private float heldSince;

    public Step CurrentStep { get; private set; } = Step.GetReady;
    // Night/day number, from 1; 0 while getting ready.
    public int Round { get; private set; }
    public float StepSeconds { get; private set; } = 1f;
    public float SecondsLeft { get; private set; } = 1f;
    public bool Running => running;
    // Live: the match clock has not started yet (players still loading Game).
    public bool WaitingForClock => !running && Winner == MatchWinner.None;

    public static bool IsNight(Step step) => step == Step.NightFalls || step == Step.ChooseTarget || step == Step.UseRole;

    public enum RevealKind { VotedOut, Fainted }
    // A slot's role shown to everyone because the player is out.
    public event Action<int, DealtRole, RevealKind> RoleRevealed;
    // Raised when the local player's role is known (or changes); MatchNumber counts restarts.
    public event Action LocalRoleChanged;
    public int MatchNumber { get; private set; }

    // Local preview: LLM players (LlmPlayers). A slot's night pick from an LLM player, or null to use the random
    // bot pick (no answer in time, or LLM players off).
    public Func<int, NightChoice?> BotPick;
    // Local preview: the night was resolved (its picks), the morning came (that night's result, or null), and
    // the day's vote closed (count over each igloo, Skip count, the voted-out slot or -1, its shown role).
    public event Action<NightResult, NightChoice[]> NightResolved;
    public event Action<NightResult> MorningCame;
    public event Action<int[], int, int, RoleReveal?> VoteClosed;

    private DealtRole[] localDeal;
    private bool localDealPending;
    private readonly Dictionary<int, DealtRole> previousByMock = new Dictionary<int, DealtRole>();
    private readonly HashSet<int> revealedSlots = new HashSet<int>();
    private readonly List<int> pendingVoteReveals = new List<int>();
    // Morning: a fainted player's role, shown once its penguin has come out and lies down (user requirement).
    private readonly List<(int Slot, DealtRole Shown, float Since)> pendingFaintReveals =
        new List<(int, DealtRole, float)>();
    // A faint reveal shows anyway after this long (a penguin that never got to lie down).
    private const float FaintRevealMaxWait = 15f;
    private MatchRoleService roleService;

    // Live match (null without one): the host's messages, and what this client still waits to show.
    private MatchFlowService flow;
    private bool LiveHost => flow != null && flow.IsHost;
    private bool LiveClient => flow != null && !flow.IsHost;
    // The clock's time base: NGO server time in a live match (the same on every client), else local time.
    private float Now => flow != null ? (float)flow.Now : Time.time;
    // Host: picks made in the last moment of the choice still count (they travel to the host first).
    private const float ResolveGrace = 0.3f;
    // Client: how long morning waits for the host's results before it goes on without them.
    private const float MorningWait = 6f;
    private int resolvedRound = -1;
    private bool endSent;
    private NightResult pendingView;
    private MatchFlowService.Morning pendingMorning;
    private float morningWaitSince = -1f;
    private (int Round, int Slot, RoleReveal Reveal)? pendingVoteResult;
    private (int Round, int[] Table)? pendingVotes;
    private MatchFlowService.End pendingEnd;
    private NightChoice sentChoice;
    private int sentChoiceRound = -1;
    private int sentVote = MatchFlowService.NoVote;
    private int liveShields = PlayerState.ShieldbearerShields;

    // Local preview of the match logic (no live match).
    private MatchState match;
    private NightResult lastNight;
    private readonly List<int> framedForVote = new List<int>();
    private readonly Dictionary<int, RoleReveal> voteReveals = new Dictionary<int, RoleReveal>();
    private readonly System.Random random = new System.Random();
    public MatchWinner Winner { get; private set; }
    // The local preview's match (real roles, who is out and why), for the end screen; null before dealing.
    public MatchState Match => match;
    // Time.time when the match ended (Winner set), or -1.
    public float EndedAt { get; private set; } = -1f;
    // A voted-out player's role still waits for its jump to end.
    public bool RevealsPending => pendingVoteReveals.Count > 0 || pendingFaintReveals.Count > 0;

    // The local player's fish at home (local preview), as of the last morning; null when not known.
    public int? LocalFish => match != null || flow != null ? shownFish : null;
    private int shownFish = FishRules.StartFish;

    // From the match state (local preview, live host); a live client's fish come with the host's morning.
    private void ShowLocalFish()
    {
        int slot = layout != null ? layout.LocalSlot : -1;
        if (match != null && slot >= 0 && slot < match.Count)
            shownFish = match[slot].Fish;
    }

    private static RoomSessionManager LiveMatch
    {
        get
        {
            var manager = RoomSessionManager.Instance;
            return manager != null && manager.Profiles.IsConnected && manager.Profiles.Roster.IsLocked ? manager : null;
        }
    }

    // The local player's role as it sees it (a Fool sees its believed role); null until known.
    public DealtRole? LocalRole
    {
        get
        {
            if (flow != null)
                return roleService != null ? roleService.LocalRole : null;
            int slot = layout != null ? layout.LocalSlot : -1;
            if (localDeal == null || slot < 0 || slot >= localDeal.Length)
                return null;
            return new DealtRole(localDeal[slot].Seen, localDeal[slot].SeenTraitorForm);
        }
    }

    // The slots LLM players (LlmPlayers) play: a live host's bot seats, else every slot but the local one.
    public bool IsBotSlot(int slot) => flow != null ? flow.IsBotSlot(slot)
        : layout != null && slot >= 0 && slot < layout.Runners.Count && slot != layout.LocalSlot;

    // The live match's services (null in the local preview).
    public MatchFlowService Flow => flow;

    // Without a live match: every slot's real role (checks and previews); null in a live match.
    public IReadOnlyList<DealtRole> LocalDeal => flow == null ? localDeal : null;

    private void Start()
    {
        layout = FindFirstObjectByType<GameLayout>();
        var live = LiveMatch;
        if (live != null && live.Roles != null && live.Flow != null)
        {
            roleService = live.Roles;
            roleService.LocalRoleChanged += OnServiceRoleChanged;
            roleService.RequestRole();
            flow = live.Flow;
            flow.ClockChanged += ApplyClock;
            flow.NightReceived += OnNightReceived;
            flow.MorningReceived += OnMorningReceived;
            flow.VotesReceived += OnVotesReceived;
            flow.VoteResultReceived += OnVoteResultReceived;
            flow.PlayerLeft += OnPlayerLeft;
            flow.EndReceived += OnEndReceived;
            flow.HostVoteRequested += OnHostVote;
            flow.RequestSync();
        }
        Restart();
    }

    private void OnDestroy()
    {
        if (roleService != null)
            roleService.LocalRoleChanged -= OnServiceRoleChanged;
        if (flow == null)
            return;
        flow.ClockChanged -= ApplyClock;
        flow.NightReceived -= OnNightReceived;
        flow.MorningReceived -= OnMorningReceived;
        flow.VotesReceived -= OnVotesReceived;
        flow.VoteResultReceived -= OnVoteResultReceived;
        flow.PlayerLeft -= OnPlayerLeft;
        flow.EndReceived -= OnEndReceived;
        flow.HostVoteRequested -= OnHostVote;
    }

    private void OnServiceRoleChanged() => LocalRoleChanged?.Invoke();

    // --- Live match ---

    // Host: the dealt roles (MatchRoleService) in roster order are the match.
    private void DealLive()
    {
        var players = RoomSessionManager.Instance.Profiles.Roster.Players;
        var roles = new DealtRole[players.Count];
        for (int i = 0; i < roles.Length; i++)
            if (!roleService.TryGetHostRole(players[i].ClientId, out roles[i]))
            {
                Debug.LogError($"[Match] No dealt role for player {i + 1}; the match cannot start.", this);
                return;
            }
        localDeal = roles;
        match = new MatchState(roles);
        ShowLocalFish();
    }

    // The host's clock (also the host's own, through SetClock): when the match started and any Skip shift.
    private void ApplyClock()
    {
        if (flow == null || !flow.Clock.HasValue || Winner != MatchWinner.None)
            return;
        MatchFlowService.ClockState clock = flow.Clock.Value;
        started = (float)clock.Started;
        running = true;
        skippedDuskRound = clock.SkippedRound;
        skippedDuskFrom = clock.SkippedFrom;
        shortDayRound = clock.ShortDayRound;
        shortDayFrom = clock.ShortDayFrom;
    }

    private void OnNightReceived(NightResult view) => pendingView = view;

    private void OnMorningReceived(MatchFlowService.Morning morning) => pendingMorning = morning;

    private void OnVotesReceived(int round, int[] table) => pendingVotes = (round, table);

    private void OnVoteResultReceived(int round, int slot, RoleReveal reveal) => pendingVoteResult = (round, slot, reveal);

    private void OnEndReceived(MatchFlowService.End end) => pendingEnd = end;

    // Host: a player left (it is out); client: the host says so.
    private void OnPlayerLeft(int slot)
    {
        if (layout == null || Winner != MatchWinner.None)
            return;
        if (LiveHost)
        {
            if (match == null || slot < 0 || slot >= match.Count || !match[slot].IsIn)
                return;
            match[slot].Out = OutCause.Left;
            Debug.Log($"[Match] Left: {Name(slot)}.", this);
            flow.SendLeft(slot);
            layout.RemovePlayer(slot);
            CheckWinner();
            SendEndIfOver();
        }
        else
            layout.RemovePlayer(slot);
    }

    // Host: a player's vote, Skip or neither (its own included); applied, then the table goes to everyone.
    private void OnHostVote(int slot, int value)
    {
        if (layout == null || !layout.Voting || layout.IsOut(slot))
            return;
        if (value >= 0 && !layout.CanVote(slot, value))
            return;
        layout.ApplyVote(slot, value);
        var table = new int[layout.Runners.Count];
        for (int i = 0; i < table.Length; i++)
            table[i] = layout.VoteOf(i);
        flow.SendVotes(Round, table);
    }

    // Host: the morning for every other player (its own fish and shields; knock-outs and reveals for all).
    private void SendMorning()
    {
        if (match == null || lastNight == null)
            return;
        int local = layout.LocalSlot;
        for (int slot = 0; slot < match.Count; slot++)
            if (slot != local)
                flow.SendMorning(slot, new MatchFlowService.Morning
                {
                    Round = Round, Fish = match[slot].Fish, ShieldsLeft = match[slot].ShieldsLeft,
                    KnockedOut = lastNight.KnockedOut, Reveals = lastNight.Reveals,
                });
    }

    // Client: the host's morning for this round (or nothing, after waiting MorningWait).
    private bool MorningReady()
    {
        if (pendingMorning != null && pendingMorning.Round == Round)
            return true;
        if (morningWaitSince < 0f)
            morningWaitSince = Time.time;
        return Time.time - morningWaitSince >= MorningWait;
    }

    private void TakeMorning()
    {
        MatchFlowService.Morning morning = pendingMorning;
        pendingMorning = null;
        morningWaitSince = -1f;
        if (morning == null || morning.Round != Round)
            return;
        lastNight = new NightResult
        {
            Night = morning.Round, Players = Array.Empty<NightOutcome>(),
            KnockedOut = morning.KnockedOut, Reveals = morning.Reveals,
        };
        shownFish = morning.Fish;
        liveShields = morning.ShieldsLeft;
    }

    private void SendEndIfOver()
    {
        if (!LiveHost || endSent || Winner == MatchWinner.None || match == null)
            return;
        endSent = true;
        flow.SendEnd(Winner, match);
    }

    // Client: the end, once what came before it (morning, the vote result) has been shown.
    private void ApplyEnd()
    {
        MatchFlowService.End end = pendingEnd;
        pendingEnd = null;
        match = new MatchState(end.Roles);
        for (int i = 0; i < match.Count; i++)
            match[i].Out = end.Out[i];
        Winner = end.Winner;
        running = false;
        EndedAt = Time.time;
        if (layout.ChoosingTarget)
            layout.EndTargetChoice();
        if (layout.Voting)
            layout.EndVote();
        Debug.Log($"[Match] Over: {Winner}.", this);
    }

    // Live: the local pick goes to the host whenever it changes (the latest one counts), and so does the vote.
    private void SendLocalPicks()
    {
        int local = layout.LocalSlot;
        if (local < 0)
            return;
        if (layout.ChoosingTarget)
        {
            NightChoice choice = LocalChoice(local);
            if (sentChoiceRound != Round || choice.Plan != sentChoice.Plan || choice.Target != sentChoice.Target)
            {
                sentChoiceRound = Round;
                sentChoice = choice;
                flow.SendChoice(Round, choice);
            }
        }
        if (layout.Voting)
        {
            int vote = layout.VoteOf(local);
            if (vote != sentVote)
            {
                sentVote = vote;
                flow.SendVote(Round, vote);
            }
        }
    }

    // Client: what arrived from the host, each once its own clock has reached it.
    private void ShowHostResults()
    {
        if (pendingView != null)
        {
            if (CurrentStep == Step.UseRole)
            {
                NightPlayback.Play(layout, pendingView, layout.LocalSlot);
                pendingView = null;
            }
            else if (!IsNight(CurrentStep))
                pendingView = null;
        }
        if (pendingVotes is { } votes && layout.Voting && votes.Round == Round)
        {
            pendingVotes = null;
            int local = layout.LocalSlot;
            for (int i = 0; i < votes.Table.Length && i < layout.Runners.Count; i++)
                if (i != local)
                    layout.ApplyVote(i, votes.Table[i]);
        }
        if (pendingVoteResult is { } result && !layout.Voting
            && (Round > result.Round || Round == result.Round && CurrentStep == Step.VoteResult))
        {
            pendingVoteResult = null;
            if (result.Slot >= 0 && !layout.IsOut(result.Slot))
            {
                voteReveals[result.Slot] = result.Reveal;
                ShowVotedOut(result.Slot);
            }
        }
    }

    // The voted-out penguin jumps into the ice hole (its role shows after the jump); one that cannot (busy)
    // just leaves the ice, its role shown at once.
    private void ShowVotedOut(int slot)
    {
        if (layout.Eliminate(slot))
            pendingVoteReveals.Add(slot);
        else
        {
            layout.RemovePlayer(slot);
            RevealLocally(slot, RevealKind.VotedOut);
        }
    }

    // No live match: deals every slot here, with each mock player's previous role as its memory (seats are
    // shuffled per match, GameLayout.MockPlayerAt). Waits for the layout's penguins (they may be built after
    // this clock starts); false until it could deal.
    private bool DealLocally()
    {
        int count = layout != null ? layout.Runners.Count : 0;
        if (count < RoomSessionManager.MinPlayers || count > RoomSessionManager.MaxPlayers)
            return false;
        var previous = new DealtRole?[count];
        for (int i = 0; i < count; i++)
            if (previousByMock.TryGetValue(layout.MockPlayerAt(i), out DealtRole before))
                previous[i] = before;
        localDeal = RoleDeck.DealMatch(count, previous, new System.Random());
        previousByMock.Clear();
        for (int i = 0; i < count; i++)
            previousByMock[layout.MockPlayerAt(i)] = localDeal[i];
        match = new MatchState(localDeal);
        ShowLocalFish();
        return true;
    }

    [ContextMenu("Restart")]
    public void Restart()
    {
        if (!Application.isPlaying)
            return;
        started = Now;
        running = flow == null;
        loadWaitFrom = Time.realtimeSinceStartup;
        wasNight = false;
        skippedDuskRound = -1;
        shortDayRound = -1;
        heldDecision = GameLayout.Undecided;
        MatchNumber++;
        revealedSlots.Clear();
        pendingVoteReveals.Clear();
        pendingFaintReveals.Clear();
        match = null;
        lastNight = null;
        framedForVote.Clear();
        voteReveals.Clear();
        Winner = MatchWinner.None;
        EndedAt = -1f;
        localDealPending = flow == null;
        resolvedRound = -1;
        endSent = false;
        pendingView = null;
        pendingMorning = null;
        morningWaitSince = -1f;
        pendingVoteResult = null;
        pendingVotes = null;
        pendingEnd = null;
        sentChoiceRound = -1;
        sentVote = MatchFlowService.NoVote;
        shownFish = FishRules.StartFish;
        liveShields = PlayerState.ShieldbearerShields;
        if (LiveHost)
            DealLive();
        // A live clock already known (sent before Game was ready) applies at once.
        ApplyClock();
        if (layout != null && layout.ChoosingTarget)
            layout.EndTargetChoice();
        if (layout != null && layout.Voting)
            layout.EndVote();
        // The match owns the penguins: everyone gathers on their slot around the ice.
        if (layout != null)
            layout.EndRunPreview();
        if (Running)
            Tick();
    }

    private void Update()
    {
        // Live host: the clock starts once every player has loaded Game.
        if (LiveHost && !Running && Winner == MatchWinner.None && match != null && !flow.Clock.HasValue
            && (flow.AllLoaded || Time.realtimeSinceStartup - loadWaitFrom >= LoadWaitSeconds))
            flow.SetClock(new MatchFlowService.ClockState(flow.Now, -1, 0f));
        if (Running)
            Tick();
        else if (Winner != MatchWinner.None && layout != null)
            RevealFinishedJumps();
        // No chat from dusk until the day starts; open again on the end screen.
        if (flow != null)
            flow.ChatClosed = Running && (IsNight(CurrentStep) || CurrentStep == Step.MorningComes);
        // A vote result with nobody out has nothing to show, so it never holds the end back.
        if (LiveClient && pendingEnd != null && layout != null && pendingMorning == null
            && (pendingVoteResult == null || pendingVoteResult.Value.Slot < 0))
            ApplyEnd();
    }

    private void Tick()
    {
        float t = Now - started;
        if (t < getReadySeconds)
        {
            Set(Step.GetReady, 0, getReadySeconds, t);
            hour = Mathf.Lerp(GetReadyFrom, GetReadyTo, t / getReadySeconds);
        }
        else
        {
            t -= getReadySeconds;
            float night = chooseTargetSeconds + useRoleSeconds;
            float cycle = duskSeconds + night + dawnSeconds + daySeconds + voteResultSeconds;
            int round = Mathf.FloorToInt(t / cycle) + 1;
            t = Mathf.Repeat(t, cycle);
            // The first dusk starts from where getting ready ended; later ones from the end of the day.
            float duskFrom = round == skippedDuskRound ? skippedDuskFrom : round == 1 ? GetReadyTo : ResultTo - 24f;
            if (t < duskSeconds)
            {
                Set(Step.NightFalls, round, duskSeconds, t);
                hour = Mathf.Lerp(duskFrom, DuskTo, t / duskSeconds);
            }
            else if ((t -= duskSeconds) < night)
            {
                if (t < chooseTargetSeconds)
                    Set(Step.ChooseTarget, round, chooseTargetSeconds, t);
                else
                    Set(Step.UseRole, round, useRoleSeconds, t - chooseTargetSeconds);
                hour = Mathf.Lerp(DuskTo, NightTo, t / night);
            }
            else if ((t -= night) < dawnSeconds)
            {
                Set(Step.MorningComes, round, dawnSeconds, t);
                hour = Mathf.Lerp(NightTo, DawnTo, t / dawnSeconds);
            }
            else if ((t -= dawnSeconds) < daySeconds)
            {
                Set(Step.TalkAndVote, round, daySeconds, t);
                hour = Mathf.Lerp(DawnTo, DayTo, t / daySeconds);
            }
            else
            {
                t -= daySeconds;
                Set(Step.VoteResult, round, voteResultSeconds, t);
                hour = Mathf.Lerp(round == shortDayRound ? shortDayFrom : DayTo, ResultTo, t / voteResultSeconds);
            }
        }
        if (layout == null)
            return;
        if (localDealPending && DealLocally())
        {
            localDealPending = false;
            LocalRoleChanged?.Invoke();
        }
        int decided = CurrentStep == Step.TalkAndVote && layout.Voting && !LiveClient
            ? layout.DecidedVote : GameLayout.Undecided;
        if (decided != heldDecision)
        {
            heldDecision = decided;
            heldSince = Now;
        }
        if (decided != GameLayout.Undecided && Now - heldSince >= DecidedHoldSeconds)
        {
            heldDecision = GameLayout.Undecided;
            if (decided < 0)
            {
                // More than half skipped: the vote closes in this day's round (nobody out), then the clock
                // jumps past the rest of the day and the vote result, straight into dusk (a live host tells
                // every client). Closed after the jump, the result went out with the next round's number and a
                // client held it (and the end behind it) for a whole day.
                CloseVote();
                skippedDuskRound = Round + 1;
                skippedDuskFrom = hour - 24f;
                started -= SecondsLeft + voteResultSeconds;
            }
            else
            {
                // More than half voted for one player: the clock jumps to the vote result, which closes the
                // vote as the day running out would (the jump plays from the hour the day had reached).
                shortDayRound = Round;
                shortDayFrom = hour;
                started -= SecondsLeft;
            }
            if (LiveHost)
                flow.SetClock(new MatchFlowService.ClockState(started, skippedDuskRound, skippedDuskFrom,
                    shortDayRound, shortDayFrom));
            Tick();
            return;
        }
        layout.TimeOfDay = hour;
        bool isNight = IsNight(CurrentStep);
        // A live client's morning waits for the host's results (who was knocked out must lie down, not run out).
        if (isNight != wasNight && (isNight || !LiveClient || MorningReady()))
        {
            wasNight = isNight;
            if (isNight)
                layout.RunAllIntoIgloos();
            else
            {
                if (LiveHost)
                    SendMorning();
                if (LiveClient)
                    TakeMorning();
                layout.ClearNightMarks();
                MorningCame?.Invoke(lastNight);
                Morning();
                layout.RunAllOutOfIgloos();
                RevealKnockedOut();
                CheckWinner();
                SendEndIfOver();
            }
        }
        bool voting = CurrentStep == Step.TalkAndVote;
        if (voting != layout.Voting)
        {
            if (voting)
            {
                layout.BeginVote();
                sentVote = MatchFlowService.NoVote;
                if (LiveHost)
                    flow.VotingRound = Round;
            }
            else if (LiveClient)
                layout.EndVote();
            else
                CloseVote();
        }
        if (flow != null)
            SendLocalPicks();
        if (LiveClient)
            ShowHostResults();
        // The night is resolved once the role step starts (live: after a short grace for late picks).
        if (!LiveClient && match != null && CurrentStep == Step.UseRole && resolvedRound != Round
            && (flow == null || StepSeconds - SecondsLeft >= ResolveGrace))
        {
            resolvedRound = Round;
            ResolveNight();
        }
        RevealFinishedJumps();
        bool choosing = CurrentStep == Step.ChooseTarget;
        if (choosing != layout.ChoosingTarget)
        {
            if (choosing)
            {
                // A red traitor picks how to act on an igloo; the Shieldbearer picks its own igloo or the hole.
                DealtRole? role = LocalRole;
                int self = layout.LocalSlot;
                bool shieldbearer = role is { Role: MatchRole.Shieldbearer };
                bool shieldsLeft = ShieldsLeft(self) > 0;
                layout.BeginTargetChoice(role is { TraitorForm: true }, shieldbearer, shieldsLeft);
            }
            else
            {
                // The last pick goes to the host before the choice closes (live).
                if (flow != null)
                    SendLocalPicks();
                layout.EndTargetChoice();
            }
        }
    }

    // Host or local preview: the day's vote closes in the current round. Strictly more votes than Skip and
    // than anyone else: voted out, it jumps into the ice hole; otherwise (a tie, Skip level or ahead, or
    // everyone skipped) nobody.
    private void CloseVote()
    {
        int voted = layout.VoteWinner();
        var counts = new int[layout.Runners.Count];
        for (int i = 0; i < counts.Length; i++)
            counts[i] = layout.VoteCount(i);
        int skips = layout.SkipCount;
        layout.EndVote();
        if (LiveHost)
            flow.VotingRound = -1;
        RoleReveal? shown = null;
        if (voted >= 0 && !layout.IsOut(voted))
        {
            VotedOut(voted);
            RoleReveal reveal = voteReveals.TryGetValue(voted, out RoleReveal known)
                ? known : MatchRules.Reveal(match, voted, false, random);
            shown = reveal;
            if (LiveHost)
                flow.SendVoteResult(Round, voted, reveal);
            ShowVotedOut(voted);
        }
        else
        {
            voted = -1;
            if (LiveHost)
                flow.SendVoteResult(Round, -1, default);
        }
        VoteClosed?.Invoke(counts, skips, voted, shown);
        SendEndIfOver();
    }

    // A voted-out player's role shows once its jump into the ice hole is over (the dialog would hide it); a
    // fainted player's once it has walked out of its igloo and lies down.
    private void RevealFinishedJumps()
    {
        for (int i = pendingFaintReveals.Count - 1; i >= 0; i--)
        {
            var (slot, shown, since) = pendingFaintReveals[i];
            PenguinRunner runner = slot < layout.Runners.Count ? layout.Runners[slot] : null;
            if (runner != null && runner.KnockedOut && runner.Current != PenguinRunner.State.Down
                && Time.time - since < FaintRevealMaxWait)
                continue;
            pendingFaintReveals.RemoveAt(i);
            RoleRevealed?.Invoke(slot, shown, RevealKind.Fainted);
        }
        for (int i = pendingVoteReveals.Count - 1; i >= 0; i--)
        {
            int slot = pendingVoteReveals[i];
            PenguinRunner runner = slot < layout.Runners.Count ? layout.Runners[slot] : null;
            if (runner != null && runner.Current != PenguinRunner.State.Inside)
                continue;
            pendingVoteReveals.RemoveAt(i);
            RevealLocally(slot, RevealKind.VotedOut);
        }
    }

    // Morning: players knocked out during the night; with the local match logic, as resolved (a Cleaner's
    // victim shows nothing, a Framer's a traitor role).
    private void RevealKnockedOut()
    {
        if (lastNight != null)
        {
            foreach (RoleReveal reveal in lastNight.Reveals)
                if (!reveal.Hidden && revealedSlots.Add(reveal.Player))
                    pendingFaintReveals.Add((reveal.Player, reveal.Shown, Time.time));
                else
                    revealedSlots.Add(reveal.Player);
            lastNight = null;
            return;
        }
        for (int slot = 0; slot < layout.Runners.Count; slot++)
            if (layout.Runners[slot] != null && layout.Runners[slot].KnockedOut && !layout.Runners[slot].Gone
                && flow == null && localDeal != null && slot < localDeal.Length && revealedSlots.Add(slot))
                pendingFaintReveals.Add((slot, new DealtRole(localDeal[slot].Role, localDeal[slot].TraitorForm), Time.time));
    }

    // A voted-out player's role as the vote showed it (a Framer's traitor role when framed; a live client has it
    // from the host), else the real one where it is known (local preview, live host).
    private void RevealLocally(int slot, RevealKind kind)
    {
        if (slot < 0 || revealedSlots.Contains(slot))
            return;
        DealtRole shown;
        if (voteReveals.TryGetValue(slot, out RoleReveal reveal))
            shown = reveal.Shown;
        else if (localDeal != null && slot < localDeal.Length && !LiveClient)
            shown = new DealtRole(localDeal[slot].Role, localDeal[slot].TraitorForm);
        else
            return;
        revealedSlots.Add(slot);
        RoleRevealed?.Invoke(slot, shown, kind);
    }

    // The role step starts: the local pick and the bots' picks are resolved, then played as the local
    // player sees them.
    private void ResolveNight()
    {
        int local = layout.LocalSlot;
        var choices = new NightChoice[match.Count];
        for (int i = 0; i < choices.Length; i++)
            choices[i] = i == local ? LocalChoice(local)
                : flow != null && !flow.IsBotSlot(i) ? flow.ChoiceOf(i, Round)
                : match[i].IsIn && BotPick?.Invoke(i) is NightChoice pick ? pick
                : BotChoice(i);
        lastNight = NightResolver.Resolve(match, choices, random);
        framedForVote.Clear();
        framedForVote.AddRange(lastNight.Framed);
        // A live host's log would show every role (a browser console too): Editor only.
        if (flow == null || Application.isEditor)
            LogNight(lastNight, choices);
        NightResolved?.Invoke(lastNight, choices);
        // Every player sees only its own view (a live client gets it from here).
        if (flow != null)
            for (int i = 0; i < match.Count; i++)
                if (i != local)
                    flow.SendNight(i, NightPlayback.ViewFor(lastNight, i, random));
        NightPlayback.Play(layout, NightPlayback.ViewFor(lastNight, local, random), local);
    }

    // Shields the local Shieldbearer has left (the match state, or a live client's last morning).
    private int ShieldsLeft(int slot) => match != null && slot >= 0 && slot < match.Count ? match[slot].ShieldsLeft
        : LiveClient ? liveShields : PlayerState.ShieldbearerShields;

    // The local pick: the ice hole fishes, an igloo uses the role (the Shieldbearer shields its own igloo, a red
    // traitor knocks out when it picked that in the igloo's menu), no pick stays home.
    private NightChoice LocalChoice(int local)
    {
        int pick = layout.ChosenTarget;
        if (pick == GameLayout.IceHoleTarget)
            return NightChoice.Fishing;
        if (pick < 0)
            return NightChoice.Home;
        // The role as the player sees it (a live client knows no other; a Fool acts as its believed role and the
        // host resolves it as the Fool).
        DealtRole? seen = match != null && local < match.Count ? match[local].Role : LocalRole;
        if (!seen.HasValue)
            return NightChoice.Home;
        DealtRole role = seen.Value;
        if (role.Role == MatchRole.Shieldbearer)
            return pick == local && ShieldsLeft(local) > 0 ? NightChoice.UseRole(local) : NightChoice.Home;
        return role.TraitorForm && layout.ChosenKnockOut ? NightChoice.KnockOut(pick) : NightChoice.UseRole(pick);
    }

    // A bot's random pick: sometimes home or fishing, otherwise its role (a red traitor knocks out half the
    // time) on a random player still in, every one equally likely.
    private NightChoice BotChoice(int slot)
    {
        if (!match[slot].IsIn)
            return NightChoice.Home;
        double roll = random.NextDouble();
        if (roll < 0.1)
            return NightChoice.Home;
        if (roll < 0.3)
            return NightChoice.Fishing;
        DealtRole role = match[slot].Role;
        if (role.Role == MatchRole.Shieldbearer)
            return match[slot].ShieldsLeft > 0 ? NightChoice.UseRole(slot) : NightChoice.Fishing;
        var targets = new List<int>();
        for (int i = 0; i < match.Count; i++)
            if (i != slot && match[i].IsIn)
                targets.Add(i);
        if (targets.Count == 0)
            return NightChoice.Fishing;
        int target = targets[random.Next(targets.Count)];
        return role.TraitorForm && random.Next(2) == 0 ? NightChoice.KnockOut(target) : NightChoice.UseRole(target);
    }

    // Morning: the night's victims are knocked out for good (they come out dizzy and faint).
    private void Morning()
    {
        ShowLocalFish();
        if (lastNight == null)
            return;
        foreach (int slot in lastNight.KnockedOut)
            layout.KnockOut(slot);
    }

    private void VotedOut(int slot)
    {
        if (match == null || slot >= match.Count || !match[slot].IsIn)
            return;
        match[slot].Out = OutCause.Vote;
        voteReveals[slot] = MatchRules.Reveal(match, slot, framedForVote.Contains(slot), random);
        if (flow == null || Application.isEditor)
            Debug.Log($"[Match] Voted out: {Name(slot)} ({voteReveals[slot]}).", this);
        CheckWinner();
    }

    // The match ends when a side wins: logged, the clock stops, and the end screen (EndScreenController)
    // follows once the last faint or jump and its reveal are over.
    private void CheckWinner()
    {
        if (match == null || Winner != MatchWinner.None)
            return;
        Winner = MatchRules.Winner(match);
        if (Winner == MatchWinner.None)
            return;
        var lines = new System.Text.StringBuilder($"[Match] Over: {Winner}.");
        for (int i = 0; i < match.Count; i++)
            lines.Append($"\n  {Name(i)}: {match[i].Role}, {(match[i].IsIn ? "in" : "out: " + match[i].Out)}"
                + (MatchRules.Wins(match, i, Winner) ? ", wins" : ""));
        if (flow == null || Application.isEditor)
            Debug.Log(lines.ToString(), this);
        running = false;
        EndedAt = Time.time;
    }

    private string Name(int slot)
    {
        string name = layout != null ? layout.SlotName(slot) : null;
        return string.IsNullOrEmpty(name) ? $"Player {slot + 1}" : name;
    }

    // Everything the night decided, for testing without result screens.
    private void LogNight(NightResult night, NightChoice[] choices)
    {
        var text = new System.Text.StringBuilder($"[Match] Night {night.Night}:");
        for (int i = 0; i < night.Players.Length; i++)
        {
            NightOutcome o = night.Players[i];
            if (!o.TookPart)
                continue;
            text.Append($"\n  {Name(i)} ({match[i].Role}): {choices[i]}");
            if (o.Act != NightAct.None)
                text.Append($" {o.Act}{(o.Target >= 0 ? " " + Name(o.Target) : "")}{(o.Fake ? " (fake)" : "")}");
            if (o.Blocked != BlockReason.None)
                text.Append($", blocked: {o.Blocked}");
            if (o.KeptHome)
                text.Append(", kept home");
            if (o.Fishing != FishingResult.None)
                text.Append($", {o.Fishing}");
            text.Append($", ate {o.Meal}, fish {o.FishBefore}->{o.FishAfter}");
            if (o.Act is NightAct.Heal or NightAct.Trap or NightAct.Poison or NightAct.Steal && o.Blocked == BlockReason.None)
                text.Append(o.Success ? ", success" : ", no success");
            if (o.Visitors != null)
                text.Append(", saw: " + (o.Visitors.Length == 0 ? "nobody" : string.Join(", ", System.Array.ConvertAll(o.Visitors, v => $"{Name(v.Visitor)} {v.Seen}"))));
            if (o.Act == NightAct.Track && o.Blocked == BlockReason.None)
                text.Append(", tracked to: " + (o.TrackedTo == NightResult.IceHole ? "ice hole" : o.TrackedTo == NightResult.Nowhere ? "nowhere" : Name(o.TrackedTo)));
            if (o.Roles != null)
                text.Append($", roles: {o.Roles[0]} / {o.Roles[1]}");
            if (o.Healed)
                text.Append(", healed");
            if (o.KnockedOut != OutCause.None)
                text.Append($", KNOCKED OUT ({o.KnockedOut})");
        }
        foreach (RoleReveal reveal in night.Reveals)
            text.Append($"\n  Morning reveal: {Name(reveal.Player)}: {reveal}");
        Debug.Log(text.ToString(), this);
    }

    private void Set(Step step, int round, float seconds, float elapsed)
    {
        CurrentStep = step;
        Round = round;
        StepSeconds = seconds;
        SecondsLeft = Mathf.Max(0f, seconds - elapsed);
    }
}

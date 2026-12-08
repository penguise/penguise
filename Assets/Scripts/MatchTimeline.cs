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
// into the ice hole is over, players knocked out at night when morning comes. In a live match reveals come
// from the host only (the vote and knock-outs are not networked yet).
// Local preview of the match logic (no live match): a MatchState is kept for the local deal. When the role
// step starts, the local player's pick and random picks for every other slot (bots, biased toward the
// local igloo so its cues show) are resolved with NightResolver and played as the local player sees it
// (NightPlayback); the night's results are logged to the Console. Morning knocks out the night's victims
// (they come out dizzy and faint) and reveals their roles as resolved (hidden by a Cleaner, disguised by a
// Framer); the vote's loser is out too, and the match stops when MatchRules finds a winner (logged; no end
// screen yet). In a live match none of this runs yet (StartNightAction, as before). LLM players (LlmPlayers,
// llm-players.md) may replace the random bot picks through BotPick and follow the match through the events.
public sealed class MatchTimeline : MonoBehaviour
{
    public enum Step { GetReady, NightFalls, ChooseTarget, UseRole, MorningComes, TalkAndVote, VoteResult }

    [SerializeField, Min(1f)] private float getReadySeconds = 15f;
    [SerializeField, Min(1f)] private float chooseTargetSeconds = 15f;
    [SerializeField, Min(1f)] private float useRoleSeconds = 20f;
    [SerializeField, Min(1f)] private float daySeconds = 180f;
    [SerializeField, Min(0.5f)] private float duskSeconds = 5f;
    [FormerlySerializedAs("pauseSeconds"), SerializeField, Min(0.5f)] private float dawnSeconds = 3f;
    [SerializeField, Min(0.5f)] private float voteResultSeconds = 9f;
    // Preview: how often a bot picks the local player's igloo when it uses its role (0-1).
    [SerializeField, Range(0f, 1f)] private float botsTargetLocal = 0.5f;

    // Hours each segment sweeps (24-hour clock; DayNightCycle: ~19.5 sunset, 21-4.5 night).
    private const float GetReadyFrom = 10f, GetReadyTo = 16f;
    private const float DuskTo = 21f;
    private const float NightTo = 28f; // 4:00 next morning
    private const float DawnTo = 32f;  // 8:00
    private const float DayTo = 40f;   // 16:00
    private const float ResultTo = 41f; // 17:00

    private GameLayout layout;
    private float started = -1f;
    private bool wasNight;
    private float hour;
    // After a day ended by Skip: that round's dusk starts from the hour the day had reached.
    private int skippedDuskRound = -1;
    private float skippedDuskFrom;

    public Step CurrentStep { get; private set; } = Step.GetReady;
    // Night/day number, from 1; 0 while getting ready.
    public int Round { get; private set; }
    public float StepSeconds { get; private set; } = 1f;
    public float SecondsLeft { get; private set; } = 1f;
    public bool Running => started >= 0f;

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
    private readonly HashSet<int> revealedSlots = new HashSet<int>();
    private readonly List<int> pendingVoteReveals = new List<int>();
    // Morning: a fainted player's role, shown once its penguin has come out and lies down (user requirement).
    private readonly List<(int Slot, DealtRole Shown, float Since)> pendingFaintReveals =
        new List<(int, DealtRole, float)>();
    // A faint reveal shows anyway after this long (a penguin that never got to lie down).
    private const float FaintRevealMaxWait = 15f;
    private MatchRoleService roleService;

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
    public int? LocalFish => match != null ? shownFish : null;
    private int shownFish = FishRules.StartFish;

    private void ShowLocalFish()
    {
        int slot = layout != null ? layout.LocalSlot : -1;
        shownFish = match != null && slot >= 0 && slot < match.Count ? match[slot].Fish : FishRules.StartFish;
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
            if (LiveMatch != null)
                return roleService != null ? roleService.LocalRole : null;
            int slot = layout != null ? layout.LocalSlot : -1;
            if (localDeal == null || slot < 0 || slot >= localDeal.Length)
                return null;
            return new DealtRole(localDeal[slot].Seen, localDeal[slot].SeenTraitorForm);
        }
    }

    // Without a live match: every slot's real role (checks and previews); null in a live match.
    public IReadOnlyList<DealtRole> LocalDeal => LiveMatch == null ? localDeal : null;

    private void Start()
    {
        layout = FindFirstObjectByType<GameLayout>();
        var live = LiveMatch;
        if (live != null && live.Roles != null)
        {
            roleService = live.Roles;
            roleService.LocalRoleChanged += OnServiceRoleChanged;
            roleService.Revealed += OnServiceRevealed;
            roleService.RequestRole();
        }
        Restart();
    }

    private void OnDestroy()
    {
        if (roleService == null)
            return;
        roleService.LocalRoleChanged -= OnServiceRoleChanged;
        roleService.Revealed -= OnServiceRevealed;
    }

    private void OnServiceRoleChanged() => LocalRoleChanged?.Invoke();

    private void OnServiceRevealed(ulong clientId, DealtRole role)
    {
        var players = LiveMatch?.Profiles.Roster.Players;
        if (players == null)
            return;
        for (int slot = 0; slot < players.Count; slot++)
            if (players[slot].ClientId == clientId && revealedSlots.Add(slot))
            {
                bool gone = layout != null && slot < layout.Runners.Count && layout.Runners[slot] != null
                    && layout.Runners[slot].Gone;
                RoleRevealed?.Invoke(slot, role, gone ? RevealKind.VotedOut : RevealKind.Fainted);
            }
    }

    // No live match: deals every slot here, with the previous deal as each slot's previous match. Waits for
    // the layout's penguins (they may be built after this clock starts); false until it could deal.
    private bool DealLocally()
    {
        int count = layout != null ? layout.Runners.Count : 0;
        if (count < RoomSessionManager.MinPlayers || count > RoomSessionManager.MaxPlayers)
            return false;
        var previous = new DealtRole?[count];
        for (int i = 0; localDeal != null && i < count && i < localDeal.Length; i++)
            previous[i] = localDeal[i];
        localDeal = RoleDeck.DealMatch(count, previous, new System.Random());
        // Test only: the role picked in GameLayout's Test Role replaces the local slot's dealt one.
        dealtTestRole = layout.TestRole;
        int self = layout.LocalSlot;
        DealtRole? test = TestRole(dealtTestRole);
        if (test.HasValue && self >= 0 && self < count)
            localDeal[self] = test.Value;
        match = new MatchState(localDeal);
        ShowLocalFish();
        return true;
    }

    private GameLayout.TestRoleChoice dealtTestRole;

    // GameLayout's Test Role as a dealt role (a Fool draws the role it believes); null for Random.
    private DealtRole? TestRole(GameLayout.TestRoleChoice choice)
    {
        if (choice == GameLayout.TestRoleChoice.Random)
            return null;
        string name = choice.ToString();
        bool traitor = name.StartsWith("Traitor");
        var role = (MatchRole)Enum.Parse(typeof(MatchRole), traitor ? name.Substring("Traitor".Length) : name);
        if (role != MatchRole.Fool)
            return new DealtRole(role, traitor);
        DealtRole belief = RoleDeck.FoolBeliefs[random.Next(RoleDeck.FoolBeliefs.Length)];
        return new DealtRole(MatchRole.Fool, false, belief.Role, belief.TraitorForm);
    }

    // A live match's own clip until the live night is resolved: the local role's (a knock-out when a red
    // traitor picked that), the Tracker trail to the next igloo as a preview.
    private GameLayout.NightAction LiveClip()
    {
        DealtRole? role = LocalRole;
        if (!role.HasValue)
            return GameLayout.NightAction.KnockOut;
        NightPlan plan = layout.ChosenKnockOut ? NightPlan.KnockOut : NightPlan.Role;
        return NightPlayback.Clip(NightResolver.ActOf(role.Value, plan), GameLayout.TrackNextIgloo);
    }

    [ContextMenu("Restart")]
    public void Restart()
    {
        if (!Application.isPlaying)
            return;
        started = Time.time;
        wasNight = false;
        skippedDuskRound = -1;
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
        localDealPending = LiveMatch == null;
        if (layout != null && layout.ChoosingTarget)
            layout.EndTargetChoice();
        if (layout != null && layout.Voting)
            layout.EndVote();
        // The match owns the penguins: everyone gathers on their slot around the ice.
        if (layout != null)
            layout.EndRunPreview();
        Tick();
    }

    private void Update()
    {
        if (Running)
            Tick();
        else if (Winner != MatchWinner.None && layout != null)
            RevealFinishedJumps();
    }

    private void Tick()
    {
        float t = Time.time - started;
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
                hour = Mathf.Lerp(DayTo, ResultTo, t / voteResultSeconds);
            }
        }
        if (layout == null)
            return;
        // Test Role changed in the Inspector: a new match with it.
        if (match != null && LiveMatch == null && layout.TestRole != dealtTestRole)
        {
            layout.Rebuild();
            Restart();
            return;
        }
        if (localDealPending && DealLocally())
        {
            localDealPending = false;
            LocalRoleChanged?.Invoke();
        }
        if (CurrentStep == Step.TalkAndVote && layout.Voting && layout.EveryoneSkipped)
        {
            // Everyone skipped: jump past the rest of the day and the vote result, straight into dusk.
            skippedDuskRound = Round + 1;
            skippedDuskFrom = hour - 24f;
            started -= SecondsLeft + voteResultSeconds;
            Tick();
            return;
        }
        layout.TimeOfDay = hour;
        bool isNight = IsNight(CurrentStep);
        if (isNight != wasNight)
        {
            wasNight = isNight;
            if (isNight)
                layout.RunAllIntoIgloos();
            else
            {
                layout.ClearNightMarks();
                MorningCame?.Invoke(lastNight);
                Morning();
                layout.RunAllOutOfIgloos();
                RevealKnockedOut();
                CheckWinner();
            }
        }
        bool voting = CurrentStep == Step.TalkAndVote;
        if (voting != layout.Voting)
        {
            if (voting)
                layout.BeginVote();
            else
            {
                // Strictly more votes than Skip and than anyone else: voted out, it jumps into the ice hole;
                // otherwise (a tie, Skip level or ahead, or everyone skipped) nobody.
                int voted = layout.VoteWinner();
                var counts = new int[layout.Runners.Count];
                for (int i = 0; i < counts.Length; i++)
                    counts[i] = layout.VoteCount(i);
                int skips = layout.SkipCount;
                layout.EndVote();
                RoleReveal? shown = null;
                if (voted >= 0 && layout.Eliminate(voted))
                {
                    pendingVoteReveals.Add(voted);
                    VotedOut(voted);
                    if (voteReveals.TryGetValue(voted, out RoleReveal reveal))
                        shown = reveal;
                }
                else
                    voted = -1;
                VoteClosed?.Invoke(counts, skips, voted, shown);
            }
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
                bool shieldsLeft = match == null || self < 0 || self >= match.Count || match[self].ShieldsLeft > 0;
                layout.BeginTargetChoice(role is { TraitorForm: true }, shieldbearer, shieldsLeft);
            }
            else
            {
                layout.EndTargetChoice();
                if (CurrentStep == Step.UseRole)
                {
                    if (match != null && LiveMatch == null)
                        ResolveNight();
                    else
                        layout.StartNightAction(LiveClip());
                }
            }
        }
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
                && LiveMatch == null && localDeal != null && slot < localDeal.Length && revealedSlots.Add(slot))
                pendingFaintReveals.Add((slot, new DealtRole(localDeal[slot].Role, localDeal[slot].TraitorForm), Time.time));
    }

    // Without a live match the role is known here (a voted-out player's as the vote showed it, a Framer's
    // traitor role when framed); a live match waits for the host's reveal.
    private void RevealLocally(int slot, RevealKind kind)
    {
        if (LiveMatch != null || localDeal == null || slot < 0 || slot >= localDeal.Length || !revealedSlots.Add(slot))
            return;
        DealtRole real = localDeal[slot];
        DealtRole shown = voteReveals.TryGetValue(slot, out RoleReveal reveal) ? reveal.Shown
            : new DealtRole(real.Role, real.TraitorForm);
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
                : match[i].IsIn && BotPick?.Invoke(i) is NightChoice pick ? pick : BotChoice(i, local);
        lastNight = NightResolver.Resolve(match, choices, random);
        framedForVote.Clear();
        framedForVote.AddRange(lastNight.Framed);
        LogNight(lastNight, choices);
        NightResolved?.Invoke(lastNight, choices);
        NightPlayback.Play(layout, lastNight, local);
    }

    // The local pick: the ice hole fishes, an igloo uses the role (the Shieldbearer shields its own igloo, a red
    // traitor knocks out when it picked that in the igloo's menu), no pick stays home.
    private NightChoice LocalChoice(int local)
    {
        int pick = layout.ChosenTarget;
        if (pick == GameLayout.IceHoleTarget)
            return NightChoice.Fishing;
        if (pick < 0)
            return NightChoice.Home;
        DealtRole role = match[local].Role;
        if (role.Role == MatchRole.Shieldbearer)
            return pick == local && match[local].ShieldsLeft > 0 ? NightChoice.UseRole(local) : NightChoice.Home;
        return role.TraitorForm && layout.ChosenKnockOut ? NightChoice.KnockOut(pick) : NightChoice.UseRole(pick);
    }

    // A bot's random pick: sometimes home or fishing, otherwise its role (a red traitor knocks out half the
    // time) on a random player, often the local one.
    private NightChoice BotChoice(int slot, int local)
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
        int target = targets.Contains(local) && random.NextDouble() < botsTargetLocal
            ? local : targets[random.Next(targets.Count)];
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
        Debug.Log(lines.ToString(), this);
        started = -1f;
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

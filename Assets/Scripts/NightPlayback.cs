// Plays a resolved night (NightResolver) as the local player sees it: everyone acts at the same time, and
// each player sees only its own penguin, what comes to its own igloo, and (as the Lookout) who came to the
// watched igloo.
// - Own action: as resolved. Knocked out first or kept home: it stays in. Slipped: the TrapSlip clip. Stopped
//   by a shield: it runs to the door, startles and runs home. Fishing: the catch or the miss.
// - Visitors to the own igloo: nameless black shapes; each appears beside the ice hole and vanishes there
//   again, so where it came from stays hidden. What they did shows only when it touches the owner
//   (user-approved): a knock-out, heal, poison or theft cue, a Watchman keeping it home, a bounce off its own
//   shield. Roles used outside without touching it (Trapper, Detective, Tracker, Lookout, Cleaner, Framer)
//   and slips on a peel at its door are only someone who came to the door and left (user requirement: the
//   owner never learns its door was trapped). A knock-out on a player who went out on its own action first
//   (only the Hunter, Watchman and Trapper act before a red traitor's blow) is an ambush: the shape goes in
//   while the owner is away and the cue plays once the owner is back.
// - Trapper: anyone who slips on its peel, as a black shape, once the peel lies there (user requirement).
//   A Fool's fake success shows one made-up shape.
// - Lookout: everyone who came to the watched igloo, in their colors, going in and out with no cue; a slip
//   on a peel, a Watchman and a bounce off the shield are shown as they are.
public static class NightPlayback
{
    // `result` is the local player's view (ViewFor); a full result plays the same.
    public static void Play(GameLayout layout, NightResult result, int local)
    {
        if (layout == null || result == null || local < 0 || local >= result.Players.Length)
            return;
        NightOutcome me = result.Players[local];
        bool away = PlayOwn(layout, me, local);
        PlayVisitors(layout, result, local, away);
        if (me.Act == NightAct.Trap && me.Blocked == BlockReason.None)
            PlayCaught(layout, result, me, local);
        if (me.Act == NightAct.Look && me.Blocked == BlockReason.None && me.Visitors != null)
            foreach (Sighting sighting in me.Visitors)
                PlaySighting(layout, sighting, me.Target);
    }

    // What one player may know of a resolved night (a live match sends only this to its client): its own
    // outcome, without what it must not learn yet (a Fool's Fake, who hit it, its meal and fish: those come in
    // the morning), the visits to its own igloo, and, as a Trapper, who slipped on its peel. A Fool Trapper's
    // made-up catch becomes one visit of a random other player, so the client never sees "Fake". Every other
    // player's outcome is left empty. Play takes the view like a full result.
    public static NightResult ViewFor(NightResult result, int local, System.Random random)
    {
        var view = new NightResult { Night = result.Night, Players = new NightOutcome[result.Players.Length] };
        if (local < 0 || local >= result.Players.Length)
            return view;
        NightOutcome me = result.Players[local];
        if (me.TookPart)
        {
            NightOutcome own = me;
            own.Fake = false;
            own.Meal = Meal.None;
            own.FishBefore = own.FishAfter = 0;
            own.Hits = KnockCause.None;
            own.Down = false;
            own.LastHit = OutCause.None;
            own.Healed = false;
            own.KnockedOut = OutCause.None;
            view.Players[local] = own;
        }
        foreach (NightVisit visit in result.Visits)
            if (visit.Target == local && visit.Visitor != local)
                view.Visits.Add(Copy(visit));
        if (me.TookPart && me.Act == NightAct.Trap && me.Blocked == BlockReason.None && me.Target != local)
        {
            if (!me.Fake)
            {
                foreach (NightVisit visit in result.Visits)
                    if (visit.Target == me.Target && visit.Blocked == BlockReason.Trapped && visit.Visitor != local)
                        view.Visits.Add(Copy(visit));
            }
            else if (me.Success)
            {
                var others = new System.Collections.Generic.List<int>();
                for (int i = 0; i < result.Players.Length; i++)
                    if (i != local && i != me.Target && result.Players[i].TookPart)
                        others.Add(i);
                if (others.Count > 0)
                    view.Visits.Add(new NightVisit
                    {
                        Visitor = others[random.Next(others.Count)], Target = me.Target, Act = NightAct.None,
                        Blocked = BlockReason.Trapped,
                    });
            }
        }
        return view;
    }

    // A visit as a player may see it (never a Fool's Fake).
    private static NightVisit Copy(NightVisit visit) => new NightVisit
    {
        Visitor = visit.Visitor, Target = visit.Target, Act = visit.Act, Blocked = visit.Blocked,
    };

    // The local penguin's own night; true if it went out.
    private static bool PlayOwn(GameLayout layout, NightOutcome me, int local)
    {
        if (!me.TookPart)
            return false;
        if (me.Fishing != FishingResult.None)
            return layout.GoFishing(local, me.Fishing == FishingResult.Caught);
        if (me.Act == NightAct.None || me.Blocked is BlockReason.KnockedOut or BlockReason.KeptHome)
            return false;
        if (me.Act == NightAct.Shield)
        {
            layout.PlayNightClip(local, local, GameLayout.NightAction.Shield);
            return false;
        }
        if (me.Blocked == BlockReason.Trapped)
            return layout.PlayNightClip(local, me.Target, GameLayout.NightAction.TrapSlip);
        if (me.Blocked == BlockReason.Shield)
            return layout.BounceOffShield(local, me.Target);
        bool went = layout.PlayNightClip(local, me.Target, Clip(me.Act, me.TrackedTo), me.TrackedTo);
        if (went && me.Act == NightAct.Detect && me.Roles is { Length: 2 } roles)
            ShowDetectiveWhenDone(layout, local, me.Target, roles);
        return went;
    }

    // The Detective's two roles show beside the checked igloo once its clip there is over (user requirement).
    private static void ShowDetectiveWhenDone(GameLayout layout, int local, int target, DealtRole[] roles)
    {
        PenguinRunner runner = layout.Runners[local];
        bool acted = false;
        layout.When(() =>
        {
            if (runner == null)
                return true;
            if (runner.Current == PenguinRunner.State.Acting)
                acted = true;
            return acted && runner.Current != PenguinRunner.State.Acting;
        }, () =>
        {
            layout.ShowDetectiveResult(target, roles);
            return true;
        }, DetectiveWait);
    }

    // How long the Detective's result waits for its clip to end (the whole role step).
    private const float DetectiveWait = 20f;

    // Several visitors to the own igloo (user-approved): in random order, each from its own spot on the
    // hole's rim, setting off VisitorGap apart; an igloo cue inside waits for the one before to end.
    private static void PlayVisitors(GameLayout layout, NightResult result, int local, bool localAway)
    {
        var visits = new System.Collections.Generic.List<NightVisit>();
        foreach (NightVisit visit in result.Visits)
            if (visit.Target == local)
                visits.Add(visit);
        for (int i = visits.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            (visits[i], visits[j]) = (visits[j], visits[i]);
        }
        int cues = 0;
        for (int k = 0; k < visits.Count; k++)
        {
            NightVisit visit = visits[k];
            float delay = k * VisitorGap;
            if (CueInside(visit, localAway))
                delay = UnityEngine.Mathf.Max(delay, cues++ * (GameLayout.VisitSeconds + GameLayout.CueGap));
            int spot = k, spots = visits.Count;
            if (delay <= 0f)
                PlayVisitor(layout, visit, local, localAway, spot, spots);
            else
                layout.After(delay, () => PlayVisitor(layout, visit, local, localAway, spot, spots));
        }
    }

    // Seconds between two visitors setting off for the same igloo.
    private const float VisitorGap = 0.8f;

    // A visit whose cue plays inside the igloo while the visitor stays (an ambush waits on its own).
    private static bool CueInside(NightVisit visit, bool localAway) =>
        visit.Blocked == BlockReason.None
        && (visit.Act is NightAct.Heal or NightAct.Poison or NightAct.Steal
            || visit.Act is NightAct.HunterBlow or NightAct.Blow && !localAway);

    private static bool PlayVisitor(GameLayout layout, NightVisit visit, int local, bool localAway, int spot, int spots)
    {
        int who = visit.Visitor;
        return layout.AsSilhouette(who, () =>
        {
            if (visit.Blocked == BlockReason.Trapped || !TouchesOwner(visit.Act))
                return layout.ComeToDoor(who, local);
            if (visit.Blocked == BlockReason.Shield)
                return layout.BounceOffShield(who, local);
            if (visit.Act is NightAct.HunterBlow or NightAct.Blow && localAway)
                return layout.Ambush(who, local);
            return layout.PlayNightClip(who, local, Clip(visit.Act, GameLayout.TrackNextIgloo), trail: false);
        }, spot, spots);
    }

    // Roles whose cue the visited owner sees: they act on it (or on its fish).
    private static bool TouchesOwner(NightAct act) =>
        act is NightAct.HunterBlow or NightAct.Blow or NightAct.Heal or NightAct.Poison or NightAct.Steal
            or NightAct.Watch;

    // The local Trapper sees whoever slips on its peel (a black shape from the ice hole), once it lies there.
    // A Fool's made-up catch is already one such visit in its view (ViewFor).
    private static void PlayCaught(GameLayout layout, NightResult result, NightOutcome me, int local)
    {
        int igloo = me.Target;
        var caught = new System.Collections.Generic.List<int>();
        foreach (NightVisit visit in result.Visits)
            if (visit.Target == igloo && visit.Blocked == BlockReason.Trapped && visit.Visitor != local)
                caught.Add(visit.Visitor);
        // One slip after another (each clip slips on the same peel), each from its own spot on the rim.
        for (int k = 0; k < caught.Count; k++)
        {
            int who = caught[k], spot = k, spots = caught.Count;
            float wait = k * SlipGap;
            layout.When(() => layout.TrapPeelLaid(igloo), () =>
            {
                layout.After(wait, () => layout.AsSilhouette(who,
                    () => layout.PlayNightClip(who, igloo, GameLayout.NightAction.TrapSlip), spot, spots));
                return true;
            }, PeelWait);
        }
    }

    // Seconds between two slips on the same peel.
    private const float SlipGap = 2.5f;

    // How long a slip waits for the Trapper's peel to lie at the door.
    private const float PeelWait = 15f;

    private static void PlaySighting(GameLayout layout, Sighting sighting, int igloo)
    {
        switch (sighting.Seen)
        {
            case SightingKind.Slipped:
                layout.PlayNightClip(sighting.Visitor, igloo, GameLayout.NightAction.TrapSlip);
                break;
            case SightingKind.Watchman:
                layout.PlayNightClip(sighting.Visitor, igloo, GameLayout.NightAction.Watchman);
                break;
            case SightingKind.Shielded:
                layout.BounceOffShield(sighting.Visitor, igloo);
                break;
            default:
                layout.VisitQuietly(sighting.Visitor, igloo);
                break;
        }
    }

    // The clip of a role use. Tracker: TrackerLost when the watched player went nowhere.
    public static GameLayout.NightAction Clip(NightAct act, int trackedTo) => act switch
    {
        NightAct.HunterBlow or NightAct.Blow => GameLayout.NightAction.KnockOut,
        NightAct.Heal => GameLayout.NightAction.Heal,
        NightAct.Steal => GameLayout.NightAction.Steal,
        NightAct.Poison => GameLayout.NightAction.Poison,
        NightAct.Watch => GameLayout.NightAction.Watchman,
        NightAct.Trap => GameLayout.NightAction.Trapper,
        NightAct.Detect => GameLayout.NightAction.Detective,
        NightAct.Look => GameLayout.NightAction.Lookout,
        NightAct.Track => trackedTo == NightResult.Nowhere ? GameLayout.NightAction.TrackerLost : GameLayout.NightAction.Tracker,
        NightAct.Clean => GameLayout.NightAction.Cleaner,
        NightAct.Frame => GameLayout.NightAction.Framer,
        _ => GameLayout.NightAction.Shield,
    };
}

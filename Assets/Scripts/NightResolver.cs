using System;
using System.Collections.Generic;

// What a player does at night: exactly one thing (AGENTS.md, Night). Home is no pick: the player stays in
// and, like every night, eats a fish from home. KnockOut is a red traitor's (or the Hunter's) blow.
public enum NightPlan : byte { Home, Fish, Role, KnockOut }

public readonly struct NightChoice
{
    public readonly NightPlan Plan;
    // The picked player for Role and KnockOut (the Shieldbearer picks itself); -1 otherwise.
    public readonly int Target;

    private NightChoice(NightPlan plan, int target)
    {
        Plan = plan;
        Target = target;
    }

    public static readonly NightChoice Home = new(NightPlan.Home, -1);
    public static readonly NightChoice Fishing = new(NightPlan.Fish, -1);
    public static NightChoice UseRole(int target) => new(NightPlan.Role, target);
    public static NightChoice KnockOut(int target) => new(NightPlan.KnockOut, target);

    public override string ToString() => Plan is NightPlan.Role or NightPlan.KnockOut ? $"{Plan} -> {Target}" : Plan.ToString();
}

// What a role use does. A Fool's act is the one of the role it believes it has.
public enum NightAct : byte { None, Shield, HunterBlow, Blow, Watch, Trap, Poison, Steal, Heal, Clean, Frame, Detect, Track, Look }

public enum FishingResult : byte { None, Caught, Missed }

// What a player ate: the fresh catch at the hole, a fish from home (clean or poisoned; a Thief's from its
// stock with the stolen fish), or nothing.
public enum Meal : byte { None, Fresh, Home, PoisonedHome, Hungry }

// Why a role use had no effect: the Shieldbearer's shield, kept home by a Watchman, slipped on a Trapper's
// peel, or knocked out by a blow before its step.
public enum BlockReason : byte { None, Shield, KeptHome, Trapped, KnockedOut }

[Flags]
public enum KnockCause : byte { None = 0, Blow = 1, Poison = 2, Hunger = 4 }

// One player's night, for the host to turn into what each player sees.
public struct NightOutcome
{
    public bool TookPart;           // in at the start of the night
    public NightPlan Plan;          // as resolved (an invalid choice is Home)
    public NightAct Act;
    public int Target;              // the role use's target, -1 without one
    public bool Fake;               // a Fool's act: it plays out but has no effect
    public BlockReason Blocked;
    public bool KeptHome;           // a Watchman kept this player home (the player sees it)
    public bool Shielded;           // a Shieldbearer that shielded its igloo this night
    public FishingResult Fishing;
    public Meal Meal;
    public int FishBefore, FishAfter;
    public KnockCause Hits;         // what hit the player this night, before healing
    public bool Down;               // lying knocked out right now (a blow or a poisoned meal), until a Doctor
                                    // heals it; more blows on a player already down change nothing
    public OutCause LastHit;        // what knocked it down (Blow or Poison)
    public bool Healed;             // knocked out this night and back on its feet thanks to a Doctor
    public OutCause KnockedOut;     // None, or why the player went out this night

    // Results. Success: Doctor healed, Trapper caught a visitor, Poisoner poisoned a fish, Thief stole one
    // (a Fool's is random).
    public bool Success;
    public Sighting[] Visitors;     // Lookout: who came to the watched igloo (player order) and how it looked
    public int TrackedTo;           // Tracker: an igloo, NightResult.IceHole or NightResult.Nowhere
    public DealtRole[] Roles;       // Detective: two roles in random order, one of them real
}

// How the Lookout sees a visitor: whatever it does, it goes in, waits a little and comes out, without
// any cue (an action done outside the igloo looks the same); a slip on a peel, a Watchman holding the
// owner and a bounce off the Shieldbearer's shield are seen as they are.
public enum SightingKind : byte { Entered, Slipped, Watchman, Shielded }

public struct Sighting
{
    public int Visitor;
    public SightingKind Seen;

    public override string ToString() => $"{Visitor} {Seen}";
}

// A visit to an igloo that left home: its cue plays there (the owner sees the cue, never who came).
public struct NightVisit
{
    public int Visitor, Target;
    public NightAct Act;
    public bool Fake;
    public BlockReason Blocked;     // None, Shield or Trapped (it reached the door)
}

public sealed class NightResult
{
    public const int Nowhere = -1, IceHole = -2;

    public int Night;
    public NightOutcome[] Players;
    // Players knocked out this night (after healing), in player order, and how each one's role is shown.
    public List<int> KnockedOut = new();
    public List<RoleReveal> Reveals = new();
    // Shieldbearers whose igloo nobody could enter this night, in player order.
    public List<int> Shielded = new();
    // Players framed this night; a frame also holds if they lose the next vote.
    public List<int> Framed = new();
    public List<NightVisit> Visits = new();
}

// Resolves one night on the host (AGENTS.md, Night, resolution order). Visits happen at the same time;
// the steps only decide how results are computed:
//  0 Shieldbearer shield, 1 Hunter, 2 Watchman and Trapper, 3 red traitors' blows, 4 Poisoner then Thief,
//  5 fishing, 6 eating, 7 Doctor, 8 info roles, 9 Cleaner and Framer reveals.
// Whoever acts first wins: a player knocked out by a blow (steps 1 and 3) is out and does nothing more
// that night (no later step, no fishing, no eating) unless a Doctor heals it (then it eats, as everyone
// still in does every night; one Doctor is enough, and a heal is spent once); strikers of the same step
// go in random order. Poison and hunger come at eating, after every action was done.
public static class NightResolver
{
    // Whether `player` may make `choice` this night: a player still in; a role use or blow targets another
    // player still in, except the Shieldbearer, who shields its own igloo and needs a shield left; KnockOut only
    // for red roles (traitor forms and the Hunter). The host checks choices with this; Resolve treats one
    // that fails it as Home.
    public static bool IsValid(MatchState state, int player, NightChoice choice)
    {
        if (player < 0 || player >= state.Count || !state[player].IsIn)
            return false;
        if (choice.Plan is NightPlan.Home or NightPlan.Fish)
            return true;
        DealtRole role = state[player].Role;
        if (choice.Plan == NightPlan.KnockOut && !role.TraitorForm && role.Role != MatchRole.Hunter)
            return false;
        if (choice.Plan == NightPlan.Role && role.Role == MatchRole.Shieldbearer)
            return choice.Target == player && state[player].ShieldsLeft > 0;
        return choice.Target >= 0 && choice.Target < state.Count && choice.Target != player
            && state[choice.Target].IsIn;
    }

    public static NightAct ActOf(DealtRole role, NightPlan plan)
    {
        if (plan == NightPlan.KnockOut)
            return role.Role == MatchRole.Hunter ? NightAct.HunterBlow : NightAct.Blow;
        if (plan != NightPlan.Role)
            return NightAct.None;
        return (role.Role == MatchRole.Fool ? role.Seen : role.Role) switch
        {
            MatchRole.Shieldbearer => NightAct.Shield,
            MatchRole.Hunter => NightAct.HunterBlow,
            MatchRole.Watchman => NightAct.Watch,
            MatchRole.Trapper => NightAct.Trap,
            MatchRole.Poisoner => NightAct.Poison,
            MatchRole.Thief => NightAct.Steal,
            MatchRole.Doctor => NightAct.Heal,
            MatchRole.Cleaner => NightAct.Clean,
            MatchRole.Framer => NightAct.Frame,
            MatchRole.Detective => NightAct.Detect,
            MatchRole.Tracker => NightAct.Track,
            MatchRole.Lookout => NightAct.Look,
            _ => NightAct.None,
        };
    }

    private static bool Visits(NightAct act) => act != NightAct.None && act != NightAct.Shield;

    // catches(player) decides a fisher's catch; null rolls FishRules.CatchChance on `random`.
    public static NightResult Resolve(MatchState state, IReadOnlyList<NightChoice> choices, Random random,
        Func<int, bool> catches = null)
    {
        if (choices == null || choices.Count != state.Count)
            throw new ArgumentException("One choice per player.", nameof(choices));
        int n = state.Count;
        var result = new NightResult { Night = state.Night + 1, Players = new NightOutcome[n] };
        var o = result.Players;
        var down = new bool[n];         // knocked out by a blow: no later step for this player
        for (int i = 0; i < n; i++)
        {
            o[i].FishBefore = o[i].FishAfter = state[i].Fish;
            o[i].Target = -1;
            o[i].TrackedTo = NightResult.Nowhere;
            if (!state[i].IsIn)
                continue;
            o[i].TookPart = true;
            NightChoice choice = IsValid(state, i, choices[i]) ? choices[i] : NightChoice.Home;
            o[i].Plan = choice.Plan;
            o[i].Act = ActOf(state[i].Role, choice.Plan);
            if (o[i].Act != NightAct.None)
            {
                o[i].Target = choice.Target;
                o[i].Fake = state[i].Role.Role == MatchRole.Fool;
            }
        }
        bool Ready(int i, NightAct act) => o[i].Act == act && o[i].Blocked == BlockReason.None && !down[i];
        void Poisoned(int i)
        {
            o[i].Hits |= KnockCause.Poison;
            o[i].Down = true;
            o[i].LastHit = OutCause.Poison;
        }
        // One random fish from home: a poisoned one knocks out, none at all is hunger.
        void Eat(int i)
        {
            bool? poisoned = state[i].EatRandom(random);
            o[i].Meal = poisoned == null ? Meal.Hungry : poisoned.Value ? Meal.PoisonedHome : Meal.Home;
            if (poisoned == null)
                o[i].Hits |= KnockCause.Hunger;
            else if (poisoned.Value)
                Poisoned(i);
        }

        // 0. Shieldbearer shield: a use spent (and a fish eaten from home, as every role use); nobody gets into
        // its igloo this night, whatever their role. The Lookout, watching from behind the dome, still sees.
        var shielded = new bool[n];
        for (int i = 0; i < n; i++)
            if (o[i].Act == NightAct.Shield)
            {
                state[i].ShieldsLeft--;
                shielded[i] = o[i].Shielded = true;
                result.Shielded.Add(i);
            }
        for (int i = 0; i < n; i++)
            if (Visits(o[i].Act) && o[i].Act != NightAct.Look && shielded[o[i].Target])
                o[i].Blocked = BlockReason.Shield;

        // A blow step: whoever acts first wins. Strikers of the same step go in random order, and one
        // knocked out before its turn does nothing. A knocked-out player is out: it loses every later step
        // of the night, fishes and eats nothing, unless a Doctor heals it.
        void Strike(NightAct act, int step)
        {
            var strikers = new List<int>();
            for (int i = 0; i < n; i++)
                if (Ready(i, act))
                    strikers.Add(i);
            Shuffle(strikers, random);
            foreach (int i in strikers)
            {
                if (down[i])
                    continue;
                int t = o[i].Target;
                o[t].Hits |= KnockCause.Blow;
                if (!o[t].Down)
                {
                    o[t].Down = true;
                    o[t].LastHit = OutCause.Blow;
                }
                down[t] = true;
                if (o[t].Act != NightAct.None && o[t].Blocked == BlockReason.None && ActStep(o[t].Act) >= step)
                    o[t].Blocked = BlockReason.KnockedOut;
            }
        }

        // 1. Hunter: acts first; whoever it knocks out does nothing this night.
        Strike(NightAct.HunterBlow, 1);

        // 2. Watchman and Trapper (equal rank). A Watchman keeps its target home (not the Hunter); a held
        // Trapper sets no peel; a Watchman coming to a trapped igloo slips. Where they decide each other in
        // a loop, a random one of them goes first.
        ResolveWatchAndTrap(state, o, down, random);

        // A peel catches anyone who comes to the igloo's door but the Hunter (Watchmen and Trappers slipped,
        // or not, in ResolveWatchAndTrap). The Lookout watches from behind the dome, never at the door.
        var trapped = new bool[n];
        for (int i = 0; i < n; i++)
            if (Ready(i, NightAct.Trap) && !o[i].Fake)
                trapped[o[i].Target] = true;
        for (int i = 0; i < n; i++)
        {
            if (!Visits(o[i].Act) || o[i].Act is NightAct.HunterBlow or NightAct.Look || down[i] || !trapped[o[i].Target])
                continue;
            if (o[i].Act is NightAct.Watch or NightAct.Trap)
            {
                if (o[i].Blocked != BlockReason.Trapped)
                    continue;
            }
            else if (o[i].Blocked != BlockReason.None)
                continue;
            o[i].Blocked = BlockReason.Trapped;
            for (int t = 0; t < n; t++)
                if (t != i && Ready(t, NightAct.Trap) && !o[t].Fake && o[t].Target == o[i].Target)
                    o[t].Success = true;
        }
        for (int i = 0; i < n; i++)
            if (Ready(i, NightAct.Trap) && o[i].Fake)
                o[i].Success = random.Next(2) == 0;

        // 3. Red traitors' blows (those not knocked out, kept home or trapped).
        Strike(NightAct.Blow, 3);

        // 4. Poisoner, then Thief (thieves in random order). The Thief takes a random fish (perhaps the
        // poisoned one) and eats a random fish of its stock with it; with nothing to take it eats at 6.
        for (int i = 0; i < n; i++)
            if (Ready(i, NightAct.Poison) && state[o[i].Target].PoisonOne())
                o[i].Success = true;
        var thieves = new List<int>();
        for (int i = 0; i < n; i++)
            if (Ready(i, NightAct.Steal))
                thieves.Add(i);
        Shuffle(thieves, random);
        foreach (int i in thieves)
        {
            bool? stolenPoisoned = state[o[i].Target].EatRandom(random);
            if (stolenPoisoned == null)
                continue;
            o[i].Success = true;
            PlayerState thief = state[i];
            int stock = thief.Fish + 1, poisoned = thief.PoisonedFish + (stolenPoisoned.Value ? 1 : 0);
            bool ate = random.Next(stock) < poisoned;
            thief.SetPoisoned(poisoned - (ate ? 1 : 0));
            o[i].Meal = ate ? Meal.PoisonedHome : Meal.Home;
            if (ate)
                Poisoned(i);
        }

        // 5. Fishing: not for a player kept home or knocked out. A catch eats the fresh fish at the hole and
        // brings one home (up to MaxFish).
        for (int i = 0; i < n; i++)
        {
            if (!o[i].TookPart || o[i].Plan != NightPlan.Fish || o[i].KeptHome || down[i])
                continue;
            bool caught = catches?.Invoke(i) ?? random.NextDouble() < FishRules.CatchChance;
            o[i].Fishing = caught ? FishingResult.Caught : FishingResult.Missed;
            if (caught)
            {
                o[i].Meal = Meal.Fresh;
                state[i].AddFish();
            }
        }

        // 6. Eating: everyone still standing who has not eaten (fresh catch, Thief) eats one random fish
        // from home, role used or not; a poisoned one knocks out, none at all is hunger. A player knocked out
        // by a blow eats nothing.
        for (int i = 0; i < n; i++)
            if (o[i].TookPart && o[i].Meal == Meal.None && !down[i])
                Eat(i);

        // 7. Doctor: one Doctor puts a knocked-out player back on its feet (however many blows it took);
        // never hunger. A player back on its feet after a blow eats now, like everyone still in; if that meal
        // is poisoned it is down again, and only another Doctor can heal it.
        var healers = new List<int>();
        for (int i = 0; i < n; i++)
            if (Ready(i, NightAct.Heal))
                healers.Add(i);
        Shuffle(healers, random);
        var healedBy = new bool[n];
        foreach (int i in healers)
        {
            if (o[i].Fake)
            {
                o[i].Success = random.Next(2) == 0;
                continue;
            }
            int t = o[i].Target;
            if (!o[t].Down || (o[t].Hits & KnockCause.Hunger) != 0)
                continue;
            o[t].Down = false;
            healedBy[i] = true;
            if (o[t].Meal == Meal.None)
                Eat(t);
        }
        for (int i = 0; i < n; i++)
        {
            bool starved = (o[i].Hits & KnockCause.Hunger) != 0;
            o[i].Healed = o[i].Hits != KnockCause.None && !o[i].Down && !starved;
            if (!starved && !o[i].Down)
                continue;
            state[i].Out = o[i].KnockedOut = starved ? OutCause.Hunger : o[i].LastHit;
            result.KnockedOut.Add(i);
        }
        // A Doctor succeeds when its heal put its target back on its feet for good.
        for (int i = 0; i < n; i++)
            if (healedBy[i])
                o[i].Success = o[o[i].Target].Healed;

        // Where each player went (Lookout, Tracker, cues): its target igloo if it left home (reaching the
        // door is enough), the ice hole if it fished, else nowhere.
        var went = new int[n];
        for (int i = 0; i < n; i++)
        {
            went[i] = NightResult.Nowhere;
            if (Visits(o[i].Act) && !o[i].KeptHome
                && o[i].Blocked is BlockReason.None or BlockReason.Shield or BlockReason.Trapped)
            {
                went[i] = o[i].Target;
                result.Visits.Add(new NightVisit
                    { Visitor = i, Target = o[i].Target, Act = o[i].Act, Fake = o[i].Fake, Blocked = o[i].Blocked });
            }
            else if (o[i].Fishing != FishingResult.None)
                went[i] = NightResult.IceHole;
        }

        // 8. Info roles, over the whole night. A Fool gets Feign's fake results.
        for (int i = 0; i < n; i++)
        {
            if (o[i].Act is not (NightAct.Look or NightAct.Track or NightAct.Detect) || !Ready(i, o[i].Act))
                continue;
            int target = o[i].Target;
            switch (o[i].Act)
            {
                case NightAct.Look:
                    var seen = new List<Sighting>();
                    if (o[i].Fake)
                    {
                        var others = new List<int>();
                        for (int j = 0; j < n; j++)
                            if (j != i && j != target)
                                others.Add(j);
                        Shuffle(others, random);
                        int count = random.Next(Math.Min(5, others.Count) + 1);
                        var picked = others.GetRange(0, count);
                        picked.Sort();
                        foreach (int j in picked)
                            seen.Add(new Sighting { Visitor = j, Seen = SightingKind.Entered });
                    }
                    else
                        for (int j = 0; j < n; j++)
                            if (j != i && went[j] == target)
                                seen.Add(new Sighting { Visitor = j, Seen = SeenAs(o[j]) });
                    o[i].Visitors = seen.ToArray();
                    break;
                case NightAct.Track:
                    if (o[i].Fake)
                    {
                        int pick = random.Next(n + 1);
                        o[i].TrackedTo = pick == n ? NightResult.IceHole : pick == target || pick == i ? NightResult.Nowhere : pick;
                    }
                    else
                        o[i].TrackedTo = went[target];
                    break;
                case NightAct.Detect:
                    DealtRole real = state[target].Role;
                    DealtRole first = o[i].Fake ? RandomRole(random, default, false)
                        : real.Role == MatchRole.Fool ? new DealtRole(real.Seen, real.SeenTraitorForm) : real;
                    DealtRole second = RandomRole(random, first, true);
                    o[i].Roles = random.Next(2) == 0 ? new[] { first, second } : new[] { second, first };
                    break;
            }
        }

        // 9. Morning reveals: a Cleaner at the igloo hides the role, a Framer shows a traitor role.
        var cleaned = new bool[n];
        var framed = new bool[n];
        for (int i = 0; i < n; i++)
        {
            if (Ready(i, NightAct.Clean))
                cleaned[o[i].Target] = true;
            if (Ready(i, NightAct.Frame))
                framed[o[i].Target] = true;
        }
        for (int i = 0; i < n; i++)
            if (framed[i])
                result.Framed.Add(i);
        foreach (int k in result.KnockedOut)
            result.Reveals.Add(cleaned[k] ? RoleReveal.HiddenRole(k) : MatchRules.Reveal(state, k, framed[k], random));

        // Morning: poison lasts the night only.
        foreach (var player in state.Players)
            player.ClearPoison();
        for (int i = 0; i < n; i++)
            o[i].FishAfter = state[i].Fish;
        state.Night = result.Night;
        return result;
    }

    private static SightingKind SeenAs(in NightOutcome visitor) => visitor.Blocked switch
    {
        BlockReason.Trapped => SightingKind.Slipped,
        BlockReason.Shield => SightingKind.Shielded,
        _ => visitor.Act == NightAct.Watch ? SightingKind.Watchman : SightingKind.Entered,
    };

    // The resolution step an act belongs to; a blow at an earlier step stops it.
    private static int ActStep(NightAct act) => act switch
    {
        NightAct.Shield => 0,
        NightAct.HunterBlow => 1,
        NightAct.Watch or NightAct.Trap => 2,
        NightAct.Blow => 3,
        NightAct.Poison or NightAct.Steal => 4,
        NightAct.Heal => 7,
        NightAct.Detect or NightAct.Track or NightAct.Look => 8,
        _ => 9,
    };

    // Step 2. Each Watchman and Trapper still able to act is decided: it acts unless a Watchman that acts
    // holds it or another Trapper that acts trapped the igloo it comes to. Settled from what is already
    // decided; a loop is broken by letting a random one act.
    // A Fool's Watchman or Trapper takes part (it can be held or slip) but holds nobody and sets no peel.
    private static void ResolveWatchAndTrap(MatchState state, NightOutcome[] o, bool[] down, Random random)
    {
        int n = o.Length;
        var nodes = new List<int>();
        for (int i = 0; i < n; i++)
            if (o[i].Act is NightAct.Watch or NightAct.Trap && o[i].Blocked == BlockReason.None && !down[i])
                nodes.Add(i);
        // 0 undecided, 1 acts, 2 stopped
        var status = new int[n];
        while (true)
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (int i in nodes)
                {
                    if (status[i] != 0)
                        continue;
                    bool stopped = false, open = false;
                    foreach (int w in nodes)
                        if (o[w].Act == NightAct.Watch && !o[w].Fake && o[w].Target == i)
                        {
                            stopped |= status[w] == 1;
                            open |= status[w] == 0;
                        }
                    foreach (int t in nodes)
                        if (t != i && o[t].Act == NightAct.Trap && !o[t].Fake && o[t].Target == o[i].Target)
                        {
                            stopped |= status[t] == 1;
                            open |= status[t] == 0;
                        }
                    if (stopped || !open)
                    {
                        status[i] = stopped ? 2 : 1;
                        changed = true;
                    }
                }
            }
            var undecided = nodes.FindAll(i => status[i] == 0);
            if (undecided.Count == 0)
                break;
            status[undecided[random.Next(undecided.Count)]] = 1;
        }

        foreach (int i in nodes)
        {
            if (status[i] != 2)
                continue;
            bool held = false;
            foreach (int w in nodes)
                held |= o[w].Act == NightAct.Watch && !o[w].Fake && status[w] == 1 && o[w].Target == i;
            o[i].Blocked = held ? BlockReason.KeptHome : BlockReason.Trapped;
        }
        // Everyone else a Watchman that acts holds stays home: no role use, no fishing. Not the Hunter.
        foreach (int w in nodes)
        {
            if (o[w].Act != NightAct.Watch || o[w].Fake || status[w] != 1)
                continue;
            int t = o[w].Target;
            if (state[t].Role.Role == MatchRole.Hunter)
                continue;
            o[t].KeptHome = true;
            if (o[t].Act != NightAct.None && o[t].Act != NightAct.Watch && o[t].Act != NightAct.Trap
                && o[t].Blocked == BlockReason.None && !down[t])
                o[t].Blocked = BlockReason.KeptHome;
        }
    }

    private static readonly List<DealtRole> AllRoles = BuildAllRoles();

    private static List<DealtRole> BuildAllRoles()
    {
        var roles = new List<DealtRole>();
        foreach (var pool in new[] { RoleDeck.Red, RoleDeck.Blue, RoleDeck.Green })
            foreach (var role in pool)
                if (!roles.Exists(r => r.Role == role.Role && r.TraitorForm == role.TraitorForm))
                    roles.Add(new DealtRole(role.Role, role.TraitorForm));
        return roles;
    }

    // A random role (each role and form equally likely), other than `except` when `exclude` is set.
    private static DealtRole RandomRole(Random random, DealtRole except, bool exclude)
    {
        while (true)
        {
            DealtRole role = AllRoles[random.Next(AllRoles.Count)];
            if (!exclude || role.Role != except.Role || role.TraitorForm != except.TraitorForm)
                return role;
        }
    }

    private static void Shuffle(List<int> list, Random random)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}

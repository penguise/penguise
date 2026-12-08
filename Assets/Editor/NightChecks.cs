using System;

// Night resolution checks (Editor): match start state, fishing and eating, hunger, poisoned fish at home,
// poison clearing at morning, out players left alone, the catch odds, every role and their interactions
// (RoleNights), the day vote and win conditions (VoteAndWin), and what each player is sent of a night in a live
// match (Views: NightPlayback.ViewFor and the MatchFlowService encoding).
public static class NightChecks
{
    public static string Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition)
                throw new InvalidOperationException(message);
        }

        var random = new Random(4321);

        // Start: everyone in with 3 fish; only a Shieldbearer has shields.
        var roles = new[]
        {
            new DealtRole(MatchRole.Detective, false), new DealtRole(MatchRole.Shieldbearer, false),
            new DealtRole(MatchRole.Lookout, false), new DealtRole(MatchRole.Tracker, false),
        };
        var state = new MatchState(roles);
        Check(state.PlayersIn == 4 && state.Night == 0, "Everyone starts in, before the first night");
        foreach (var player in state.Players)
            Check(player.Fish == FishRules.StartFish && player.PoisonedFish == 0, "Everyone starts with 3 clean fish");
        Check(state[1].ShieldsLeft == 3 && state[0].ShieldsLeft == 0, "Only the Shieldbearer has 3 shields");

        // One night of each plan, from 3 fish.
        var result = NightResolver.Resolve(state,
            new[] { NightChoice.UseRole(1), NightChoice.Home, NightChoice.Fishing, NightChoice.Fishing },
            random, p => p == 2);
        Check(result.Night == 1 && state.Night == 1, "The first night is night 1");
        Check(state[0].Fish == 2 && result.Players[0].Meal == Meal.Home, "A role night eats a fish from home");
        Check(state[1].Fish == 2 && result.Players[1].Meal == Meal.Home, "Staying home eats a fish from home");
        Check(state[2].Fish == 3 && result.Players[2].Fishing == FishingResult.Caught
            && result.Players[2].Meal == Meal.Fresh, "A catch with 3 at home eats fresh and stays at 3");
        Check(state[3].Fish == 2 && result.Players[3].Fishing == FishingResult.Missed
            && result.Players[3].Meal == Meal.Home, "A miss eats from home");
        Check(result.KnockedOut.Count == 0 && state.PlayersIn == 4, "Nobody goes hungry with fish at home");
        Check(result.Players[0].FishBefore == 3 && result.Players[0].FishAfter == 2, "Outcomes report fish before and after");

        // A catch brings one home; the count always moves by exactly 1 below the cap.
        state = Fresh(roles, 1, 1, 1, 1);
        NightResolver.Resolve(state, Same(4, NightChoice.Fishing), random, p => p < 2);
        Check(state[0].Fish == 2 && state[1].Fish == 2, "A catch at 1 makes 2");
        Check(state[2].Fish == 0 && state[3].Fish == 0 && state.PlayersIn == 4, "A miss at 1 makes 0, still in");

        // Hunger: no fish at home and nothing caught.
        state = Fresh(roles, 0, 0, 0, 0);
        result = NightResolver.Resolve(state,
            new[] { NightChoice.UseRole(1), NightChoice.Home, NightChoice.Fishing, NightChoice.Fishing },
            random, p => p == 2);
        Check(state[0].Out == OutCause.Hunger && result.Players[0].Meal == Meal.Hungry, "A role night with no fish faints from hunger");
        Check(state[1].Out == OutCause.Hunger, "Staying home with no fish faints from hunger");
        Check(state[2].IsIn && state[2].Fish == 1, "A catch with no fish at home eats fresh and brings one home");
        Check(state[3].Out == OutCause.Hunger && result.Players[3].KnockedOut == OutCause.Hunger, "A miss with no fish faints from hunger");
        Check(string.Join(",", result.KnockedOut) == "0,1,3", "Knock-outs are listed in player order");

        // Out players take no part: no fishing, no eating, no change.
        result = NightResolver.Resolve(state, Same(4, NightChoice.Fishing), random, p => true);
        Check(!result.Players[0].TookPart && state[0].Fish == 0 && state[0].Out == OutCause.Hunger
            && result.Players[0].Fishing == FishingResult.None, "An out player does nothing at night");
        Check(result.KnockedOut.Count == 0 && state[2].Fish == 2, "Players still in go on");

        // Poisoned fish at home: eaten from home it knocks out; a fisher eats fresh and is safe.
        state = Fresh(roles, 1, 1, 1, 1);
        foreach (var player in state.Players)
            Check(player.PoisonOne() && !player.PoisonOne(), "One fish can be poisoned, no clean one is left");
        result = NightResolver.Resolve(state,
            new[] { NightChoice.UseRole(2), NightChoice.Home, NightChoice.Fishing, NightChoice.Fishing },
            random, p => p == 2);
        Check(state[0].Out == OutCause.Poison && result.Players[0].Meal == Meal.PoisonedHome, "Eating the poisoned fish knocks out");
        Check(state[1].Out == OutCause.Poison, "Staying home eats the poisoned fish too");
        Check(state[2].IsIn && state[2].Fish == 2 && state[2].PoisonedFish == 0,
            "A fisher eats fresh; the poison is gone by morning");
        Check(state[3].Out == OutCause.Poison, "A missed fisher eats the poisoned fish from home");

        // A random fish from home: 1 poisoned of 3 is eaten about a third of the time.
        int poisonedMeals = 0;
        const int Meals = 30000;
        for (int i = 0; i < Meals; i++)
        {
            state = Fresh(roles, 3, 3, 3, 3);
            state[0].PoisonOne();
            NightResolver.Resolve(state, Same(4, NightChoice.Home), random);
            if (state[0].Out == OutCause.Poison)
            {
                poisonedMeals++;
                Check(state[0].Fish == 2, "The poisoned fish was the one eaten");
            }
            else
                Check(state[0].IsIn && state[0].Fish == 2 && state[0].PoisonedFish == 0, "A clean meal; the poison wears off");
        }
        Check(Math.Abs(poisonedMeals / (double)Meals - 1.0 / 3) < 0.015, $"Random meal: poisoned {poisonedMeals}/{Meals}");

        // The catch odds.
        int caught = 0, fished = 0;
        for (int i = 0; i < 10000; i++)
        {
            state = Fresh(roles, 2, 2, 2, 2);
            result = NightResolver.Resolve(state, Same(4, NightChoice.Fishing), random);
            foreach (var outcome in result.Players)
            {
                fished++;
                if (outcome.Fishing == FishingResult.Caught)
                    caught++;
                Check(outcome.FishAfter - outcome.FishBefore == (outcome.Fishing == FishingResult.Caught ? 1 : -1),
                    "Below the cap a fishing night moves the count by exactly 1");
            }
        }
        Check(Math.Abs(caught / (double)fished - FishRules.CatchChance) < 0.01, $"Catch rate {caught}/{fished}");

        // Never fishing: 3 fish last three nights, the fourth faints from hunger.
        state = new MatchState(roles);
        for (int night = 1; night <= 4; night++)
        {
            result = NightResolver.Resolve(state, Same(4, NightChoice.Home), random);
            Check(state.Night == night, "Nights count up");
            Check((night < 4) == (state.PlayersIn == 4), $"Night {night}: {state.PlayersIn} in");
        }
        Check(state.PlayersIn == 0 && result.KnockedOut.Count == 4, "Everyone who never fishes is out on night 4");

        // Shieldbearer shield (player 1): a role use on its own igloo, 3 uses, eats from home; anyone who picks
        // its igloo that night does not get in; fishing and staying home keep the shields.
        state = new MatchState(roles);
        result = NightResolver.Resolve(state,
            new[] { NightChoice.UseRole(1), NightChoice.UseRole(1), NightChoice.UseRole(1), NightChoice.UseRole(2) },
            random);
        Check(result.Players[1].Shielded && string.Join(",", result.Shielded) == "1" && state[1].ShieldsLeft == 2,
            "A shield spends one use");
        Check(state[1].Fish == 2 && result.Players[1].Meal == Meal.Home, "A shielding Shieldbearer eats from home");
        Check(result.Players[0].Blocked == BlockReason.Shield && result.Players[2].Blocked == BlockReason.None
            && string.Join(",", result.Players[2].Visitors) == "0 Shielded",
            "Nobody gets into a shielded igloo; the Lookout still watches it");
        Check(result.Players[3].Blocked == BlockReason.None, "Other igloos are open");
        Check(state[0].Fish == 2 && state[2].Fish == 2, "A blocked role use still eats from home");
        result = NightResolver.Resolve(state,
            new[] { NightChoice.UseRole(1), NightChoice.Fishing, NightChoice.Home, NightChoice.Home }, random, p => true);
        Check(!result.Players[1].Shielded && state[1].ShieldsLeft == 2 && result.Players[0].Blocked == BlockReason.None,
            "No shield on a night the Shieldbearer fishes");
        state[1].Fish = 3;
        for (int night = 0; night < 2; night++)
            NightResolver.Resolve(state, Same(4, NightChoice.Fishing), random, p => true);
        for (int use = 0; use < 2; use++)
        {
            result = NightResolver.Resolve(state,
                new[] { NightChoice.Fishing, NightChoice.UseRole(1), NightChoice.Fishing, NightChoice.Fishing }, random, p => true);
            Check(result.Players[1].Shielded, "Shields 2 and 3 work");
        }
        Check(state[1].ShieldsLeft == 0 && !NightResolver.IsValid(state, 1, NightChoice.UseRole(1)), "No fourth shield");
        result = NightResolver.Resolve(state,
            new[] { NightChoice.UseRole(1), NightChoice.UseRole(1), NightChoice.Fishing, NightChoice.Fishing }, random, p => true);
        Check(!result.Players[1].Shielded && result.Players[1].Plan == NightPlan.Home
            && result.Players[0].Blocked == BlockReason.None, "A shield with none left counts as staying home");

        // Choices: a role use picks another player still in; the Shieldbearer only its own igloo.
        state = new MatchState(roles);
        Check(NightResolver.IsValid(state, 0, NightChoice.UseRole(2)) && !NightResolver.IsValid(state, 0, NightChoice.UseRole(0))
            && !NightResolver.IsValid(state, 0, NightChoice.UseRole(4)) && !NightResolver.IsValid(state, 0, NightChoice.UseRole(-1)),
            "A role use picks another player");
        Check(!NightResolver.IsValid(state, 1, NightChoice.UseRole(0)), "The Shieldbearer shields only its own igloo");
        state[2].Out = OutCause.Hunger;
        Check(!NightResolver.IsValid(state, 0, NightChoice.UseRole(2)) && !NightResolver.IsValid(state, 2, NightChoice.Fishing),
            "Out players cannot be picked and do nothing");
        result = NightResolver.Resolve(state,
            new[] { NightChoice.UseRole(2), NightChoice.Home, NightChoice.Home, NightChoice.Home }, random);
        Check(result.Players[0].Plan == NightPlan.Home && state[0].Fish == 2, "An invalid pick counts as staying home");

        RoleNights(Check);
        VoteAndWin(Check);
        Views(Check);

        bool threw = false;
        try { NightResolver.Resolve(new MatchState(roles), Same(3, NightChoice.Home), random); }
        catch (ArgumentException) { threw = true; }
        Check(threw, "One choice per player");

        return $"Night checks passed ({checks} checks).";
    }

    private static DealtRole R(MatchRole role, bool traitor = false) => new DealtRole(role, traitor);
    private static DealtRole FoolAs(MatchRole seen) => new DealtRole(MatchRole.Fool, false, seen, false);
    private static NightChoice U(int target) => NightChoice.UseRole(target);
    private static NightChoice K(int target) => NightChoice.KnockOut(target);
    private static readonly NightChoice H = NightChoice.Home, F = NightChoice.Fishing;

    private static MatchState Match(params DealtRole[] roles) => new MatchState(roles);

    // Fishers always catch, so only the roles decide.
    private static NightResult Night(MatchState state, Random random, params NightChoice[] choices) =>
        NightResolver.Resolve(state, choices, random, p => true);

    private static string Out(NightResult result) => string.Join(",", result.KnockedOut);

    private static void RoleNights(Action<bool, string> Check)
    {
        var random = new Random(777);
        const MatchRole Hunter = MatchRole.Hunter, Det = MatchRole.Detective, Look = MatchRole.Lookout,
            Track = MatchRole.Tracker, Watch = MatchRole.Watchman, Trap = MatchRole.Trapper, Doc = MatchRole.Doctor;

        // 1. Hunter.
        var s = Match(R(Hunter), R(Det), R(Look), R(Track));
        var r = Night(s, random, U(1), U(2), H, F);
        Check(s[1].Out == OutCause.Blow && Out(r) == "1" && r.Players[1].Hits == KnockCause.Blow, "The Hunter knocks out its target");
        Check(r.Players[1].Blocked == BlockReason.KnockedOut && r.Players[1].Roles == null, "The Hunter's target loses its night");
        Check(s[1].Fish == 3 && r.Players[1].Meal == Meal.None, "A knocked-out player is out: it eats nothing");
        Check(r.Reveals.Count == 1 && !r.Reveals[0].Hidden && !r.Reveals[0].Framed && r.Reveals[0].Shown.Role == Det,
            "A knock-out shows the real role");
        Check(r.Players[0].Act == NightAct.HunterBlow && NightResolver.IsValid(s, 0, K(2)), "The Hunter's role is the blow");
        Check(!NightResolver.IsValid(s, 2, K(3)) && !NightResolver.IsValid(s, 0, K(1)), "Only red roles knock out players still in");
        s = Match(R(Hunter), R(Det), R(Look), R(Track));
        r = Night(s, random, U(3), H, H, F);
        Check(s[3].Out == OutCause.Blow && r.Players[3].Fishing == FishingResult.None && s[3].Fish == 3,
            "A fisher is knocked out too and neither fishes nor eats");
        int firstHunter = 0;
        for (int run = 0; run < 200; run++)
        {
            s = Match(R(Hunter), R(Hunter), R(Det), R(Look));
            r = Night(s, random, U(1), U(0), H, H);
            Check(r.KnockedOut.Count == 1 && r.Players[r.KnockedOut[0]].Blocked == BlockReason.KnockedOut,
                "Two Hunters on each other: the first one knocks out the other, who does nothing");
            if (Out(r) == "1")
                firstHunter++;
        }
        Check(firstHunter > 60 && firstHunter < 140, $"Which Hunter goes first is random ({firstHunter})");
        s = Match(R(Hunter), R(Watch, true), R(Det), R(Look));
        r = Night(s, random, U(1), K(0), H, H);
        Check(Out(r) == "1" && r.Players[1].Blocked == BlockReason.KnockedOut, "The Hunter goes first: the traitor it knocks out cannot act");
        s = Match(R(Hunter), R(Watch), R(Trap), R(Det));
        r = Night(s, random, U(3), U(0), U(3), U(1));
        Check(s[3].Out == OutCause.Blow && !r.Players[0].KeptHome && r.Players[0].Blocked == BlockReason.None
            && !r.Players[2].Success, "A Watchman and a peel cannot stop the Hunter");
        s = Match(R(Hunter), R(MatchRole.Shieldbearer), R(Det), R(Look));
        r = Night(s, random, U(1), U(1), H, U(1));
        Check(s[1].IsIn && r.Players[0].Blocked == BlockReason.Shield, "The shield stops the Hunter");
        Check(r.Players[3].Blocked == BlockReason.None && string.Join(",", r.Players[3].Visitors) == "0 Shielded",
            "The shield does not stop the Lookout, who sees the bounce");
        s = Match(R(Det), R(MatchRole.Shieldbearer), R(Doc), R(Look));
        r = Night(s, random, U(1), U(1), U(1), H);
        Check(r.Players[0].Blocked == BlockReason.Shield && r.Players[2].Blocked == BlockReason.Shield,
            "The shield stops everyone else too");
        Check(r.Visits.Exists(v => v.Visitor == 0 && v.Target == 1 && v.Blocked == BlockReason.Shield),
            "A shielded visit reaches the door (its cue)");

        // 2. Watchman.
        s = Match(R(Watch), R(Det), R(Look), R(Track));
        r = Night(s, random, U(1), U(3), U(3), U(1));
        Check(r.Players[1].KeptHome && r.Players[1].Blocked == BlockReason.KeptHome && r.Players[1].Roles == null,
            "A Watchman keeps its target home");
        Check(r.Players[2].Visitors.Length == 0 && r.Players[3].TrackedTo == NightResult.Nowhere,
            "A player kept home went nowhere");
        Check(!r.Visits.Exists(v => v.Visitor == 1) && r.Visits.Exists(v => v.Visitor == 0 && v.Target == 1),
            "The Watchman's visit is a cue, the held player's is not");
        s = Match(R(Watch), R(Det), R(Look), R(Track));
        r = Night(s, random, U(3), H, H, F);
        Check(r.Players[3].KeptHome && r.Players[3].Fishing == FishingResult.None && s[3].Fish == 2,
            "A fisher kept home eats from home");

        // 2. Trapper.
        s = Match(R(Trap), R(Det), R(Look), R(Track));
        r = Night(s, random, U(3), U(3), U(3), H);
        Check(r.Players[1].Blocked == BlockReason.Trapped && r.Players[1].Roles == null && r.Players[0].Success,
            "Visitors slip on the peel");
        Check(r.Players[2].Blocked == BlockReason.None && string.Join(",", r.Players[2].Visitors) == "0 Entered,1 Slipped",
            "The Lookout, behind the dome, is not caught");
        Check(r.Visits.Exists(v => v.Visitor == 1 && v.Blocked == BlockReason.Trapped), "A slip reaches the door");
        s = Match(R(Trap), R(Det), R(Look), R(Track));
        r = Night(s, random, U(3), U(2), H, H);
        Check(!r.Players[0].Success && r.Players[1].Roles != null, "An empty peel catches nobody");
        s = Match(R(Watch), R(Trap), R(Det), R(Look));
        r = Night(s, random, U(1), U(3), U(3), H);
        Check(r.Players[1].Blocked == BlockReason.KeptHome && r.Players[2].Blocked == BlockReason.None
            && r.Players[2].Roles != null, "A Watchman holding the Trapper prevents the peel");
        int firstTrapper = 0;
        for (int run = 0; run < 200; run++)
        {
            // Two Trappers at the same igloo: the first one's peel catches the other.
            s = Match(R(Trap), R(Trap), R(Det), R(Look));
            r = Night(s, random, U(2), U(2), H, U(2));
            var p = r.Players;
            Check((p[0].Blocked == BlockReason.Trapped) != (p[1].Blocked == BlockReason.Trapped)
                && p[3].Visitors.Length == 2 && p[3].Visitors[0].Seen != p[3].Visitors[1].Seen,
                "A Trapper slips on another Trapper's peel");
            Check(p[0].Success && p[1].Success == false || p[1].Success && p[0].Success == false, "Only the peel that caught succeeds");
            if (p[1].Blocked == BlockReason.Trapped)
                firstTrapper++;
        }
        Check(firstTrapper > 60 && firstTrapper < 140, $"Which Trapper goes first is random ({firstTrapper})");
        s = Match(R(Watch), R(Trap), R(Det), R(Look));
        r = Night(s, random, U(2), U(2), U(3), H);
        Check(r.Players[0].Blocked == BlockReason.Trapped && !r.Players[2].KeptHome && r.Players[2].Roles != null
            && r.Players[1].Success, "A Watchman coming to a trapped igloo slips");
        int watchmenWon = 0, trappersWon = 0;
        for (int run = 0; run < 400; run++)
        {
            // W0 holds T1 (but T2 trapped igloo 1), W3 holds T2 (but T1 trapped igloo 2): a loop.
            s = Match(R(Watch), R(Trap), R(Trap), R(Watch), R(Det));
            r = Night(s, random, U(1), U(2), U(1), U(2), H);
            var p = r.Players;
            bool watchmen = p[0].Blocked == BlockReason.None && p[3].Blocked == BlockReason.None
                && p[1].Blocked == BlockReason.KeptHome && p[2].Blocked == BlockReason.KeptHome;
            bool trappers = p[1].Blocked == BlockReason.None && p[2].Blocked == BlockReason.None
                && p[0].Blocked == BlockReason.Trapped && p[3].Blocked == BlockReason.Trapped;
            Check(watchmen != trappers, "A Watchman-Trapper loop ends one way or the other");
            if (watchmen) watchmenWon++; else trappersWon++;
        }
        Check(watchmenWon > 150 && trappersWon > 150, $"A loop is random: Watchmen {watchmenWon}, Trappers {trappersWon}");

        // 3. Red traitors.
        s = Match(R(Watch, true), R(Det), R(Look), R(Track));
        r = Night(s, random, K(1), U(2), H, H);
        Check(s[1].Out == OutCause.Blow && r.Players[1].Blocked == BlockReason.KnockedOut, "A red traitor knocks out");
        s = Match(R(Watch, true), R(Det), R(Look), R(Track));
        r = Night(s, random, U(2), H, U(3), H);
        Check(r.Players[2].KeptHome && Out(r) == "", "A red traitor may use its role instead");
        s = Match(R(Watch), R(Trap, true), R(Det), R(Look));
        r = Night(s, random, U(1), K(2), H, H);
        Check(r.Players[1].Blocked == BlockReason.KeptHome && s[2].IsIn, "A Watchman stops a red traitor");
        s = Match(R(Trap), R(Watch, true), R(Det), R(Look));
        r = Night(s, random, U(2), K(2), H, H);
        Check(r.Players[1].Blocked == BlockReason.Trapped && s[2].IsIn && r.Players[0].Success, "A peel stops a red traitor");
        s = Match(R(Hunter), R(Look, true), R(Det), R(Track));
        r = Night(s, random, U(1), K(2), H, H);
        Check(Out(r) == "1" && r.Players[1].Blocked == BlockReason.KnockedOut, "The Hunter acts before a red traitor");
        s = Match(R(Watch, true), R(Trap, true), R(Det), R(Look));
        r = Night(s, random, K(1), K(0), H, H);
        Check(r.KnockedOut.Count == 1, "Two red traitors on each other: only the first one strikes");
        s = Match(R(Hunter), R(Watch), R(Watch, true), R(Det));
        r = Night(s, random, H, U(3), K(1), H);
        Check(r.Players[3].KeptHome && s[1].Out == OutCause.Blow, "A Watchman knocked out at step 3 already held its target");

        // 4. Poisoner and Thief.
        s = Match(R(MatchRole.Poisoner), R(Det), R(Look), R(Track));
        s[1].Fish = 1;
        s[2].Fish = 1;
        r = Night(s, random, U(1), U(3), F, H);
        Check(s[1].Out == OutCause.Poison && r.Players[1].Meal == Meal.PoisonedHome && r.Players[0].Success,
            "The poisoned fish knocks out who eats it");
        Check(r.Players[1].Roles != null, "Poison comes at eating, after the night's role use");
        s = Match(R(MatchRole.Poisoner), R(Det), R(Look), R(Track));
        s[2].Fish = 1;
        r = Night(s, random, U(2), H, F, H);
        Check(s[2].IsIn && s[2].Fish == 2 && s[2].PoisonedFish == 0, "A fisher eats fresh; poison is gone by morning");
        s = Match(R(MatchRole.Poisoner), R(Det), R(Look), R(Track));
        s[1].Fish = 0;
        r = Night(s, random, U(1), F, H, H);
        Check(!r.Players[0].Success, "No fish, nothing to poison");

        s = Match(R(MatchRole.Thief), R(Det), R(Look), R(Track));
        s[1].Fish = 1;
        r = Night(s, random, U(1), H, H, H);
        Check(s[1].Out == OutCause.Hunger && s[0].Fish == 3 && r.Players[0].Meal == Meal.Home && r.Players[0].Success,
            "The Thief steals and eats (count unchanged); the last fish stolen means hunger");
        s = Match(R(MatchRole.Thief), R(Det), R(Look), R(Track));
        s[1].Fish = 0;
        r = Night(s, random, U(1), F, H, H);
        Check(!r.Players[0].Success && s[0].Fish == 2, "Nothing to steal: the Thief eats from home");
        int thiefPoisoned = 0;
        const int Thefts = 4000;
        for (int run = 0; run < Thefts; run++)
        {
            s = Match(R(MatchRole.Poisoner), R(MatchRole.Thief), R(Det), R(Look));
            s[2].Fish = 1;
            r = Night(s, random, U(2), U(2), F, H);
            Check(s[2].IsIn && s[2].Fish == 1, "Robbed of its only fish, a fisher who catches is fine");
            if (s[1].Out == OutCause.Poison)
                thiefPoisoned++;
            else
                Check(s[1].IsIn && s[1].Fish == 3 && s[1].PoisonedFish == 0, "The Thief keeps 3; the stolen poison wears off");
        }
        Check(Math.Abs(thiefPoisoned / (double)Thefts - 0.25) < 0.03, $"The Thief eats the stolen poisoned fish 1 in 4 ({thiefPoisoned})");

        // 7. Doctor.
        s = Match(R(Hunter), R(Doc), R(Det), R(Look));
        r = Night(s, random, U(2), U(2), U(3), H);
        Check(s[2].IsIn && r.Players[2].Healed && r.Players[1].Success && Out(r) == "", "The Doctor heals a blow");
        Check(r.Players[2].Blocked == BlockReason.KnockedOut, "Healed, the night is still lost");
        s = Match(R(MatchRole.Poisoner), R(Doc), R(Det), R(Look));
        s[2].Fish = 1;
        r = Night(s, random, U(2), U(2), H, H);
        Check(s[2].IsIn && r.Players[2].Healed, "The Doctor heals poison");
        s = Match(R(Hunter), R(Doc), R(Det), R(Look));
        s[2].Fish = 0;
        r = Night(s, random, H, U(2), H, H);
        Check(s[2].Out == OutCause.Hunger && !r.Players[1].Success, "The Doctor cannot heal hunger");
        s = Match(R(Hunter), R(Doc), R(Det), R(Look));
        r = Night(s, random, U(2), U(2), H, H);
        Check(s[2].IsIn && s[2].Fish == 2 && r.Players[2].Meal == Meal.Home, "Healed after a blow, the player eats like everyone");
        s = Match(R(Hunter), R(Doc), R(Det), R(Look));
        s[2].Fish = 0;
        r = Night(s, random, U(2), U(2), H, H);
        Check(s[2].Out == OutCause.Hunger && r.Players[2].Meal == Meal.Hungry && !r.Players[1].Success,
            "Healed after a blow with no fish: out by hunger, which no Doctor heals");
        s = Match(R(Hunter), R(Doc), R(Det), R(Watch, true));
        r = Night(s, random, U(1), U(2), H, K(2));
        Check(Out(r) == "1,2" && r.Players[1].Blocked == BlockReason.KnockedOut, "A knocked-out Doctor heals nobody");
        Check(!NightResolver.IsValid(s, 1, U(1)), "The Doctor cannot heal itself");

        // One Doctor heals one knock-out, once.
        s = Match(R(Hunter), R(Doc), R(Det), R(Look), R(MatchRole.Poisoner));
        s[2].Fish = 1;
        r = Night(s, random, U(2), U(2), H, H, U(2));
        Check(s[2].Out == OutCause.Poison && r.Players[2].Meal == Meal.PoisonedHome && !r.Players[1].Success,
            "Healed after a blow, then a poisoned meal: one Doctor cannot heal twice");
        s = Match(R(Hunter), R(Doc), R(Det), R(Doc), R(MatchRole.Poisoner));
        s[2].Fish = 1;
        r = Night(s, random, U(2), U(2), H, U(2), U(2));
        Check(s[2].IsIn && r.Players[2].Healed && r.Players[1].Success && r.Players[3].Success,
            "A second Doctor heals the poisoned meal");
        s = Match(R(Hunter), R(Doc), R(Det), R(Watch, true));
        r = Night(s, random, U(2), U(2), H, K(2));
        Check(s[2].IsIn && s[2].Fish == 2 && r.Players[2].Meal == Meal.Home && r.Players[1].Success,
            "A player already down is not knocked out twice: one Doctor puts it back on its feet, and it eats");
        s = Match(R(Hunter), R(Det), R(Look), R(Watch, true));
        r = Night(s, random, U(2), H, H, K(2));
        Check(Out(r) == "2" && s[2].Out == OutCause.Blow, "Two blows, no Doctor: out once"); 

        // 8. Info roles.
        s = Match(R(Look), R(Det), R(Track), R(Doc), R(Watch, true));
        r = Night(s, random, U(3), U(3), U(1), U(4), F);
        Check(string.Join(",", r.Players[0].Visitors) == "1 Entered", "The Lookout sees who came, not what it did");
        Check(r.Players[2].TrackedTo == 3, "The Tracker sees where its target went");
        var roles = r.Players[1].Roles;
        Check(roles.Length == 2 && Array.Exists(roles, x => x.Equals(R(Doc))) && !roles[0].Equals(roles[1]),
            "The Detective sees the real role and another");
        s = Match(R(Look), R(Det), R(Track), R(Doc), R(Watch, true));
        r = Night(s, random, H, H, U(4), H, F);
        Check(r.Players[2].TrackedTo == NightResult.IceHole, "A fisher went to the ice hole");
        s = Match(R(Hunter), R(Det), R(Look), R(Track));
        r = Night(s, random, U(1), H, U(1), U(0));
        Check(string.Join(",", r.Players[2].Visitors) == "0 Entered" && r.Players[3].TrackedTo == 1,
            "The Hunter is seen going in and out, and tracked");
        // Peel and Watchman are seen as they are; every other visit, outside actions (the Trapper's peel)
        // included, looks like going in and out.
        s = Match(R(Look), R(Trap), R(Doc), R(MatchRole.Thief), R(Det), R(Track));
        r = Night(s, random, U(4), U(4), U(4), U(4), H, U(4));
        Check(r.Players[0].Blocked == BlockReason.None && string.Join(",", r.Players[0].Visitors) == "1 Entered,2 Slipped,3 Slipped,5 Slipped",
            "The Lookout is not caught by the peel and sees the slips");
        s = Match(R(Look), R(Watch), R(Doc), R(Det), R(Track));
        r = Night(s, random, U(3), U(3), U(3), H, H);
        Check(string.Join(",", r.Players[0].Visitors) == "1 Watchman,2 Entered", "The Lookout sees the Watchman as it is");
        bool first = false, second = false;
        for (int run = 0; run < 200; run++)
        {
            s = Match(R(Det), FoolAs(Watch), R(Look), R(Track));
            r = Night(s, random, U(1), H, H, H);
            roles = r.Players[0].Roles;
            Check(Array.Exists(roles, x => x.Equals(R(Watch))) && !roles[0].Equals(roles[1]),
                "A Detective checking the Fool sees the role it believes and another");
            first |= roles[0].Equals(R(Watch));
            second |= roles[1].Equals(R(Watch));
        }
        Check(first && second, "The two roles come in random order");

        // The Fool acts as the role it believes it has, without effect, with fake results.
        s = Match(FoolAs(Doc), R(Hunter), R(Det), R(Look));
        r = Night(s, random, U(2), U(2), H, H);
        Check(r.Players[0].Fake && r.Players[0].Act == NightAct.Heal && s[2].Out == OutCause.Blow, "A Fool's heal does nothing");
        Check(r.Visits.Exists(v => v.Visitor == 0 && v.Fake), "A Fool's visit is still a visit");
        s = Match(FoolAs(Watch), R(Det), R(Look), R(Track));
        r = Night(s, random, U(1), U(2), H, H);
        Check(!r.Players[1].KeptHome && r.Players[1].Roles != null, "A Fool's Watchman holds nobody");
        s = Match(FoolAs(Trap), R(Det), R(Look), R(Track));
        r = Night(s, random, U(2), U(2), H, H);
        Check(r.Players[1].Blocked == BlockReason.None, "A Fool's peel catches nobody");
        int healed = 0, fewest = 9, most = -1;
        for (int run = 0; run < 400; run++)
        {
            s = Match(FoolAs(Doc), R(Det), R(Look), R(Track));
            r = Night(s, random, U(1), H, H, H);
            if (r.Players[0].Success)
                healed++;
            s = Match(FoolAs(Look), R(Det), R(Look), R(Track), R(Det), R(Det), R(Det), R(Det));
            r = Night(s, random, U(1), H, H, H, H, H, H, H);
            var seen = r.Players[0].Visitors;
            Check(seen.Length <= 5 && !Array.Exists(seen, v => v.Visitor == 0 || v.Visitor == 1 || v.Seen != SightingKind.Entered),
                "A Fool's Lookout sees 0-5 others going in and out");
            fewest = Math.Min(fewest, seen.Length);
            most = Math.Max(most, seen.Length);
            s = Match(FoolAs(Det), R(Det), R(Look), R(Track));
            r = Night(s, random, U(1), H, H, H);
            Check(r.Players[0].Roles.Length == 2 && !r.Players[0].Roles[0].Equals(r.Players[0].Roles[1]),
                "A Fool's Detective sees two random roles");
            s = Match(FoolAs(Track), R(Det), R(Look), R(Track));
            r = Night(s, random, U(1), H, H, H);
            int to = r.Players[0].TrackedTo;
            Check(to is NightResult.Nowhere or NightResult.IceHole || to >= 2 && to < 4, "A Fool's Tracker sees a random place");
        }
        Check(healed > 140 && healed < 260 && fewest == 0 && most == 5, $"Fool results are random ({healed} heals, {fewest}-{most} seen)");

        // 9. Cleaner and Framer.
        s = Match(R(Hunter), R(MatchRole.Cleaner), R(MatchRole.Framer), R(Det), R(Look));
        r = Night(s, random, U(3), U(3), H, H, H);
        Check(r.Reveals.Count == 1 && r.Reveals[0].Player == 3 && r.Reveals[0].Hidden, "The Cleaner hides the role");
        s = Match(R(Hunter), R(MatchRole.Cleaner), R(MatchRole.Framer), R(Det), R(Look));
        r = Night(s, random, U(3), H, U(3), H, H);
        Check(r.Reveals[0].Framed && r.Reveals[0].Shown.Side == MatchSide.Traitor && string.Join(",", r.Framed) == "3",
            "The Framer shows a traitor role");
        s = Match(R(Hunter), R(MatchRole.Cleaner), R(MatchRole.Framer), R(Det), R(Look));
        r = Night(s, random, U(3), U(3), U(3), H, H);
        Check(r.Reveals[0].Hidden, "Cleaned and framed: hidden");
        s = Match(R(Hunter), R(MatchRole.Cleaner), R(MatchRole.Framer), R(Det), R(Look));
        r = Night(s, random, H, H, U(4), H, H);
        Check(r.Reveals.Count == 0 && string.Join(",", r.Framed) == "4", "A frame holds for the next vote");
        s = Match(R(Hunter), R(MatchRole.Cleaner), R(Watch, true), R(Det), R(Look));
        r = Night(s, random, U(1), U(3), K(3), H, H);
        Check(Out(r) == "1,3" && !r.Reveals.Find(x => x.Player == 3).Hidden, "A knocked-out Cleaner hides nothing");
    }

    private static void VoteAndWin(Action<bool, string> Check)
    {
        var random = new Random(99);
        var roles = new[] { R(MatchRole.Hunter), R(MatchRole.Detective), R(MatchRole.Lookout), R(MatchRole.Tracker), R(MatchRole.Watchman, true) };
        var s = Match(roles);
        Check(MatchRules.VoteWinner(s, new[] { 2, 2, 1, 2, -1 }) == 2, "Most votes, ahead of Skip, goes");
        Check(MatchRules.VoteWinner(s, new[] { 1, 0, 1, 0, -1 }) == -1, "A tie: nobody goes");
        Check(MatchRules.VoteWinner(s, new[] { 2, 2, -1, -1, -1 }) == -1, "Skip ahead: nobody goes");
        Check(MatchRules.VoteWinner(s, new[] { 2, 2, 1, -1, -1 }) == -1, "Skip level: nobody goes");
        Check(MatchRules.VoteWinner(s, new[] { 1, 2, 1, 1 }) == 1 && MatchRules.VoteWinner(s, new[] { 1, 0, 1 }) == -1,
            "Players who did not vote count as Skip");
        Check(MatchRules.VoteWinner(s, new[] { 0, 1, 2, 3, 4 }) == -1, "A vote for oneself counts as Skip");
        s[0].Out = OutCause.Blow;
        Check(MatchRules.VoteWinner(s, new[] { 2, 2, 1, 1, 2 }) == -1 && MatchRules.VoteWinner(s, new[] { 2, 0, 1, 2, 0 }) == -1,
            "Out players neither vote nor get votes");
        var reveal = MatchRules.ResolveVote(s, new[] { -1, 2, 1, 2, 2 }, new[] { 2 }, random);
        Check(reveal.HasValue && reveal.Value.Player == 2 && reveal.Value.Framed && s[2].Out == OutCause.Vote,
            "The voted-out player goes; a frame shows a traitor role");
        Check(MatchRules.ResolveVote(s, new[] { -1, -1, -1, -1, -1 }, null, random) == null, "Nobody goes on Skip");

        MatchState With(DealtRole[] dealt, params int[] outs)
        {
            var state = Match(dealt);
            foreach (int i in outs)
                state[i].Out = OutCause.Blow;
            return state;
        }
        DealtRole Hu = R(MatchRole.Hunter), De = R(MatchRole.Detective), Lo = R(MatchRole.Lookout),
            Tr = R(MatchRole.Tracker), Wt = R(MatchRole.Watchman, true), Sv = R(MatchRole.Shieldbearer), Th = R(MatchRole.Thief);
        Check(MatchRules.Winner(With(new[] { Hu, De, Lo, Tr })) == MatchWinner.None, "Hunter and innocents in: on");
        s = With(new[] { Hu, De, Lo, Tr }, 2, 3);
        Check(MatchRules.Winner(s) == MatchWinner.Hunter && MatchRules.Wins(s, 0, MatchWinner.Hunter)
            && !MatchRules.Wins(s, 1, MatchWinner.Hunter), "Hunter and one other: Hunter wins");
        s = With(new[] { Hu, De, Lo, Tr }, 0);
        Check(MatchRules.Winner(s) == MatchWinner.Innocent && MatchRules.Wins(s, 1, MatchWinner.Innocent)
            && !MatchRules.Wins(s, 0, MatchWinner.Innocent), "No traitor, no Hunter: innocents win");
        s = With(new[] { Wt, De, Lo, Tr }, 1, 2);
        Check(MatchRules.Winner(s) == MatchWinner.None, "Traitors as many as innocents: on");
        s = With(new[] { Wt, R(MatchRole.Cleaner), De, Lo }, 2);
        Check(MatchRules.Winner(s) == MatchWinner.None, "More traitors than innocents, one innocent still in: on");
        s = With(new[] { Wt, R(MatchRole.Cleaner), De, Lo }, 2, 3);
        Check(MatchRules.Winner(s) == MatchWinner.Traitor && MatchRules.Wins(s, 0, MatchWinner.Traitor)
            && MatchRules.Wins(s, 1, MatchWinner.Traitor) && !MatchRules.Wins(s, 3, MatchWinner.Traitor),
            "No innocent and no Hunter left: traitors win");
        s = With(new[] { Wt, Sv, De, Lo }, 2, 3);
        Check(MatchRules.Winner(s) == MatchWinner.Traitor && MatchRules.Wins(s, 1, MatchWinner.Traitor),
            "A traitor and a Shieldbearer left: traitors win, the Shieldbearer with them");
        Check(MatchRules.Winner(With(new[] { Wt, R(MatchRole.Cleaner), De, Lo })) == MatchWinner.None,
            "Two traitors against two innocents at the start: on");
        Check(MatchRules.Winner(With(new[] { Wt, De, Lo, Tr }, 3)) == MatchWinner.None, "Fewer traitors: on");
        s = With(new[] { Sv, Th, Wt, De }, 2, 3);
        Check(MatchRules.Winner(s) == MatchWinner.Neutral && MatchRules.Wins(s, 0, MatchWinner.Neutral)
            && MatchRules.Wins(s, 1, MatchWinner.Neutral) && !MatchRules.Wins(s, 3, MatchWinner.Neutral)
            && !MatchRules.Wins(s, 2, MatchWinner.Neutral), "Only Shieldbearer and Thief left: the neutrals win");
        s = With(new[] { Sv, Th, Wt, De }, 2);
        Check(MatchRules.Winner(s) == MatchWinner.Innocent && MatchRules.Wins(s, 0, MatchWinner.Innocent)
            && MatchRules.Wins(s, 3, MatchWinner.Innocent), "No traitor or Hunter, innocents left: innocents win, Shieldbearer still in too");
        s = With(new[] { Sv, Th, Wt, De }, 0, 3);
        Check(MatchRules.Winner(s) == MatchWinner.Traitor && MatchRules.Wins(s, 1, MatchWinner.Traitor)
            && !MatchRules.Wins(s, 0, MatchWinner.Traitor), "Shieldbearer and Thief win only if still in");
        Check(MatchRules.Winner(With(new[] { Hu, Wt, De, Lo }, 2, 3)) == MatchWinner.Hunter, "Hunter and a red traitor last: Hunter");
        s = With(new[] { Hu, Sv, De, Lo }, 2, 3);
        Check(MatchRules.Winner(s) == MatchWinner.Hunter && MatchRules.Wins(s, 1, MatchWinner.Hunter), "A Shieldbearer still in wins with the Hunter");
        s = With(new[] { Hu, De, Lo, Tr }, 0, 1, 2, 3);
        Check(MatchRules.Winner(s) == MatchWinner.Nobody && !MatchRules.Wins(s, 1, MatchWinner.Nobody), "Everyone out: nobody wins");
    }

    private static MatchState Fresh(DealtRole[] roles, params int[] fish)
    {
        var state = new MatchState(roles);
        for (int i = 0; i < fish.Length; i++)
            state[i].Fish = fish[i];
        return state;
    }

    private static NightChoice[] Same(int count, NightChoice choice)
    {
        var choices = new NightChoice[count];
        for (int i = 0; i < count; i++)
            choices[i] = choice;
        return choices;
    }

    // A live client gets only its own view of the night, and it survives the trip over the network.
    private static void Views(Action<bool, string> Check)
    {
        var random = new Random(77);
        const MatchRole Det = MatchRole.Detective, Look = MatchRole.Lookout, Doc = MatchRole.Doctor,
            Trap = MatchRole.Trapper;
        MatchState s = Match(R(Trap), R(Det), R(Look), R(Doc));
        NightResult r = Night(s, random, U(2), U(2), H, U(2));
        NightResult trapper = NightPlayback.ViewFor(r, 0, random);
        Check(trapper.Players[0].TookPart && !trapper.Players[1].TookPart && !trapper.Players[2].TookPart
            && !trapper.Players[3].TookPart, "A view holds only its own outcome");
        Check(trapper.Visits.Count == 2 && trapper.Visits.TrueForAll(v => v.Target == 2 && v.Blocked == BlockReason.Trapped),
            "The Trapper sees who slipped on its peel");
        NightResult owner = NightPlayback.ViewFor(r, 2, random);
        Check(owner.Visits.Count == 3 && owner.Visits.TrueForAll(v => v.Target == 2), "The owner sees every visit to its igloo");
        NightResult slipped = NightPlayback.ViewFor(r, 1, random);
        Check(slipped.Players[1].Blocked == BlockReason.Trapped && slipped.Visits.Count == 0,
            "A slipper sees its own slip and no one else's visit");
        Check(slipped.Players[1].FishAfter == 0 && slipped.Players[1].Meal == Meal.None,
            "Fish and meals wait for the morning");

        // A Fool never learns it: no Fake, and a made-up catch is one ordinary slip.
        bool fakeCatch = false;
        for (int run = 0; run < 200 && !fakeCatch; run++)
        {
            s = Match(new DealtRole(MatchRole.Fool, false, Trap, false), R(Det), R(Look), R(Doc));
            r = Night(s, random, U(2), H, H, H);
            NightResult fool = NightPlayback.ViewFor(r, 0, random);
            Check(!fool.Players[0].Fake && !fool.Visits.Exists(v => v.Fake), "A Fool's view has no Fake");
            if (r.Players[0].Success)
            {
                fakeCatch = true;
                Check(fool.Visits.Count == 1 && fool.Visits[0].Target == 2 && fool.Visits[0].Visitor is 1 or 3
                    && fool.Visits[0].Blocked == BlockReason.Trapped, "A Fool's made-up catch is one slip by another player");
            }
        }
        Check(fakeCatch, "A Fool Trapper sometimes makes up a catch");

        // The encoding keeps everything a view holds.
        s = Match(R(Look), R(Det), R(Watch(), true), R(Doc), R(Det));
        r = Night(s, random, U(3), U(0), U(3), H, U(3));
        foreach (int local in new[] { 0, 1, 3 })
        {
            NightResult view = NightPlayback.ViewFor(r, local, random);
            NightResult back;
            using (var writer = new Unity.Netcode.FastBufferWriter(1024, Unity.Collections.Allocator.Temp))
            {
                MatchFlowService.WriteNight(writer, view);
                using var reader = new Unity.Netcode.FastBufferReader(writer, Unity.Collections.Allocator.Temp);
                back = MatchFlowService.ReadNight(reader);
            }
            NightOutcome a = view.Players[local], b = back.Players[local];
            Check(back.Night == view.Night && back.Players.Length == view.Players.Length && b.TookPart
                && a.Act == b.Act && a.Target == b.Target && a.Blocked == b.Blocked && a.KeptHome == b.KeptHome
                && a.Fishing == b.Fishing && a.TrackedTo == b.TrackedTo
                && string.Join(",", a.Visitors ?? Array.Empty<Sighting>()) == string.Join(",", b.Visitors ?? Array.Empty<Sighting>())
                && (a.Visitors == null) == (b.Visitors == null)
                && (a.Roles == null ? b.Roles == null : b.Roles != null && a.Roles[0].Equals(b.Roles[0]) && a.Roles[1].Equals(b.Roles[1])),
                $"Player {local}'s own outcome survives the encoding");
            Check(back.Visits.Count == view.Visits.Count && back.Visits.TrueForAll(v => view.Visits.Exists(w =>
                w.Visitor == v.Visitor && w.Target == v.Target && w.Act == v.Act && w.Blocked == v.Blocked)),
                $"Player {local}'s visits survive the encoding");
        }
    }

    private static MatchRole Watch() => MatchRole.Watchman;
}

using System;
using System.Collections.Generic;
using System.Text;

// Win-condition simulation (Editor), the basis of the traitor rule in MatchRules.Winner: how long matches last
// and who wins, for 4-8 players, on the game's own rules (RoleDeck, NightResolver, MatchRules.VoteWinner). Bots
// pick random targets: a red traitor knocks out with chance `knockOutChance`, players low on fish usually go
// fishing; by day each player skips with chance `skipChance`, an innocent finds a hostile (traitor or Hunter)
// with chance `accuracy`, everyone else votes for a random other player. Each match runs to a hard end (no
// traitor and no Hunter, no innocent, Hunter in the final two, everyone out, or 40 rounds) and records every
// checkpoint (each morning, each vote); "game" is MatchRules.Winner at those checkpoints, the other rows are
// candidate traitor rules evaluated on the same trajectories (behaviour never depends on the rule).
// Run: WinConditionSim.Run() through the Editor (no menu item); about a minute at 20000 matches per count.
public static class WinConditionSim
{
    private static readonly string[] RuleNames = { "T>I", "T>=I", "T>=I+2", "I<=1", "T>half", "I==0" };

    // rule(traitors, innocents, playersIn): traitors win now (no Hunter in).
    private static readonly Func<int, int, int, bool>[] Rules =
    {
        (t, i, p) => t > i,
        (t, i, p) => t >= i,
        (t, i, p) => t >= i + 2,
        (t, i, p) => i <= 1,
        (t, i, p) => 2 * t > p,
        (t, i, p) => i == 0,
    };

    private struct Checkpoint
    {
        public int Round, Traitors, Innocents, Hunters, PlayersIn;
        public bool Morning;
        public MatchWinner Game;
    }

    public static string Run(int matches = 20000, double knockOutChance = 0.6, double accuracy = 0.35,
        double skipChance = 0.3, int seed = 12345)
    {
        var random = new Random(seed);
        var report = new StringBuilder();
        report.AppendLine($"Win-condition sim: {matches} matches per count, knock-out {knockOutChance}, " +
            $"accuracy {accuracy}, skip {skipChance}");
        int rows = Rules.Length + 1;
        for (int players = 4; players <= 8; players++)
        {
            var endRound = new int[rows, 42]; // round the match ends in (0 = not within 40 rounds)
            var wins = new int[rows, 6];      // MatchWinner index as below (0 = none)
            var firstMorning = new int[rows];
            for (int m = 0; m < matches; m++)
            {
                var state = new MatchState(RoleDeck.DealMatch(players, null, random));
                var checkpoints = Play(state, random, knockOutChance, accuracy, skipChance);
                for (int r = 0; r < rows; r++)
                {
                    int end = 0, winner = 0;
                    bool morning = false;
                    foreach (var cp in checkpoints)
                    {
                        int w = r == 0 ? Index(cp.Game) : RuleWinner(r - 1, cp);
                        if (w == 0)
                            continue;
                        end = cp.Round;
                        winner = w;
                        morning = cp.Morning;
                        break;
                    }
                    endRound[r, end]++;
                    wins[r, winner]++;
                    if (end == 1 && morning)
                        firstMorning[r]++;
                }
            }

            report.AppendLine($"== {players} players ==");
            for (int r = 0; r < rows; r++)
            {
                int ended = matches - endRound[r, 0];
                double mean = 0;
                int cumulative = 0, median = 0, p90 = 0;
                for (int k = 1; k <= 40; k++)
                    mean += k * endRound[r, k];
                mean /= Math.Max(1, ended);
                for (int k = 1; k <= 40; k++)
                {
                    cumulative += endRound[r, k];
                    if (median == 0 && cumulative * 2 >= matches) median = k;
                    if (p90 == 0 && cumulative * 10 >= matches * 9) p90 = k;
                }
                string Pct(int x) => (100.0 * x / matches).ToString("0.0");
                string name = r == 0 ? "game" : RuleNames[r - 1];
                report.AppendLine($"{name,-7} night1 {Pct(firstMorning[r]),5}%  mean {mean:0.0}  med {median}  " +
                    $"p90 {(p90 == 0 ? ">40" : p90.ToString())}  | Inn {Pct(wins[r, 1]),5} Tra {Pct(wins[r, 2]),5} " +
                    $"Hun {Pct(wins[r, 3]),4} Neu {Pct(wins[r, 4]),4} Nob {Pct(wins[r, 5]),4} cap {Pct(wins[r, 0]),4}");
            }
        }
        return report.ToString();
    }

    private static int Index(MatchWinner winner) => winner switch
    {
        MatchWinner.Innocent => 1,
        MatchWinner.Traitor => 2,
        MatchWinner.Hunter => 3,
        MatchWinner.Neutral => 4,
        MatchWinner.Nobody => 5,
        _ => 0,
    };

    private static int RuleWinner(int rule, Checkpoint cp)
    {
        if (cp.PlayersIn == 0) return 5;
        if (cp.Hunters > 0) return cp.PlayersIn <= 2 ? 3 : 0;
        if (cp.Traitors == 0) return cp.Innocents == 0 ? 4 : 1;
        return cp.Innocents == 0 || Rules[rule](cp.Traitors, cp.Innocents, cp.PlayersIn) ? 2 : 0;
    }

    private static List<Checkpoint> Play(MatchState state, Random random, double knockOutChance, double accuracy,
        double skipChance)
    {
        var checkpoints = new List<Checkpoint>();
        bool Record(int round, bool morning)
        {
            var cp = new Checkpoint { Round = round, Morning = morning, Game = MatchRules.Winner(state) };
            for (int k = 0; k < state.Count; k++)
            {
                if (!state[k].IsIn) continue;
                cp.PlayersIn++;
                if (state[k].Role.Role == MatchRole.Hunter) cp.Hunters++;
                else if (state[k].Role.Side == MatchSide.Traitor) cp.Traitors++;
                else if (state[k].Role.Side == MatchSide.Innocent) cp.Innocents++;
            }
            checkpoints.Add(cp);
            return cp.PlayersIn == 0 || (cp.Hunters > 0 && cp.PlayersIn <= 2)
                || (cp.Hunters == 0 && (cp.Traitors == 0 || cp.Innocents == 0));
        }

        var others = new List<int>();
        var hostile = new List<int>();
        for (int round = 1; round <= 40; round++)
        {
            var choices = new NightChoice[state.Count];
            for (int k = 0; k < state.Count; k++)
            {
                choices[k] = NightChoice.Home;
                if (!state[k].IsIn) continue;
                var role = state[k].Role;
                others.Clear();
                for (int j = 0; j < state.Count; j++)
                    if (j != k && state[j].IsIn) others.Add(j);
                double roll = random.NextDouble();
                if (state[k].Fish <= 1 && random.NextDouble() < 0.8) { choices[k] = NightChoice.Fishing; continue; }
                if (roll < 0.05) continue;
                if (roll < 0.15 || others.Count == 0) { choices[k] = NightChoice.Fishing; continue; }
                if (role.Role == MatchRole.Shieldbearer)
                {
                    choices[k] = state[k].ShieldsLeft > 0 && random.NextDouble() < 0.5
                        ? NightChoice.UseRole(k) : NightChoice.Fishing;
                    continue;
                }
                int target = others[random.Next(others.Count)];
                if (role.Role == MatchRole.Hunter) choices[k] = NightChoice.KnockOut(target);
                else if (role.TraitorForm && random.NextDouble() < knockOutChance) choices[k] = NightChoice.KnockOut(target);
                else choices[k] = NightChoice.UseRole(target);
            }
            NightResolver.Resolve(state, choices, random);
            if (Record(round, true))
                break;

            var votes = new int[state.Count];
            for (int k = 0; k < state.Count; k++)
            {
                votes[k] = -1;
                if (!state[k].IsIn || random.NextDouble() < skipChance) continue;
                others.Clear();
                hostile.Clear();
                for (int j = 0; j < state.Count; j++)
                {
                    if (j == k || !state[j].IsIn) continue;
                    others.Add(j);
                    if (state[j].Role.Role == MatchRole.Hunter || state[j].Role.Side == MatchSide.Traitor) hostile.Add(j);
                }
                if (others.Count == 0) continue;
                bool innocent = state[k].Role.Side == MatchSide.Innocent;
                votes[k] = innocent && hostile.Count > 0 && random.NextDouble() < accuracy
                    ? hostile[random.Next(hostile.Count)] : others[random.Next(others.Count)];
            }
            int loser = MatchRules.VoteWinner(state, votes);
            if (loser >= 0) state[loser].Out = OutCause.Vote;
            if (Record(round, false))
                break;
        }
        return checkpoints;
    }
}

using System;
using System.Collections.Generic;

// How an out player's role is shown to everyone: the real role, hidden (Cleaner) or a traitor role
// (Framer). Game end always shows the real one.
public readonly struct RoleReveal
{
    public readonly int Player;
    public readonly bool Hidden;
    public readonly bool Framed;
    public readonly DealtRole Shown;    // meaningless when Hidden

    public RoleReveal(int player, bool hidden, bool framed, DealtRole shown)
    {
        Player = player;
        Hidden = hidden;
        Framed = framed;
        Shown = shown;
    }

    public static RoleReveal HiddenRole(int player) => new(player, true, false, default);

    public override string ToString() => Hidden ? $"{Player}: hidden" : $"{Player}: {Shown}{(Framed ? " (framed)" : "")}";
}

public enum MatchWinner : byte { None, Innocent, Traitor, Hunter, Neutral, Nobody }

// Day vote, reveals and win conditions (AGENTS.md, Match flow and Win conditions). Pure logic on MatchState.
public static class MatchRules
{
    // Traitor roles a Framer may show, each equally likely.
    public static readonly DealtRole[] TraitorRoles =
    {
        new DealtRole(MatchRole.Cleaner, false), new DealtRole(MatchRole.Framer, false),
        new DealtRole(MatchRole.Poisoner, false),
        new DealtRole(MatchRole.Watchman, true), new DealtRole(MatchRole.Trapper, true),
        new DealtRole(MatchRole.Detective, true), new DealtRole(MatchRole.Tracker, true),
        new DealtRole(MatchRole.Lookout, true),
    };

    // The real role (a Fool shows as the Fool), or a random traitor role when framed.
    public static RoleReveal Reveal(MatchState state, int player, bool framed, Random random)
    {
        DealtRole real = state[player].Role;
        return framed
            ? new RoleReveal(player, false, true, TraitorRoles[random.Next(TraitorRoles.Length)])
            : new RoleReveal(player, false, false, new DealtRole(real.Role, real.TraitorForm));
    }

    // votes[i]: whom player i voted for, or -1 for Skip. Only players still in vote and can be voted for;
    // anything else counts as Skip, as do players who did not vote. Skip competes like a candidate: a player
    // goes only with strictly more votes than Skip and than every other player. Returns the player or -1.
    public static int VoteWinner(MatchState state, IReadOnlyList<int> votes)
    {
        int n = state.Count;
        var counts = new int[n];
        int cast = 0;
        for (int voter = 0; voter < n && voter < votes.Count; voter++)
        {
            int target = votes[voter];
            if (!state[voter].IsIn || target < 0 || target >= n || target == voter || !state[target].IsIn)
                continue;
            counts[target]++;
            cast++;
        }
        int skip = state.PlayersIn - cast;
        int winner = -1, most = 0;
        bool tie = false;
        for (int i = 0; i < n; i++)
        {
            if (counts[i] > most)
                (winner, most, tie) = (i, counts[i], false);
            else if (counts[i] == most && most > 0)
                tie = true;
        }
        return tie || most <= skip ? -1 : winner;
    }

    // The day's vote: who goes (Out = Vote) and how their role is shown; null when nobody goes. `framed`
    // is the last night's NightResult.Framed.
    public static RoleReveal? ResolveVote(MatchState state, IReadOnlyList<int> votes, ICollection<int> framed, Random random)
    {
        int loser = VoteWinner(state, votes);
        if (loser < 0)
            return null;
        state[loser].Out = OutCause.Vote;
        return Reveal(state, loser, framed != null && framed.Contains(loser), random);
    }

    // Checked after every night and every vote. Hunter: only the Hunter and at most one other player are
    // still in. Neutral: only Shieldbearers and Thieves are still in. Innocent: no traitor and no Hunter still
    // in. Traitor (user-approved): no innocent and no Hunter still in (Shieldbearer/Thief may be). Traitors do
    // not know each other, so a traitor majority does not control the vote; the earlier majority rule ended
    // 4-11% of 4, 6 and 8 player matches on the first morning (WinConditionSim). Nobody: everyone is out.
    // None: the game goes on.
    public static MatchWinner Winner(MatchState state)
    {
        int playersIn = 0, hunters = 0, traitors = 0, innocents = 0;
        foreach (var player in state.Players)
        {
            if (!player.IsIn)
                continue;
            playersIn++;
            if (player.Role.Role == MatchRole.Hunter)
                hunters++;
            else if (player.Role.Side == MatchSide.Traitor)
                traitors++;
            else if (player.Role.Side == MatchSide.Innocent)
                innocents++;
        }
        if (playersIn == 0)
            return MatchWinner.Nobody;
        if (hunters > 0)
            return playersIn <= 2 ? MatchWinner.Hunter : MatchWinner.None;
        if (traitors == 0)
            return innocents == 0 ? MatchWinner.Neutral : MatchWinner.Innocent;
        return innocents == 0 ? MatchWinner.Traitor : MatchWinner.None;
    }

    // Whether a player wins: its side wins (out players too). Shieldbearer and Thief win with any winning side
    // (or as the last ones left) if still in; a Hunter plays alone and wins only if still in.
    public static bool Wins(MatchState state, int player, MatchWinner winner)
    {
        if (winner is MatchWinner.None or MatchWinner.Nobody)
            return false;
        DealtRole role = state[player].Role;
        if (role.Role is MatchRole.Shieldbearer or MatchRole.Thief)
            return state[player].IsIn;
        if (role.Role == MatchRole.Hunter)
            return winner == MatchWinner.Hunter && state[player].IsIn;
        return role.Side == MatchSide.Innocent ? winner == MatchWinner.Innocent : winner == MatchWinner.Traitor;
    }
}

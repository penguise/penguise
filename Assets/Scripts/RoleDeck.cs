using System;
using System.Collections.Generic;

// The three role pools (AGENTS.md, Distribution): red knocks out directly, blue harms indirectly or not
// at all, green is innocent.
public enum RolePool : byte { Red, Blue, Green }

// One player's dealt role. Role/TraitorForm is the real role; Seen/SeenTraitorForm is what the player
// is told: the same, except for the Fool, who sees a random innocent role and never learns it is the Fool.
public readonly struct DealtRole : IEquatable<DealtRole>
{
    public readonly MatchRole Role;
    public readonly bool TraitorForm;
    public readonly MatchRole Seen;
    public readonly bool SeenTraitorForm;

    public DealtRole(MatchRole role, bool traitorForm, MatchRole seen, bool seenTraitorForm)
    {
        Role = role;
        TraitorForm = traitorForm && MatchRoles.HasTraitorForm(role);
        Seen = seen;
        SeenTraitorForm = seenTraitorForm && MatchRoles.HasTraitorForm(seen);
    }

    public DealtRole(MatchRole role, bool traitorForm) : this(role, traitorForm, role, traitorForm) { }

    public MatchSide Side => MatchRoles.Side(Role, TraitorForm);
    public MatchSide SeenSide => MatchRoles.Side(Seen, SeenTraitorForm);
    public RolePool Pool => RoleDeck.PoolOf(Role, TraitorForm);

    public bool Equals(DealtRole other) => Role == other.Role && TraitorForm == other.TraitorForm
        && Seen == other.Seen && SeenTraitorForm == other.SeenTraitorForm;
    public override bool Equals(object obj) => obj is DealtRole other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Role, TraitorForm, Seen, SeenTraitorForm);
    public override string ToString() => (TraitorForm ? "Traitor " : "") + Role
        + (Role == Seen && TraitorForm == SeenTraitorForm ? "" : $" (sees {(SeenTraitorForm ? "Traitor " : "")}{Seen})");
}

// Role dealing at match start (AGENTS.md, Distribution), in two separate layers:
// 1. DrawSet: each player count draws a fixed number of slots from each pool (4: 1/1/2, 5: 1/1/3,
//    6: 1/2/3, 7: 2/1/4, 8: 2/2/4 red/blue/green); every slot is drawn on its own from its pool, every
//    role in a pool equally likely, repeats allowed. A Fool also draws the innocent role it believes.
// 2. Deal: the set goes to the players with memory of their previous match, so the same role or the same
//    pool rarely comes to the same player twice in a row: of several random deals, the one with the
//    fewest repeats wins (same role 2 points, same pool 1).
public static class RoleDeck
{
    public static readonly DealtRole[] Red =
    {
        new DealtRole(MatchRole.Hunter, false),
        new DealtRole(MatchRole.Watchman, true), new DealtRole(MatchRole.Trapper, true),
        new DealtRole(MatchRole.Detective, true), new DealtRole(MatchRole.Tracker, true),
        new DealtRole(MatchRole.Lookout, true),
    };

    public static readonly DealtRole[] Blue =
    {
        new DealtRole(MatchRole.Cleaner, false), new DealtRole(MatchRole.Framer, false),
        new DealtRole(MatchRole.Poisoner, false), new DealtRole(MatchRole.Shieldbearer, false),
        new DealtRole(MatchRole.Thief, false),
    };

    public static readonly DealtRole[] Green =
    {
        new DealtRole(MatchRole.Doctor, false), new DealtRole(MatchRole.Fool, false),
        new DealtRole(MatchRole.Watchman, false), new DealtRole(MatchRole.Trapper, false),
        new DealtRole(MatchRole.Detective, false), new DealtRole(MatchRole.Tracker, false),
        new DealtRole(MatchRole.Lookout, false),
    };

    // What a Fool may believe it is: any innocent role but the Fool, equally likely.
    public static readonly DealtRole[] FoolBeliefs =
    {
        new DealtRole(MatchRole.Doctor, false),
        new DealtRole(MatchRole.Watchman, false), new DealtRole(MatchRole.Trapper, false),
        new DealtRole(MatchRole.Detective, false), new DealtRole(MatchRole.Tracker, false),
        new DealtRole(MatchRole.Lookout, false),
    };

    // Random deals compared in layer 2, and the repeat points.
    public const int DealTries = 12;
    public const int SameRolePoints = 2, SamePoolPoints = 1;

    public static RolePool PoolOf(MatchRole role, bool traitorForm)
    {
        if (role == MatchRole.Hunter || traitorForm && MatchRoles.HasTraitorForm(role))
            return RolePool.Red;
        return MatchRoles.Side(role, false) == MatchSide.Innocent ? RolePool.Green : RolePool.Blue;
    }

    // Red, blue and green slots for a player count (4-8).
    public static (int red, int blue, int green) Counts(int players) => players switch
    {
        4 => (1, 1, 2),
        5 => (1, 1, 3),
        6 => (1, 2, 3),
        7 => (2, 1, 4),
        8 => (2, 2, 4),
        _ => throw new ArgumentOutOfRangeException(nameof(players), players, "A match has 4 to 8 players."),
    };

    // Layer 1: the match's role set, red slots first, then blue, then green.
    public static List<DealtRole> DrawSet(int players, Random random)
    {
        var (red, blue, green) = Counts(players);
        var set = new List<DealtRole>(players);
        Draw(set, Red, red, random);
        Draw(set, Blue, blue, random);
        Draw(set, Green, green, random);
        return set;
    }

    private static void Draw(List<DealtRole> set, DealtRole[] pool, int count, Random random)
    {
        for (int i = 0; i < count; i++)
        {
            DealtRole role = pool[random.Next(pool.Length)];
            if (role.Role == MatchRole.Fool)
            {
                DealtRole belief = FoolBeliefs[random.Next(FoolBeliefs.Length)];
                role = new DealtRole(MatchRole.Fool, false, belief.Role, belief.TraitorForm);
            }
            set.Add(role);
        }
    }

    // Layer 2: deals `set` to players 0..n-1. previous[i] is player i's role in their last match, or null
    // (first match, or unknown). Returns roles in player order.
    public static DealtRole[] Deal(IReadOnlyList<DealtRole> set, IReadOnlyList<DealtRole?> previous, Random random)
    {
        int n = set.Count;
        DealtRole[] best = null;
        int bestPoints = int.MaxValue;
        var order = new DealtRole[n];
        for (int attempt = 0; attempt < DealTries; attempt++)
        {
            for (int i = 0; i < n; i++)
                order[i] = set[i];
            for (int i = n - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
            int points = RepeatPoints(order, previous);
            if (points < bestPoints)
            {
                bestPoints = points;
                best = (DealtRole[])order.Clone();
            }
            if (points == 0)
                break;
        }
        return best;
    }

    public static int RepeatPoints(IReadOnlyList<DealtRole> dealt, IReadOnlyList<DealtRole?> previous)
    {
        int points = 0;
        for (int i = 0; i < dealt.Count; i++)
        {
            if (previous == null || i >= previous.Count || !previous[i].HasValue)
                continue;
            DealtRole before = previous[i].Value;
            if (before.Role == dealt[i].Role && before.TraitorForm == dealt[i].TraitorForm)
                points += SameRolePoints;
            if (before.Pool == dealt[i].Pool)
                points += SamePoolPoints;
        }
        return points;
    }

    // Both layers for one match.
    public static DealtRole[] DealMatch(int players, IReadOnlyList<DealtRole?> previous, Random random) =>
        Deal(DrawSet(players, random), previous, random);
}

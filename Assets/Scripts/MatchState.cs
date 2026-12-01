using System;
using System.Collections.Generic;

// Why a player is out of the match (AGENTS.md, Roles and match rules). Blow, Poison and Hunger happen at
// night (the player lies at its door); Vote is the jump into the ice hole; Left: it left a live match.
public enum OutCause : byte { None, Blow, Poison, Hunger, Vote, Left }

// Fish and hunger tuning values (AGENTS.md, Fish and hunger: start 3, 75% and the catch amount are to be
// adjusted by testing).
public static class FishRules
{
    public const int StartFish = 3;
    public const int MaxFish = 3;
    public const float CatchChance = 0.75f;
}

// One player's match state. Pure data, host side; nothing here is networked or drawn yet.
public sealed class PlayerState
{
    public const int ShieldbearerShields = 3;

    private int fish = FishRules.StartFish;
    private int poisonedFish;

    public PlayerState(DealtRole role)
    {
        Role = role;
        ShieldsLeft = role.Role == MatchRole.Shieldbearer ? ShieldbearerShields : 0;
    }

    public DealtRole Role { get; }
    public OutCause Out { get; set; }
    public bool IsIn => Out == OutCause.None;

    // Shieldbearer shield uses left (0 for every other role).
    public int ShieldsLeft { get; set; }

    // Fish at home, 0..MaxFish.
    public int Fish
    {
        get => fish;
        set
        {
            fish = Math.Clamp(value, 0, FishRules.MaxFish);
            poisonedFish = Math.Min(poisonedFish, fish);
        }
    }

    // How many of the fish at home are poisoned. Poison lasts the night only (ClearPoison at morning).
    public int PoisonedFish => poisonedFish;

    // Poisons one clean fish at home; false when there is none.
    public bool PoisonOne()
    {
        if (poisonedFish >= fish)
            return false;
        poisonedFish++;
        return true;
    }

    public void ClearPoison() => poisonedFish = 0;

    // The Thief's meal: count stays, `poisoned` of its fish are left poisoned.
    internal void SetPoisoned(int poisoned) => poisonedFish = Math.Clamp(poisoned, 0, fish);

    // A fish brought home (a catch); nothing when the igloo is full.
    public void AddFish() => Fish = fish + 1;

    // Eats one random fish from home. Null when there is none, else whether it was poisoned.
    public bool? EatRandom(Random random)
    {
        if (fish == 0)
            return null;
        bool poisoned = random.Next(fish) < poisonedFish;
        fish--;
        if (poisoned)
            poisonedFish--;
        return poisoned;
    }
}

// The match's state, one PlayerState per player in roster order.
public sealed class MatchState
{
    private readonly PlayerState[] players;

    public MatchState(IReadOnlyList<DealtRole> roles)
    {
        if (roles == null || roles.Count < 4 || roles.Count > 8)
            throw new ArgumentException("A match has 4 to 8 players.", nameof(roles));
        players = new PlayerState[roles.Count];
        for (int i = 0; i < players.Length; i++)
            players[i] = new PlayerState(roles[i]);
    }

    public IReadOnlyList<PlayerState> Players => players;
    public int Count => players.Length;
    public PlayerState this[int player] => players[player];

    // Nights resolved so far.
    public int Night { get; internal set; }

    public int PlayersIn
    {
        get
        {
            int n = 0;
            foreach (var player in players)
                if (player.IsIn)
                    n++;
            return n;
        }
    }
}

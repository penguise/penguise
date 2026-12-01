// The agreed roles (see AGENTS.md, Roles and match rules) and how help text groups them. Not dealt
// or played yet; the HUD previews one and the help screen lists them all. Localized names are
// `role.<key>` and one-line descriptions `help.role.<key>` in the Game table.
public enum MatchRole
{
    Doctor, Fool,
    Watchman, Trapper, Detective, Tracker, Lookout,
    Cleaner, Framer, Poisoner,
    Shieldbearer, Hunter, Thief,
}

public enum MatchSide { Innocent, Traitor, Neutral }

public static class MatchRoles
{
    public static readonly MatchRole[] Innocent = { MatchRole.Doctor, MatchRole.Fool };
    // Dealt in an innocent or a traitor form.
    public static readonly MatchRole[] Either =
        { MatchRole.Watchman, MatchRole.Trapper, MatchRole.Detective, MatchRole.Tracker, MatchRole.Lookout };
    public static readonly MatchRole[] Traitor = { MatchRole.Cleaner, MatchRole.Framer, MatchRole.Poisoner };
    public static readonly MatchRole[] Neutral = { MatchRole.Shieldbearer, MatchRole.Hunter, MatchRole.Thief };

    public static string Key(MatchRole role) => role.ToString().ToLowerInvariant();

    public static bool HasTraitorForm(MatchRole role) =>
        role == MatchRole.Watchman || role == MatchRole.Trapper || role == MatchRole.Detective
        || role == MatchRole.Tracker || role == MatchRole.Lookout;

    public static MatchSide Side(MatchRole role, bool traitorForm)
    {
        if (HasTraitorForm(role))
            return traitorForm ? MatchSide.Traitor : MatchSide.Innocent;
        return role switch
        {
            MatchRole.Doctor or MatchRole.Fool => MatchSide.Innocent,
            MatchRole.Cleaner or MatchRole.Framer or MatchRole.Poisoner => MatchSide.Traitor,
            _ => MatchSide.Neutral,
        };
    }
}

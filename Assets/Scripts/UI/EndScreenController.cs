using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.UIElements;

// End screen (Game/EndScreen.uxml, instanced in Chat.uxml above the role dialog): when MatchTimeline's
// match ends, an ice slab with the winning side on a sign, the local player's own result (won or lost),
// the winners' penguins (real character art in their outfit colors) on spotlights in their sides' colors,
// and every player's real role (hidden or framed ones included; a Fool with the role it believed), how it
// left the game and whether it won. It waits until the last faint or jump and its role reveal are over
// (at most MaxWait). Local preview: Play again rebuilds the layout and restarts the match clock. Live match:
// the host's key sends everyone back to the lobby (RoomSessionManager.ReturnToLobby); the others' key waits
// for the host, disabled. Follows the day-night tint like the role dialog.
[RequireComponent(typeof(PanelRenderer))]
public sealed class EndScreenController : MonoBehaviour
{
    private const string TableName = "Game";
    private const string HiddenClass = "end-hidden";
    private const float MinWait = 1.5f;
    private const float MaxWait = 20f;

    private PanelRenderer panel;
    private VisualElement screen;
    private VisualElement card;
    private Label title;
    private Label result;
    private VisualElement winners;
    private Label rolesTitle;
    private ScrollView roles;
    private Button again;
    private readonly SurfaceTint tint = new SurfaceTint();

    private MatchTimeline timeline;
    private GameLayout layout;
    private bool showing;
    private int shownForMatch = -1;

    public bool IsOpen => showing;

    private void OnEnable()
    {
        panel = GetComponent<PanelRenderer>();
        panel.RegisterUIReloadCallback(OnUIReload);
    }

    private void OnDisable()
    {
        panel.UnregisterUIReloadCallback(OnUIReload);
        if (again != null)
            again.clicked -= OnAgain;
    }

    private void OnUIReload(PanelRenderer renderer, VisualElement root, int version)
    {
        if (again != null)
            again.clicked -= OnAgain;
        screen = root.Q<VisualElement>("end-screen");
        card = root.Q<VisualElement>("end-card");
        title = root.Q<Label>("end-title");
        result = root.Q<Label>("end-result");
        winners = root.Q<VisualElement>("end-winners");
        rolesTitle = root.Q<Label>("end-roles-title");
        roles = root.Q<ScrollView>("end-roles");
        again = root.Q<Button>("end-again");
        if (screen == null || card == null || title == null || result == null || winners == null
            || rolesTitle == null || roles == null || again == null)
        {
            screen = null;
            Debug.LogError("End screen elements were not found.", this);
            return;
        }
        if (card.Q<SnowCap>() == null)
        {
            var snow = new SnowCap();
            snow.AddToClassList("pg-snow-cap");
            snow.pickingMode = PickingMode.Ignore;
            card.Insert(0, snow);
        }
        rolesTitle.SetBinding(nameof(Label.text), new LocalizedString(TableName, "end.roles"));
        again.clicked += OnAgain;
        RefreshAgain();
        tint.SetRoots(card);
        if (showing && timeline != null && timeline.Match != null)
            Fill();
        else
            screen.AddToClassList(HiddenClass);
    }

    private void Update()
    {
        if (screen == null || !Application.isPlaying)
            return;
        if (layout == null)
            layout = FindAnyObjectByType<GameLayout>();
        if (timeline == null)
            timeline = FindAnyObjectByType<MatchTimeline>();
        if (timeline == null || layout == null)
            return;

        bool ended = timeline.Winner != MatchWinner.None && timeline.Match != null;
        if (showing && !ended)
            Hide();
        else if (!showing && ended && shownForMatch != timeline.MatchNumber && ReadyToShow())
        {
            shownForMatch = timeline.MatchNumber;
            Show();
        }
        tint.Apply(layout.TimeOfDay);
    }

    // After the match ended: the last faint or jump is over and its role reveal has been seen.
    private bool ReadyToShow()
    {
        float waited = Time.time - timeline.EndedAt;
        if (waited < MinWait)
            return false;
        if (waited >= MaxWait)
            return true;
        if (timeline.RevealsPending || GameLayout.RoleDialogOpen)
            return false;
        foreach (PenguinRunner runner in layout.Runners)
            if (runner != null && runner.Current != PenguinRunner.State.Idle
                && runner.Current != PenguinRunner.State.Inside && runner.Current != PenguinRunner.State.Down)
                return false;
        return true;
    }

    private static RoomSessionManager LiveRoom
    {
        get
        {
            var manager = RoomSessionManager.Instance;
            return manager != null && manager.Profiles.IsConnected && manager.Profiles.Roster.IsLocked ? manager : null;
        }
    }

    private bool returning;

    // Play again (local preview), Back to lobby (live host) or Waiting for the host (live, others).
    private void RefreshAgain()
    {
        var room = LiveRoom;
        bool host = room != null && room.ActiveSession != null && room.ActiveSession.IsHost;
        string key = room == null ? "end.again" : host ? "end.lobby" : "end.waiting_host";
        again.SetBinding(nameof(Button.text), new LocalizedString(TableName, key));
        again.SetEnabled(room == null || host && !returning);
    }

    private void Show()
    {
        showing = true;
        returning = false;
        RefreshAgain();
        Fill();
        screen.RemoveFromClassList(HiddenClass);
    }

    private void Hide()
    {
        showing = false;
        screen.AddToClassList(HiddenClass);
    }

    private void OnAgain()
    {
        var room = LiveRoom;
        if (room != null)
        {
            if (returning || room.ActiveSession == null || !room.ActiveSession.IsHost)
                return;
            returning = true;
            RefreshAgain();
            try
            {
                room.ReturnToLobby();
            }
            catch (System.Exception exception)
            {
                Debug.LogException(exception, this);
                returning = false;
                RefreshAgain();
            }
            return;
        }
        Hide();
        if (layout != null)
            layout.Rebuild();
        if (timeline != null)
            timeline.Restart();
    }

    private void Fill()
    {
        MatchState match = timeline.Match;
        MatchWinner winner = timeline.Winner;
        title.SetBinding(nameof(Label.text), new LocalizedString(TableName,
            "end.title." + winner.ToString().ToLowerInvariant()));

        int local = layout.LocalSlot;
        bool known = local >= 0 && local < match.Count;
        bool won = known && MatchRules.Wins(match, local, winner);
        result.EnableInClassList("end-hidden", !known);
        result.EnableInClassList("end-result-won", won);
        result.EnableInClassList("end-result-lost", known && !won);
        if (known)
            result.SetBinding(nameof(Label.text), new LocalizedString(TableName, won ? "end.you_won" : "end.you_lost"));

        winners.Clear();
        roles.Clear();
        for (int i = 0; i < match.Count; i++)
        {
            bool wins = MatchRules.Wins(match, i, winner);
            if (wins)
                winners.Add(WinnerTile(i, match[i].Role));
            roles.Add(Row(i, match[i], wins));
        }
        winners.EnableInClassList("end-hidden", winners.childCount == 0);
        // New side colors and chips: the night tint must read them again.
        tint.Forget(card);
    }

    private VisualElement WinnerTile(int slot, DealtRole role)
    {
        var tile = new VisualElement();
        tile.AddToClassList("end-winner");
        tile.AddToClassList("end-" + SideName(role.Side));
        tile.pickingMode = PickingMode.Ignore;

        var stage = new VisualElement();
        stage.AddToClassList("end-stage");
        var spot = new VisualElement();
        spot.AddToClassList("end-spot");
        stage.Add(spot);
        LobbyColor color = layout.SlotColor(slot);
        if (layout.CharacterArt != null && layout.OutfitArt != null)
        {
            var body = new VisualElement();
            body.AddToClassList("end-penguin");
            body.style.backgroundImage = new StyleBackground(layout.CharacterArt);
            var clothes = new VisualElement();
            clothes.AddToClassList("end-penguin");
            clothes.style.backgroundImage = new StyleBackground(layout.OutfitArt);
            clothes.style.unityBackgroundImageTintColor = GameLayout.PlayerColor(color);
            stage.Add(body);
            stage.Add(clothes);
        }
        tile.Add(stage);
        tile.Add(NameTag(slot, color));
        var roleName = new Label();
        roleName.AddToClassList("end-winner-role");
        roleName.SetBinding(nameof(Label.text), new LocalizedString(TableName, "role." + MatchRoles.Key(role.Role)));
        tile.Add(roleName);
        return tile;
    }

    private VisualElement Row(int slot, PlayerState player, bool wins)
    {
        DealtRole role = player.Role;
        var row = new VisualElement();
        row.AddToClassList("end-row");
        row.AddToClassList("end-" + SideName(role.Side));
        row.EnableInClassList("end-row-out", !player.IsIn);

        LobbyColor color = layout.SlotColor(slot);
        var badge = new PenguinBadge(GameLayout.PlayerColor(color));
        badge.AddToClassList("end-badge");
        row.Add(badge);
        row.Add(NameTag(slot, color));

        var roleBox = new VisualElement();
        roleBox.AddToClassList("end-row-role");
        roleBox.pickingMode = PickingMode.Ignore;
        var roleName = new Label();
        roleName.AddToClassList("end-role-name");
        roleName.SetBinding(nameof(Label.text), new LocalizedString(TableName, "role." + MatchRoles.Key(role.Role)));
        roleBox.Add(roleName);
        // A Fool never learned it: the role it believed it had.
        if (role.Seen != role.Role)
        {
            var seenRow = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            var seenWord = new Label();
            seenWord.AddToClassList("end-role-seen");
            seenWord.SetBinding(nameof(Label.text), new LocalizedString(TableName, "end.believed"));
            var seenRole = new Label();
            seenRole.AddToClassList("end-role-seen");
            seenRole.style.marginLeft = 4;
            seenRole.SetBinding(nameof(Label.text), new LocalizedString(TableName, "role." + MatchRoles.Key(role.Seen)));
            seenRow.Add(seenWord);
            seenRow.Add(seenRole);
            roleBox.Add(seenRow);
        }
        row.Add(roleBox);

        var status = new Label();
        status.AddToClassList("end-status");
        status.SetBinding(nameof(Label.text), new LocalizedString(TableName, "end.status." + StatusKey(player)));
        row.Add(status);

        var side = new Label();
        side.AddToClassList("end-side");
        side.SetBinding(nameof(Label.text), new LocalizedString(TableName, "help.side." + SideName(role.Side)));
        row.Add(side);

        var mark = new Label();
        mark.AddToClassList("end-won");
        mark.EnableInClassList("end-won-empty", !wins);
        if (wins)
            mark.SetBinding(nameof(Label.text), new LocalizedString(TableName, "end.won"));
        row.Add(mark);
        return row;
    }

    private Label NameTag(int slot, LobbyColor color)
    {
        var tag = new Label { enableRichText = false, text = layout.SlotName(slot) };
        tag.AddToClassList("end-tag");
        tag.AddToClassList("chat-tag-" + color.ToString().ToLowerInvariant());
        return tag;
    }

    private static string SideName(MatchSide side) => side.ToString().ToLowerInvariant();

    private static string StatusKey(PlayerState player) => player.Out switch
    {
        OutCause.Blow => "blow",
        OutCause.Poison => "poison",
        OutCause.Hunger => "hunger",
        OutCause.Vote => "vote",
        OutCause.Left => "left",
        _ => "in",
    };
}

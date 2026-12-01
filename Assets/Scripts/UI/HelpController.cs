using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.UIElements;

// How to play (Common/Help.uxml, instanced in MainMenu, Lobby and Game): the round "?" key in the
// bottom-right corner opens every rule in tabs (overview, night, day, fish, roles, winning: each page
// opens with a lead sentence, then short "you" rules led by a bold keyword). On the Game screen only
// (where the HUD's player card "hud-self" exists), clicking the player card opens the local player's
// own role card (side, goal, night ability; a Fool sees its believed role). The match keeps running
// underneath; world clicks are blocked while either is open (GameLayout.WorldInputBlocked). Closed by
// X, a click outside the window, or Escape. With a GameLayout in the scene both windows follow the
// day-night cycle like the chat (SurfaceTint: surfaces only, text stays readable).
[RequireComponent(typeof(PanelRenderer))]
public sealed class HelpController : MonoBehaviour
{
    private const string TableName = "Game";
    private const string HiddenClass = "help-hidden";

    private enum Tab { Overview, Night, Day, Fish, Roles, Win }
    private static readonly string[] TabKeys = { "overview", "night", "day", "fish", "roles", "win" };
    // Rules after each page's lead (help.<tab>.lead, then help.<tab>.1..n); the roles page lists roles.
    private static readonly int[] LineCounts = { 4, 6, 5, 7, 0, 5 };

    private PanelRenderer panel;
    private VisualElement overlay;
    private VisualElement dialog;
    private VisualElement rolePopup;
    private VisualElement roleCard;
    private VisualElement roleBadgeSlot;
    private Label roleName;
    private Label roleSide;
    private Label roleGoal;
    private Label roleText;
    private Label roleForm;
    private VisualElement tabs;
    private ScrollView body;
    private VisualElement playerCard;
    private Button open;
    private Button close;
    private GameHudController hud;
    private GameLayout layout;
    private bool layoutSearched;
    private bool isOpen;
    private readonly SurfaceTint tint = new SurfaceTint();
    private Tab tab = Tab.Overview;

    private void OnEnable()
    {
        panel = GetComponent<PanelRenderer>();
        panel.RegisterUIReloadCallback(OnUIReload);
    }

    private void OnDisable()
    {
        panel.UnregisterUIReloadCallback(OnUIReload);
        Unregister();
        SetOpen(false);
    }

    private void OnUIReload(PanelRenderer renderer, VisualElement root, int version)
    {
        Unregister();
        overlay = root.Q<VisualElement>("help-overlay");
        dialog = root.Q<VisualElement>("help-dialog");
        rolePopup = root.Q<VisualElement>("role-popup");
        roleCard = root.Q<VisualElement>("role-card");
        roleBadgeSlot = root.Q<VisualElement>("role-card-badge");
        roleName = root.Q<Label>("role-card-name");
        roleSide = root.Q<Label>("role-card-side");
        roleGoal = root.Q<Label>("role-card-goal");
        roleText = root.Q<Label>("role-card-text");
        roleForm = root.Q<Label>("role-card-form");
        tabs = root.Q<VisualElement>("help-tabs");
        body = root.Q<ScrollView>("help-body");
        playerCard = root.Q<VisualElement>("hud-self"); // Game only
        open = root.Q<Button>("help-open");
        close = root.Q<Button>("help-close");
        var title = root.Q<Label>("help-title");
        if (overlay == null || dialog == null || rolePopup == null || roleCard == null || roleBadgeSlot == null
            || roleName == null || roleSide == null || roleGoal == null || roleText == null || roleForm == null || tabs == null
            || body == null || open == null || close == null || title == null)
        {
            overlay = null;
            Debug.LogError("Help UI elements were not found.", this);
            return;
        }

        title.SetBinding(nameof(Label.text), new LocalizedString(TableName, "help.title"));
        AddSnowCap(dialog);
        AddSnowCap(roleCard);
        tabs.Clear();
        for (int i = 0; i < TabKeys.Length; i++)
        {
            var page = (Tab)i;
            var key = new Button(() => ShowTab(page)) { name = "help-tab-" + TabKeys[i] };
            key.AddToClassList("pg-key");
            key.AddToClassList("help-tab");
            key.SetBinding(nameof(Button.text), new LocalizedString(TableName, "help.tab." + TabKeys[i]));
            tabs.Add(key);
        }

        open.clicked += OpenHelp;
        close.clicked += CloseAll;
        overlay.RegisterCallback<PointerDownEvent>(OnOverlayDown);
        rolePopup.RegisterCallback<PointerDownEvent>(OnRolePopupDown);
        if (playerCard != null)
        {
            playerCard.pickingMode = PickingMode.Position;
            playerCard.RegisterCallback<ClickEvent>(OnPlayerCardClick);
        }
        tint.SetRoots(dialog, roleCard);
        CloseAll();
    }

    private static void AddSnowCap(VisualElement slab)
    {
        if (slab.Q<SnowCap>() != null)
            return;
        var snow = new SnowCap();
        snow.AddToClassList("pg-snow-cap");
        slab.Add(snow);
    }

    private void Unregister()
    {
        if (open != null)
            open.clicked -= OpenHelp;
        if (close != null)
            close.clicked -= CloseAll;
        overlay?.UnregisterCallback<PointerDownEvent>(OnOverlayDown);
        rolePopup?.UnregisterCallback<PointerDownEvent>(OnRolePopupDown);
        playerCard?.UnregisterCallback<ClickEvent>(OnPlayerCardClick);
    }

    private void Update()
    {
        if (overlay == null)
            return;
        // Only the Game scene has a day-night cycle; menus never tint.
        if (!layoutSearched)
        {
            layout = FindFirstObjectByType<GameLayout>();
            layoutSearched = true;
        }
        if (layout != null)
            tint.Apply(layout.TimeOfDay);
        if (!isOpen)
            return;
        var keyboard = Keyboard.current;
        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            CloseAll();
    }

    private void OpenHelp()
    {
        rolePopup.AddToClassList(HiddenClass);
        overlay.RemoveFromClassList(HiddenClass);
        SetOpen(true);
        ShowTab(tab);
    }

    private void CloseAll()
    {
        overlay?.AddToClassList(HiddenClass);
        rolePopup?.AddToClassList(HiddenClass);
        SetOpen(false);
    }

    private void SetOpen(bool value)
    {
        isOpen = value;
        GameLayout.WorldInputBlocked = value;
    }

    // A press on the dimmed backdrop (not inside the window) closes it.
    private void OnOverlayDown(PointerDownEvent evt)
    {
        if (evt.target == overlay)
            CloseAll();
    }

    private void OnRolePopupDown(PointerDownEvent evt) => CloseAll();

    private void OnPlayerCardClick(ClickEvent evt)
    {
        if (hud == null)
            hud = GetComponent<GameHudController>();
        if (hud == null)
            return;
        overlay.AddToClassList(HiddenClass);
        FillRole(hud.Role, hud.TraitorForm, hud.PlayerColor);
        rolePopup.RemoveFromClassList(HiddenClass);
        SetOpen(true);
    }

    private void FillRole(MatchRole role, bool traitorForm, LobbyColor color)
    {
        string key = MatchRoles.Key(role);
        roleBadgeSlot.Clear();
        var badge = new PenguinBadge(GameLayout.PlayerColor(color));
        badge.style.flexGrow = 1;
        roleBadgeSlot.Add(badge);
        roleName.SetBinding(nameof(Label.text), new LocalizedString(TableName, "role." + key));
        var side = MatchRoles.Side(role, traitorForm);
        SetSide(roleSide, side);
        roleGoal.SetBinding(nameof(Label.text), new LocalizedString(TableName, GoalKey(role, side)));
        roleText.SetBinding(nameof(Label.text), new LocalizedString(TableName, "help.role." + key));
        roleForm.EnableInClassList(HiddenClass, !traitorForm);
        if (traitorForm)
            roleForm.SetBinding(nameof(Label.text), new LocalizedString(TableName, "help.traitor_form_self"));
    }

    // One-line goal on the role card: the side's win, or staying in for the Survivor and the Thief.
    private static string GoalKey(MatchRole role, MatchSide side) => role switch
    {
        MatchRole.Hunter => "help.goal.hunter",
        MatchRole.Survivor or MatchRole.Thief => "help.goal.survive",
        _ => side == MatchSide.Traitor ? "help.goal.traitor" : "help.goal.innocent",
    };

    private static void SetSide(Label chip, MatchSide side)
    {
        string name = side.ToString().ToLowerInvariant();
        chip.RemoveFromClassList("role-side-innocent");
        chip.RemoveFromClassList("role-side-traitor");
        chip.RemoveFromClassList("role-side-neutral");
        chip.AddToClassList("role-side");
        chip.AddToClassList("role-side-" + name);
        chip.SetBinding(nameof(Label.text), new LocalizedString(TableName, "help.side." + name));
    }

    private void ShowTab(Tab page)
    {
        tab = page;
        for (int i = 0; i < tabs.childCount; i++)
            tabs[i].EnableInClassList("pg-key-primary", i == (int)page);
        body.Clear();
        string key = TabKeys[(int)page];
        var lead = Text($"help.{key}.lead");
        lead.AddToClassList("help-lead");
        body.Add(lead);
        if (page == Tab.Roles)
        {
            AddGroup(new[] { MatchSide.Innocent }, MatchRoles.Innocent, null);
            AddGroup(new[] { MatchSide.Innocent, MatchSide.Traitor }, MatchRoles.Either, "help.traitor_form");
            AddGroup(new[] { MatchSide.Traitor }, MatchRoles.Traitor, null);
            AddGroup(new[] { MatchSide.Neutral }, MatchRoles.Neutral, null);
        }
        else
        {
            for (int i = 1; i <= LineCounts[(int)page]; i++)
                AddLine($"help.{key}.{i}");
        }
        body.scrollOffset = Vector2.zero;
    }

    private void AddLine(string key)
    {
        var row = new VisualElement();
        row.AddToClassList("help-line");
        var dot = new VisualElement();
        dot.AddToClassList("help-dot");
        row.Add(dot);
        row.Add(Text(key));
        body.Add(row);
    }

    // Group heading in the side colors (green, red, grey), so it never looks like a wooden role sign;
    // the innocent-or-traitor group shows both: [Innocent] or [Traitor].
    private void AddGroup(MatchSide[] sides, MatchRole[] roles, string noteKey)
    {
        var title = new VisualElement();
        title.AddToClassList("help-group");
        for (int i = 0; i < sides.Length; i++)
        {
            if (i > 0)
            {
                var or = Text("help.or");
                or.AddToClassList("help-group-or");
                title.Add(or);
            }
            var chip = new Label();
            chip.AddToClassList("help-group-chip");
            SetSide(chip, sides[i]);
            title.Add(chip);
        }
        body.Add(title);
        if (noteKey != null)
        {
            var note = Text(noteKey);
            note.AddToClassList("help-group-note");
            body.Add(note);
        }
        foreach (var role in roles)
        {
            string key = MatchRoles.Key(role);
            var row = new VisualElement();
            row.AddToClassList("help-role");
            var chip = new Label();
            chip.AddToClassList("pg-sign");
            chip.AddToClassList("role-chip");
            chip.SetBinding(nameof(Label.text), new LocalizedString(TableName, "role." + key));
            row.Add(chip);
            row.Add(Text("help.role." + key));
            body.Add(row);
        }
    }

    private static Label Text(string key)
    {
        var label = new Label();
        label.AddToClassList("help-text");
        label.SetBinding(nameof(Label.text), new LocalizedString(TableName, key));
        return label;
    }
}

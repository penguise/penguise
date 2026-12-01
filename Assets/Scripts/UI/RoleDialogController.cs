using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.UIElements;

// Role dialog (Game/RoleDialog.uxml, instanced in Chat.uxml beside the HUD): an ice slab with a sign on top
// saying what it is about, the role's name, the penguin (the real character art in the player's outfit
// color) standing on a round spotlight in its side's color, and the side underneath.
// - Own role: shown while getting ready, as soon as the role is known (MatchTimeline.LocalRole: a Fool sees
//   its believed role), with the goal, the night ability and, for a traitor form, its extra line. Closes
//   with its key or when getting ready ends. Clicking the HUD's player card ("hud-self") opens it again at
//   any time; opened that way it stays until closed.
// - Out player (MatchTimeline.RoleRevealed: voted out, or fainted at night): the player's name tag and the
//   role everyone now sees, once the jump is over or the fainted penguin lies down. Several reveals queue;
//   each closes with its key or after RevealSeconds.
// Escape or a click outside the slab also closes it.
// World clicks are blocked while it is open (GameLayout.RoleDialogOpen). Follows the day-night tint like
// the HUD (surfaces only; text, keys and the penguin keep their colors).
[RequireComponent(typeof(PanelRenderer))]
public sealed class RoleDialogController : MonoBehaviour
{
    private const string TableName = "Game";
    private const string HiddenClass = "role-dialog-hidden";
    private const string TextHiddenClass = "role-dialog-text-hidden";
    // An out player's reveal (user requirement: 3 s, after the faint or the jump).
    public const float RevealSeconds = 3f;

    private struct Entry
    {
        public bool Own;
        public bool Manual;
        public int Slot;
        public DealtRole Role;
        public MatchTimeline.RevealKind Kind;
    }

    private PanelRenderer panel;
    private VisualElement dialog;
    private VisualElement card;
    private Label title;
    private Label roleName;
    private VisualElement penguin;
    private VisualElement outfit;
    private Label player;
    private Label side;
    private Label goal;
    private Label ability;
    private Label form;
    private Button ok;
    private VisualElement playerCard;
    private readonly SurfaceTint tint = new SurfaceTint();

    private MatchTimeline timeline;
    private GameLayout layout;
    private readonly Queue<Entry> queue = new Queue<Entry>();
    private bool showing;
    private Entry current;
    private float shownAt;
    private int ownShownForMatch;

    public bool IsOpen => showing;

    private void OnEnable()
    {
        panel = GetComponent<PanelRenderer>();
        panel.RegisterUIReloadCallback(OnUIReload);
    }

    private void OnDisable()
    {
        panel.UnregisterUIReloadCallback(OnUIReload);
        Unregister();
        if (timeline != null)
            timeline.RoleRevealed -= OnRoleRevealed;
        timeline = null;
        GameLayout.RoleDialogOpen = false;
    }

    private void Unregister()
    {
        if (ok != null)
            ok.clicked -= Close;
        dialog?.UnregisterCallback<PointerDownEvent>(OnBackdropDown);
        playerCard?.UnregisterCallback<ClickEvent>(OnPlayerCardClick);
    }

    private void OnUIReload(PanelRenderer renderer, VisualElement root, int version)
    {
        Unregister();
        dialog = root.Q<VisualElement>("role-dialog");
        card = root.Q<VisualElement>("role-dialog-card");
        title = root.Q<Label>("role-dialog-title");
        roleName = root.Q<Label>("role-dialog-role");
        penguin = root.Q<VisualElement>("role-dialog-penguin");
        outfit = root.Q<VisualElement>("role-dialog-outfit");
        player = root.Q<Label>("role-dialog-player");
        side = root.Q<Label>("role-dialog-side");
        goal = root.Q<Label>("role-dialog-goal");
        ability = root.Q<Label>("role-dialog-ability");
        form = root.Q<Label>("role-dialog-form");
        ok = root.Q<Button>("role-dialog-ok");
        if (dialog == null || card == null || title == null || roleName == null || penguin == null || outfit == null
            || player == null || side == null || goal == null || ability == null || form == null || ok == null)
        {
            dialog = null;
            Debug.LogError("Role dialog elements were not found.", this);
            return;
        }
        if (card.Q<SnowCap>() == null)
        {
            var snow = new SnowCap();
            snow.AddToClassList("pg-snow-cap");
            snow.pickingMode = PickingMode.Ignore;
            card.Insert(0, snow);
        }
        ok.SetBinding(nameof(Button.text), new LocalizedString(TableName, "role_dialog.ok"));
        ok.clicked += Close;
        dialog.RegisterCallback<PointerDownEvent>(OnBackdropDown);
        playerCard = root.Q<VisualElement>("hud-self");
        if (playerCard != null)
        {
            playerCard.pickingMode = PickingMode.Position;
            playerCard.RegisterCallback<ClickEvent>(OnPlayerCardClick);
        }
        tint.SetRoots(card);
        if (showing)
            Fill(current);
        else
            dialog.AddToClassList(HiddenClass);
    }

    private void Update()
    {
        if (dialog == null || !Application.isPlaying)
            return;
        if (layout == null)
            layout = FindFirstObjectByType<GameLayout>();
        if (timeline == null)
        {
            timeline = FindFirstObjectByType<MatchTimeline>();
            if (timeline != null)
                timeline.RoleRevealed += OnRoleRevealed;
        }
        if (timeline == null || layout == null)
            return;

        // Own role: once per match, while getting ready.
        bool ready = timeline.CurrentStep == MatchTimeline.Step.GetReady;
        DealtRole? own = timeline.LocalRole;
        if (ready && own.HasValue && ownShownForMatch != timeline.MatchNumber)
        {
            ownShownForMatch = timeline.MatchNumber;
            if (showing && !current.Own)
                queue.Enqueue(current);
            Show(new Entry { Own = true, Slot = layout.LocalSlot, Role = own.Value });
        }

        if (showing)
        {
            bool expired = current.Manual ? false
                : current.Own ? !ready : Time.unscaledTime - shownAt >= RevealSeconds;
            var keyboard = Keyboard.current;
            if (expired || keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
                Close();
        }
        else if (queue.Count > 0)
            Show(queue.Dequeue());

        tint.Apply(layout.TimeOfDay);
    }

    // The player card: the own role again, whenever the player wants it.
    private void OnPlayerCardClick(ClickEvent evt)
    {
        DealtRole? own = timeline != null ? timeline.LocalRole : null;
        if (!own.HasValue || layout == null || showing && current.Own)
            return;
        if (showing)
            queue.Enqueue(current);
        Show(new Entry { Own = true, Manual = true, Slot = layout.LocalSlot, Role = own.Value });
    }

    // A press on the dimmed backdrop (not on the slab) closes the dialog.
    private void OnBackdropDown(PointerDownEvent evt)
    {
        if (evt.target == dialog)
            Close();
    }

    private void OnRoleRevealed(int slot, DealtRole role, MatchTimeline.RevealKind kind)
    {
        var entry = new Entry { Slot = slot, Role = role, Kind = kind };
        if (showing)
            queue.Enqueue(entry);
        else
            Show(entry);
    }

    private void Show(Entry entry)
    {
        current = entry;
        showing = true;
        shownAt = Time.unscaledTime;
        GameLayout.RoleDialogOpen = true;
        Fill(entry);
        dialog.RemoveFromClassList(HiddenClass);
    }

    private void Close()
    {
        if (!showing)
            return;
        showing = false;
        dialog?.AddToClassList(HiddenClass);
        GameLayout.RoleDialogOpen = false;
        if (queue.Count > 0)
            Show(queue.Dequeue());
    }

    private void Fill(Entry entry)
    {
        DealtRole role = entry.Role;
        MatchSide roleSide = role.Side;
        string sideName = roleSide.ToString().ToLowerInvariant();
        string key = MatchRoles.Key(role.Role);

        title.SetBinding(nameof(Label.text), new LocalizedString(TableName, entry.Own ? "role_dialog.title.own"
            : entry.Kind == MatchTimeline.RevealKind.VotedOut ? "role_dialog.title.voted_out" : "role_dialog.title.fainted"));
        roleName.SetBinding(nameof(Label.text), new LocalizedString(TableName, "role." + key));
        card.RemoveFromClassList("role-dialog-innocent");
        card.RemoveFromClassList("role-dialog-traitor");
        card.RemoveFromClassList("role-dialog-neutral");
        card.AddToClassList("role-dialog-" + sideName);
        // The side colors (and the name tag's) just changed: the night tint must read them again.
        tint.Forget(card);
        side.SetBinding(nameof(Label.text), new LocalizedString(TableName, "help.side." + sideName));

        LobbyColor color = layout != null ? layout.SlotColor(entry.Slot) : (LobbyColor)0;
        if (layout != null && layout.CharacterArt != null && layout.OutfitArt != null)
        {
            penguin.style.backgroundImage = new StyleBackground(layout.CharacterArt);
            outfit.style.backgroundImage = new StyleBackground(layout.OutfitArt);
            outfit.style.unityBackgroundImageTintColor = GameLayout.PlayerColor(color);
        }

        // An out player's name tag in its color; the own dialog needs none.
        player.enableRichText = false;
        player.EnableInClassList(TextHiddenClass, entry.Own);
        foreach (LobbyColor tag in System.Enum.GetValues(typeof(LobbyColor)))
            player.RemoveFromClassList("chat-tag-" + tag.ToString().ToLowerInvariant());
        if (!entry.Own)
        {
            player.text = layout != null ? layout.SlotName(entry.Slot) : string.Empty;
            player.AddToClassList("chat-tag-" + color.ToString().ToLowerInvariant());
        }

        // Own role only: what to aim for and what to do at night.
        goal.EnableInClassList(TextHiddenClass, !entry.Own);
        ability.EnableInClassList(TextHiddenClass, !entry.Own);
        form.EnableInClassList(TextHiddenClass, !entry.Own || !role.TraitorForm);
        if (entry.Own)
        {
            goal.SetBinding(nameof(Label.text), new LocalizedString(TableName, HelpController.GoalKey(role.Role, roleSide)));
            ability.SetBinding(nameof(Label.text), new LocalizedString(TableName, "help.role." + key));
            if (role.TraitorForm)
                form.SetBinding(nameof(Label.text), new LocalizedString(TableName, "help.traitor_form_self"));
        }
    }
}

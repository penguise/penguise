using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.UIElements;

// Match chat panel: sends through MatchChat (host-validated, relayed to every participant) and shows
// the shared history; authors' names and colors come from the match roster. Without a live
// connection (e.g. Game opened directly in the Editor) it uses the local preview match's PreviewChat (the
// local player and LLM players, names and colors from the layout's slots), else it stays read-only.
[RequireComponent(typeof(PanelRenderer))]
public sealed class ChatPanelController : MonoBehaviour
{
    private const string TableName = "Game";
    private const string HiddenClass = "chat-hidden";
    private readonly LocalizedString placeholder = new LocalizedString(TableName, "chat.placeholder");
    private readonly LocalizedString statusText = new LocalizedString();
    private PanelRenderer panel;
    private TextField input;
    private Button send;
    private ScrollView messages;
    private Label empty;
    private Label status;
    private string placeholderText = string.Empty;
    private MatchChat chat;
    private PreviewChat preview;
    // The panel follows the scene's day-night light (DayNightCycle.InterfaceTint); SurfaceTint darkens
    // its surfaces only, so text keeps its color and stays readable at night.
    private VisualElement chatPanel;
    private GameLayout layout;
    private readonly SurfaceTint tint = new SurfaceTint();

    private void OnEnable()
    {
        panel = GetComponent<PanelRenderer>();
        var manager = Application.isPlaying ? RoomSessionManager.Instance : null;
        if (manager != null && manager.Profiles.IsConnected)
        {
            chat = manager.Chat;
            chat.MessageAdded += OnMessageAdded;
            chat.Cleared += RenderHistory;
            chat.SendRejected += ShowStatus;
        }
        panel.RegisterUIReloadCallback(OnUIReload);
        placeholder.StringChanged += UpdatePlaceholder;
        statusText.StringChanged += UpdateStatus;
    }

    private void OnUIReload(PanelRenderer renderer, VisualElement root, int version)
    {
        UnregisterInputCallbacks();
        var title = root.Q<Label>("chat-title");
        empty = root.Q<Label>("chat-empty");
        status = root.Q<Label>("chat-status");
        messages = root.Q<ScrollView>("chat-messages");
        send = root.Q<Button>("chat-send-button");
        input = root.Q<TextField>("chat-input");
        if (title == null || empty == null || status == null || messages == null || send == null || input == null)
        {
            Debug.LogError("Chat UI elements were not found.", this);
            return;
        }
        chatPanel = root.Q<VisualElement>("chat-panel");
        if (chatPanel != null && chatPanel.Q<SnowCap>() == null)
        {
            var snow = new SnowCap();
            snow.AddToClassList("chat-snow-cap");
            chatPanel.Add(snow);
        }
        tint.SetRoots(chatPanel);
        ApplyDayNight();
        title.SetBinding(nameof(Label.text), new LocalizedString(TableName, "chat.title"));
        empty.SetBinding(nameof(Label.text), new LocalizedString(TableName, "chat.empty"));
        send.SetBinding(nameof(Button.text), new LocalizedString(TableName, "chat.send"));
        input.maxLength = ChatRules.MaxLength;
        input.Query<TextElement>().ForEach(element => element.enableRichText = false);
        input.textEdition.placeholder = placeholderText;
        input.RegisterValueChangedCallback(OnInputChanged);
        input.RegisterCallback<KeyDownEvent>(OnInputKeyDown, TrickleDown.TrickleDown);
        send.clicked += Submit;
        // The Send key never takes the focus: after a click the player keeps typing in the input.
        send.focusable = false;
        HideStatus();
        RenderHistory();
        UpdateSendButton();
    }

    private void Update()
    {
        ApplyDayNight();
        if (chat == null && preview != PreviewChat.Active)
            BindPreview(PreviewChat.Active);
        // A player who goes out loses the chat (MatchChat.IsAvailable) without typing anything.
        if (send != null && input != null)
            UpdateSendButton();
    }

    private void BindPreview(PreviewChat next)
    {
        if (preview != null)
        {
            preview.MessageAdded -= OnMessageAdded;
            preview.Cleared -= RenderHistory;
        }
        preview = next;
        if (preview != null)
        {
            preview.MessageAdded += OnMessageAdded;
            preview.Cleared += RenderHistory;
        }
        RenderHistory();
        if (send != null && input != null)
            UpdateSendButton();
    }

    // Dims the panel's surfaces with the time of day; nothing at all in full daylight.
    private void ApplyDayNight()
    {
        if (chatPanel == null)
            return;
        if (layout == null)
            layout = FindFirstObjectByType<GameLayout>();
        tint.Apply(layout != null ? layout.TimeOfDay : DayNightCycle.Noon);
    }

    private void OnInputChanged(ChangeEvent<string> change)
    {
        HideStatus();
        UpdateSendButton();
    }

    private void UpdateSendButton() => send.SetEnabled((chat != null ? chat.IsAvailable : preview != null && preview.IsAvailable)
        && !string.IsNullOrWhiteSpace(input.value));

    // Enter sends. The key comes as two KeyDown events (the key, then its newline character); both stop
    // here, or the field's own Enter handling ends the edit and drops the focus.
    private void OnInputKeyDown(KeyDownEvent evt)
    {
        bool key = evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter;
        if (!key && evt.character != (char)10 && evt.character != (char)13)
            return;
        if (key)
            Submit();
        evt.StopImmediatePropagation();
    }

    private void Submit()
    {
        if ((chat == null && preview == null) || input == null || string.IsNullOrWhiteSpace(input.value))
            return;
        var result = chat != null ? chat.Send(input.value) : preview.Send(input.value);
        if (result != ChatResult.Accepted)
        {
            // Keep the text so the player can fix or resend it.
            ShowStatus(result);
            return;
        }
        input.value = string.Empty;
        KeepTyping();
    }

    // Focus back on the input, also once the current event is over (a click or Enter may move it afterwards).
    private void KeepTyping()
    {
        input.Focus();
        input.schedule.Execute(() =>
        {
            if (input.panel != null && input.enabledInHierarchy)
                input.Focus();
        });
    }

    private void OnMessageAdded(ChatMessage message)
    {
        if (messages == null)
            return;
        AddMessage(message);
        // Bounded history: drop the oldest rows (the empty hint is the first child).
        while (messages.contentContainer.childCount > MatchChat.MaxHistory + 1)
            messages.contentContainer.RemoveAt(1);
    }

    private void RenderHistory()
    {
        if (messages == null || (chat == null && preview == null))
            return;
        while (messages.contentContainer.childCount > 1)
            messages.contentContainer.RemoveAt(1);
        empty.RemoveFromClassList(HiddenClass);
        foreach (var message in chat != null ? chat.Messages : preview.Messages)
            AddMessage(message);
    }

    private void AddMessage(ChatMessage message)
    {
        string authorName;
        LobbyColor authorColor;
        bool self;
        if (chat != null)
        {
            var profiles = RoomSessionManager.Instance.Profiles;
            if (!profiles.Roster.TryGet(message.SenderId, out var author))
                return;
            (authorName, authorColor, self) = (author.Name, author.Color, message.SenderId == profiles.LocalClientId);
        }
        else
        {
            int slot = (int)message.SenderId;
            (authorName, authorColor, self) = (preview.Layout.SlotName(slot), preview.Layout.SlotColor(slot),
                slot == preview.LocalSlot);
        }
        empty.AddToClassList(HiddenClass);
        string color = authorColor.ToString().ToLowerInvariant();

        var row = new VisualElement();
        row.AddToClassList("chat-message");
        row.EnableInClassList("chat-message-self", self);
        var avatar = new PenguinBadge(GameLayout.PlayerColor(authorColor));
        avatar.AddToClassList("chat-message-avatar");
        row.Add(avatar);
        var column = new VisualElement();
        column.AddToClassList("chat-message-body");
        var name = new Label(authorName) { enableRichText = false };
        name.AddToClassList("chat-message-author");
        name.AddToClassList("chat-tag-" + color);
        column.Add(name);
        var body = new Label(message.Text) { enableRichText = false };
        body.AddToClassList("chat-message-text");
        column.Add(body);
        row.Add(column);

        messages.Add(row);
        row.RegisterCallback<GeometryChangedEvent>(ScrollToNewest);
    }

    private void ScrollToNewest(GeometryChangedEvent evt)
    {
        ((VisualElement)evt.target).UnregisterCallback<GeometryChangedEvent>(ScrollToNewest);
        // Next tick, after the scroll range includes the new row: snap to the very bottom.
        messages.schedule.Execute(() => messages.verticalScroller.value = messages.verticalScroller.highValue);
    }

    private void ShowStatus(ChatResult result)
    {
        if (status == null)
            return;
        string key = result switch
        {
            ChatResult.RateLimited => "chat.error.rate_limited",
            ChatResult.Invalid => "chat.error.invalid",
            _ => "chat.error.unavailable",
        };
        statusText.SetReference(TableName, key);
        status.RemoveFromClassList(HiddenClass);
    }

    private void UpdateStatus(string value)
    {
        if (status != null)
            status.text = value;
    }

    private void HideStatus() => status?.AddToClassList(HiddenClass);

    private void UpdatePlaceholder(string value)
    {
        placeholderText = value;
        if (input != null)
            input.textEdition.placeholder = value;
    }

    private void UnregisterInputCallbacks()
    {
        if (input != null)
        {
            input.UnregisterValueChangedCallback(OnInputChanged);
            input.UnregisterCallback<KeyDownEvent>(OnInputKeyDown, TrickleDown.TrickleDown);
        }
        if (send != null)
            send.clicked -= Submit;
    }

    private void OnDisable()
    {
        placeholder.StringChanged -= UpdatePlaceholder;
        statusText.StringChanged -= UpdateStatus;
        if (chat != null)
        {
            chat.MessageAdded -= OnMessageAdded;
            chat.Cleared -= RenderHistory;
            chat.SendRejected -= ShowStatus;
            chat = null;
        }
        if (preview != null)
        {
            preview.MessageAdded -= OnMessageAdded;
            preview.Cleared -= RenderHistory;
            preview = null;
        }
        UnregisterInputCallbacks();
        panel.UnregisterUIReloadCallback(OnUIReload);
    }
}

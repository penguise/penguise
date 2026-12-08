using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Localization.Settings;

// LLM players (Gemini). Two places:
// - Live match, on the host only: the seats the host added in the lobby (LobbyProfiles.AddBot), with the key
//   it entered there (GeminiClient.SetSessionKey). They chat through MatchChat (PostAsBot), vote through
//   MatchFlowService (SubmitBotVote) and pick at night through MatchTimeline.BotPick, exactly like people, so
//   no other player can tell them apart. Clients run nothing here.
// - Local preview (Game opened directly in the Editor, key from the project's .env): every slot but the local
//   one, with a local chat (PreviewChat) the local player can type in.
// Night: each bot still in is asked once when the choose-target step starts; its pick replaces the random bot
// pick, which stays the fallback when no answer comes in time. Day: chat and vote through tools, event-driven
// (the day starts, a new message with a mentioned bot first, ~20 s of silence, a last call ~30 s before the
// vote ends), one call at a time, a cooldown per bot, a debounce after messages, and a typing delay before a
// reply is posted. The first day (get ready) is chat only. Out players are never asked. A failed call never
// stalls the match: the night falls back to the random pick, the day stays silent.
public sealed class LlmPlayers : MonoBehaviour
{
    [Tooltip("Ask Gemini for every other slot's night picks, votes and chat. Off: random night picks, no bot chat or votes.")]
    [SerializeField] private bool useLlm = true;
    [Tooltip("Seconds between two calls for the same bot in the day.")]
    [SerializeField, Min(2f)] private float botCooldown = 10f;
    [Tooltip("Seconds to wait after a chat message before a bot is asked, so bursts are answered in one call.")]
    [SerializeField, Min(0f)] private float debounce = 2.5f;
    [Tooltip("Seconds of chat silence before a quiet bot is asked.")]
    [SerializeField, Min(5f)] private float silenceSeconds = 20f;
    [Tooltip("Seconds before the vote ends when every bot that has not voted gets a last call.")]
    [SerializeField, Min(5f)] private float lastCallSeconds = 30f;
    [Tooltip("At most this many bots are asked to chat on the first day (get ready); each match draws 0 up to it, so bots do not always open the match.")]
    [SerializeField, Range(0, 7)] private int maxGetReadyCalls = 1;

    private const int PriorityNone = 0, PriorityNormal = 1, PriorityMentioned = 2, PriorityLastCall = 3;
    // Seconds between two day calls starting (never two bots at the same moment).
    private const float CallGap = 1f;
    // Day calls in flight at once: a second one starts only when the first has run StallSeconds (an answer
    // usually takes about 1 s), so one hung request never freezes the whole chat.
    private const int MaxDayCalls = 2;
    // Chance that a bot's message makes another (unmentioned) bot answer; a person's always does.
    private const float BotReplyChance = 0.35f;
    // Chance that a bot answers another bot that named it; a person naming it always gets an answer.
    private const float BotMentionChance = 0.6f;
    private const float StallSeconds = 2f;
    // Shortest pause between an answer arriving and its post, when the reading and typing time since the
    // message has already passed.
    private const float MinPostDelay = 0.5f, MaxPostDelay = 1.2f;
    // A failed day call (Gemini busy) keeps the bot's turn: it asks again after RetryDelay, at most MaxRetries
    // times per trigger, so a moment to answer is not lost.
    private const int MaxRetries = 2;
    private const float RetryDelay = 3f;
    // Bots asked as soon as the day starts: 1 or 2, drawn each day.
    private const int MinDayOpeners = 1, MaxDayOpeners = 2;
    // A tone drawn for every day call, so replies do not all sound alike (every bot greeting the match
    // gave them away).
    private static readonly string[] Moods =
    {
        "calm, few words", "a bit impatient", "curious: ask someone something", "joking around",
        "suspicious of someone", "distracted, very short", "chatty", "dry and blunt", "unsure, thinking aloud",
    };
    // The night's calls go out at most a minute after the day's last seconds: 60 s minus the vote result (9 s)
    // and dusk (5 s). Calls in this last part of the day share the minute with every bot's night call.
    private const float NightReserveSeconds = 46f;
    // Typing: a reaction time plus characters per second, so a long reply is never instant.
    private const float ReactionMin = 1.2f, ReactionMax = 2.6f, CharsPerSecond = 7f, MaxTyping = 12f;

    private sealed class Bot
    {
        public int Slot;
        public string Note;
        public BotStyle Style;      // its typing habit, the same all match
        public readonly List<string> Private = new List<string>();
        public NightChoice? Pick;
        public float LastCall = -999f;
        public int Priority;
        public string Trigger;
        public float TriggeredAt;   // when the pending trigger came (the bot "saw" the message then)
        public int Retries;         // failed calls for the pending trigger
        // Its own messages as the model wrote them, by the text actually sent (with the habit and slips), and
        // its "*word" fixes (null): its history shows what it meant, so it never copies its own slips.
        public readonly Dictionary<string, string> Sent = new Dictionary<string, string>();
        public bool Busy;   // a call in flight or a reply still being typed
    }

    private MatchTimeline timeline;
    private GameLayout layout;
    private PreviewChat chat;          // local preview
    private MatchChat liveChat;        // live match (host)
    private MatchFlowService flow;     // live match (host)
    private Bot[] bots;
    private readonly List<string> publicLog = new List<string>();
    private readonly List<(float At, int Match, Action Do)> scheduled = new List<(float, int, Action)>();
    private int matchNumber = -1;
    private MatchTimeline.Step lastStep;
    private int lastRound = -1;
    private readonly List<float> dayCalls = new List<float>();   // start times of the day calls in flight
    private float lastDayCallAt = -999f, lastMessageAt = -999f, lastActivityAt;
    private bool lastCallDone;
    private bool othersSkippedCalled;   // the bots still holding out have been asked since everyone else skipped
    private float reserveFrom = -1f;   // realtime when the day's last NightReserveSeconds began, or -1
    private int getReadyLeft;
    private bool warnedNoKey;

    private static RoomSessionManager LiveManager
    {
        get
        {
            var manager = RoomSessionManager.Instance;
            return manager != null && manager.Profiles.IsConnected ? manager : null;
        }
    }

    private bool Active => chat != null || liveChat != null;

    private bool Enabled => useLlm && GeminiClient.HasKey;

    private void OnEnable()
    {
        timeline = GetComponent<MatchTimeline>();
        if (timeline == null)
            timeline = FindFirstObjectByType<MatchTimeline>();
        layout = FindFirstObjectByType<GameLayout>();
        if (timeline == null || layout == null || !Application.isPlaying)
            return;
        var live = LiveManager;
        if (live != null)
        {
            // Only the host runs LLM players; a client's copy stays idle.
            if (live.Flow == null || !live.Flow.IsHost || live.Chat == null)
                return;
            flow = live.Flow;
            liveChat = live.Chat;
            liveChat.MessageAdded += OnMessageAdded;
        }
        else
        {
            chat = new PreviewChat(layout, CanChat);
            chat.MessageAdded += OnMessageAdded;
            PreviewChat.Activate(chat);
        }
        timeline.BotPick = PickFor;
        timeline.NightResolved += OnNightResolved;
        timeline.MorningCame += OnMorning;
        timeline.VoteClosed += OnVoteClosed;
    }

    private void OnDisable()
    {
        if (chat != null)
        {
            chat.MessageAdded -= OnMessageAdded;
            PreviewChat.Deactivate(chat);
            chat = null;
        }
        if (liveChat != null)
        {
            liveChat.MessageAdded -= OnMessageAdded;
            liveChat = null;
        }
        flow = null;
        if (timeline != null)
        {
            if (timeline.BotPick == (Func<int, NightChoice?>)PickFor)
                timeline.BotPick = null;
            timeline.NightResolved -= OnNightResolved;
            timeline.MorningCame -= OnMorning;
            timeline.VoteClosed -= OnVoteClosed;
        }
        scheduled.Clear();
        matchNumber = -1;
    }

    private MatchState Match => timeline != null ? timeline.Match : null;

    private bool IsIn(int slot) => Match != null && slot >= 0 && slot < Match.Count && Match[slot].IsIn && !layout.IsOut(slot);

    private bool CanChat(int slot) => timeline != null && timeline.Running && IsIn(slot);

    private bool IsBot(int slot) => bots != null && slot >= 0 && slot < bots.Length && bots[slot] != null;

    private static bool Turkish
    {
        get
        {
            var locale = LocalizationSettings.HasSettings ? LocalizationSettings.SelectedLocale : null;
            return locale != null && locale.Identifier.Code.StartsWith("tr", StringComparison.OrdinalIgnoreCase);
        }
    }

    private void Update()
    {
        if (!Active)
            return;
        if (timeline.MatchNumber != matchNumber)
            ResetMatch();
        if (bots == null)
        {
            if (Match != null)
                CreateBots();
            else
                return;
        }
        RunScheduled();
        if (timeline.Winner != MatchWinner.None)
            LogUsage("over");
        if (!timeline.Running)
            return;
        if (timeline.CurrentStep != lastStep || timeline.Round != lastRound)
        {
            lastStep = timeline.CurrentStep;
            lastRound = timeline.Round;
            OnStep(lastStep);
        }
        if (Enabled && (lastStep == MatchTimeline.Step.GetReady || lastStep == MatchTimeline.Step.TalkAndVote))
            ScheduleDay();
    }

    // Requests to Google at the match's start (GeminiClient counts since the page opened), and whether its
    // share was logged: at the end, or when a new match starts before the end.
    private int mainRequestsAtStart, fallbackRequestsAtStart;
    private bool usageLogged = true;

    private void LogUsage(string when)
    {
        if (usageLogged)
            return;
        usageLogged = true;
        int main = GeminiClient.MainRequests - mainRequestsAtStart, fallback = GeminiClient.FallbackRequests - fallbackRequestsAtStart;
        int seats = 0;
        if (bots != null)
            foreach (Bot bot in bots)
                if (bot != null)
                    seats++;
        Debug.Log($"[Bots] Match {when}: {main + fallback} requests to Gemini for {seats} AI players over {timeline.Round} rounds "
            + $"({GeminiClient.MainModel} {main}, {GeminiClient.FallbackModel} {fallback}; the free tier allows 500 a day per model).", this);
    }

    private void ResetMatch()
    {
        LogUsage("left unfinished");
        mainRequestsAtStart = GeminiClient.MainRequests;
        fallbackRequestsAtStart = GeminiClient.FallbackRequests;
        usageLogged = false;
        matchNumber = timeline.MatchNumber;
        bots = null;
        publicLog.Clear();
        scheduled.Clear();
        dayCalls.Clear();
        lastRound = -1;
        lastStep = MatchTimeline.Step.GetReady;
        chat?.Clear();   // the live chat clears itself when the roster locks
    }

    private void CreateBots()
    {
        bots = new Bot[Match.Count];
        bool any = false;
        for (int i = 0; i < bots.Length; i++)
            if (timeline.IsBotSlot(i))
            {
                bots[i] = new Bot { Slot = i };
                any = true;
            }
        var styles = BotStyle.Deal(bots.Length, Turkish);
        for (int i = 0; i < bots.Length; i++)
            if (bots[i] != null)
                bots[i].Style = styles[i];
        if (any && !GeminiClient.HasKey && useLlm && !warnedNoKey)
        {
            warnedNoKey = true;
            Debug.LogWarning("[Bots] No Gemini API key (GEMINI_API_KEY in the environment or the project's .env): bots use random picks and stay silent.", this);
        }
        // Step handling starts fresh for this match (get ready).
        lastRound = -1;
    }

    private void OnStep(MatchTimeline.Step step)
    {
        switch (step)
        {
            case MatchTimeline.Step.GetReady:
                getReadyLeft = UnityEngine.Random.Range(0, maxGetReadyCalls + 1);
                MarkRandomBots(getReadyLeft, PriorityNormal, "the first day just started");
                lastActivityAt = Time.time;
                break;
            case MatchTimeline.Step.ChooseTarget:
                foreach (Bot bot in bots)
                    if (bot != null)
                    {
                        bot.Pick = null;
                        bot.Priority = PriorityNone;
                    }
                if (Enabled)
                    foreach (Bot bot in bots)
                        if (bot != null && IsIn(bot.Slot))
                            AskNight(bot);
                break;
            case MatchTimeline.Step.TalkAndVote:
                lastCallDone = false;
                othersSkippedCalled = false;
                reserveFrom = -1f;
                lastActivityAt = Time.time;
                // A couple of bots open the day; the others join through the chat (all at once sounded scripted).
                MarkRandomBots(UnityEngine.Random.Range(MinDayOpeners, MaxDayOpeners + 1), PriorityNormal, "the day just started: react to the morning's news if you want");
                break;
        }
    }

    // ---- Chat and votes, live or local ----

    // A chat message's author as a slot (live: the roster id's seat; local: the id is the slot).
    private int SlotOfAuthor(ulong senderId) => flow != null ? flow.SlotOf(senderId) : (int)senderId;

    private void Post(int slot, string text)
    {
        if (liveChat != null)
        {
            var players = RoomSessionManager.Instance.Profiles.Roster.Players;
            if (slot >= 0 && slot < players.Count)
                liveChat.PostAsBot(players[slot].ClientId, text);
        }
        else
            chat?.Post(slot, text);
    }

    // A vote (a slot), Skip (SkipVote) or neither (NoVote, taking back either).
    private void Vote(int slot, int value)
    {
        if (flow != null)
        {
            flow.SubmitBotVote(slot, value);
            return;
        }
        if (value == MatchFlowService.NoVote)
        {
            layout.CastVote(slot, -1);
            layout.SetSkip(slot, false);
        }
        else if (value == MatchFlowService.SkipVote)
            layout.SetSkip(slot, true);
        else
            layout.CastVote(slot, value);
    }

    // ---- Night ----

    private NightChoice? PickFor(int slot) => IsBot(slot) && Enabled ? bots[slot].Pick : null;

    private async void AskNight(Bot bot)
    {
        int match = matchNumber, round = timeline.Round;
        // Answers must come before the choice ends; a small stagger spreads the burst.
        float deadline = Time.realtimeSinceStartup + timeline.SecondsLeft - 0.5f;
        try
        {
            await Awaitable.WaitForSecondsAsync(UnityEngine.Random.Range(0f, 1.5f));
            // Wait for the shared quota while there is time.
            while (this != null && GeminiClient.QuotaWait > 0f && Time.realtimeSinceStartup + GeminiClient.QuotaWait < deadline - 2f)
                await Awaitable.WaitForSecondsAsync(0.25f);
            if (this == null || !Current(match, round, MatchTimeline.Step.ChooseTarget))
                return;
            BotContext ctx = Context(bot);
            BotReply reply = await GeminiClient.Generate(BotBrain.SystemPrompt(ctx), BotBrain.NightPrompt(ctx),
                BotBrain.NightTools(ctx), deadline);
            if (this == null || matchNumber != match || timeline.Round != round)
                return;
            bool parsed = BotBrain.ParseNight(ctx, reply.Calls, out NightChoice choice, out string note);
            if (parsed && NightResolver.IsValid(Match, bot.Slot, choice))
                bot.Pick = choice;
            if (!string.IsNullOrWhiteSpace(note))
                bot.Note = note;
            Log(bot, $"night {round}", reply, parsed ? choice.ToString() : "no valid pick: random fallback", note);
        }
        catch (OperationCanceledException)
        {
            // Play mode ended while waiting.
        }
        catch (Exception e)
        {
            Debug.LogException(e, this);
        }
    }

    private bool Current(int match, int round, MatchTimeline.Step step) =>
        matchNumber == match && timeline.Running && timeline.Round == round && timeline.CurrentStep == step;

    // ---- Day ----

    private void Mark(Bot bot, int priority, string trigger)
    {
        if (priority < bot.Priority)
            return;
        if (bot.Priority == PriorityNone)
        {
            bot.TriggeredAt = Time.time;
            bot.Retries = 0;
        }
        bot.Priority = priority;
        bot.Trigger = trigger;
    }

    private void MarkRandomBots(int count, int priority, string trigger)
    {
        var candidates = new List<Bot>();
        foreach (Bot bot in bots)
            if (bot != null && IsIn(bot.Slot))
                candidates.Add(bot);
        for (int k = 0; k < count && candidates.Count > 0; k++)
        {
            int i = UnityEngine.Random.Range(0, candidates.Count);
            Mark(candidates[i], priority, trigger);
            candidates.RemoveAt(i);
        }
    }

    private void OnMessageAdded(ChatMessage message)
    {
        lastMessageAt = lastActivityAt = Time.time;
        if (bots == null || !(timeline.CurrentStep is MatchTimeline.Step.TalkAndVote or MatchTimeline.Step.GetReady))
            return;
        int author = SlotOfAuthor(message.SenderId);
        bool fromBot = IsBot(author);
        bool anyMentioned = false;
        foreach (Bot bot in bots)
            if (bot != null && bot.Slot != author && IsIn(bot.Slot) && Mentions(message.Text, bot.Slot)
                && (!fromBot || UnityEngine.Random.value < BotMentionChance))
            {
                Mark(bot, PriorityMentioned, $"{BotBrain.Who(Context(bot, light: true), author)} mentioned you in the chat");
                anyMentioned = true;
            }
        if (timeline.CurrentStep == MatchTimeline.Step.GetReady)
            return;
        // Someone else may react too: one random other bot.
        var others = new List<Bot>();
        foreach (Bot bot in bots)
            if (bot != null && bot.Slot != author && IsIn(bot.Slot) && bot.Priority < PriorityMentioned)
                others.Add(bot);
        // A bot's message draws another bot in less often than a person's: two bots answering each other
        // used up the shared quota and left none for the people.
        if (others.Count > 0 && UnityEngine.Random.value < (fromBot ? BotReplyChance : 1f) * (anyMentioned ? 0.5f : 1f))
            Mark(others[UnityEngine.Random.Range(0, others.Count)], PriorityNormal, "a new chat message arrived");
    }

    private bool Mentions(string text, int slot)
    {
        var words = new List<string> { layout.SlotName(slot), BotBrain.ColorWord(layout.SlotColor(slot), false),
            BotBrain.ColorWord(layout.SlotColor(slot), true) };
        foreach (string word in words)
            if (!string.IsNullOrWhiteSpace(word)
                && Regex.IsMatch(text, @"(?<!\w)" + Regex.Escape(word.Trim()), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                return true;
        return false;
    }

    private void ScheduleDay()
    {
        bool voting = timeline.CurrentStep == MatchTimeline.Step.TalkAndVote;
        float now = Time.time;
        if (voting && !lastCallDone && timeline.SecondsLeft <= lastCallSeconds)
        {
            lastCallDone = true;
            foreach (Bot bot in bots)
                if (bot != null && IsIn(bot.Slot) && layout.VoteOf(bot.Slot) < 0 && !layout.HasSkipped(bot.Slot))
                    Mark(bot, PriorityLastCall, $"the vote ends in about {lastCallSeconds:0} s: vote for someone or press Skip now");
        }
        // Every person still in pressed Skip and only bots hold the day open: they are asked at once, like a
        // player who sees everyone waiting on them (asked again only after the situation changes).
        if (voting)
        {
            bool peopleSkipped = true, botsHolding = false;
            for (int i = 0; i < Match.Count; i++)
            {
                if (!IsIn(i) || layout.HasSkipped(i))
                    continue;
                if (IsBot(i))
                    botsHolding = true;
                else
                    peopleSkipped = false;
            }
            // Already settled by a Skip majority: the day ends without them.
            bool waiting = peopleSkipped && botsHolding && layout.DecidedVote == GameLayout.Undecided;
            if (waiting && !othersSkippedCalled)
                foreach (Bot bot in bots)
                    if (bot != null && IsIn(bot.Slot) && !layout.HasSkipped(bot.Slot))
                        Mark(bot, PriorityLastCall, "everyone else pressed Skip and is waiting for you: press Skip too to end the day now, or say why you will not");
            othersSkippedCalled = waiting;
        }
        if (voting && now - lastActivityAt > silenceSeconds)
        {
            lastActivityAt = now;
            Bot quiet = null;
            foreach (Bot bot in bots)
                if (bot != null && IsIn(bot.Slot) && !bot.Busy && (quiet == null || bot.LastCall < quiet.LastCall))
                    quiet = bot;
            if (quiet != null)
                Mark(quiet, PriorityNormal, "the chat has been quiet for a while");
        }
        if (dayCalls.Count >= MaxDayCalls || dayCalls.Count > 0 && now - dayCalls[0] < StallSeconds
            || now - lastDayCallAt < CallGap || !GeminiClient.HasQuota)
            return;

        if (!voting && getReadyLeft <= 0)
            return;
        // Keep quota for the coming night: in the day's last part, calls stay within what every bot's night call
        // leaves of the main model's minute; last calls go first.
        if (voting && timeline.SecondsLeft <= NightReserveSeconds)
        {
            if (reserveFrom < 0f)
                reserveFrom = Time.realtimeSinceStartup;
            int nightBots = 0;
            foreach (Bot bot in bots)
                if (bot != null && IsIn(bot.Slot))
                    nightBots++;
            if (GeminiClient.SentSince(reserveFrom) + 1 > GeminiClient.RequestsPerMinute - nightBots)
                return;
        }
        Bot next = null;
        foreach (Bot bot in bots)
        {
            if (bot == null || bot.Priority == PriorityNone || bot.Busy || !IsIn(bot.Slot))
                continue;
            bool urgent = bot.Priority == PriorityLastCall;
            if (now - bot.LastCall < (urgent ? botCooldown * 0.5f : botCooldown))
                continue;
            if (!urgent && now - lastMessageAt < debounce)
                continue;
            if (next == null || bot.Priority > next.Priority
                || bot.Priority == next.Priority && bot.LastCall < next.LastCall)
                next = bot;
        }
        if (next == null)
            return;
        if (!voting)
            getReadyLeft--;
        AskDay(next, !voting);
    }

    private async void AskDay(Bot bot, bool getReady)
    {
        int match = matchNumber, round = timeline.Round;
        MatchTimeline.Step step = timeline.CurrentStep;
        string trigger = bot.Trigger;
        int priority = bot.Priority;
        float seenAt = bot.TriggeredAt;
        bot.Priority = PriorityNone;
        bot.Busy = true;
        float started = lastDayCallAt = bot.LastCall = Time.time;
        dayCalls.Add(started);
        try
        {
            BotContext ctx = Context(bot);
            ctx.Trigger = trigger;
            ctx.Mood = Moods[UnityEngine.Random.Range(0, Moods.Length)];
            float deadline = Time.realtimeSinceStartup + Mathf.Min(10f, timeline.SecondsLeft);
            BotReply reply = await GeminiClient.Generate(BotBrain.SystemPrompt(ctx), BotBrain.DayPrompt(ctx, getReady),
                BotBrain.DayTools(ctx, getReady), deadline);
            if (this == null)
                return;
            dayCalls.Remove(started);
            bot.LastCall = Time.time;
            if (matchNumber != match || timeline.Round != round || timeline.CurrentStep != step || !IsIn(bot.Slot))
            {
                bot.Busy = false;
                return;
            }
            if (!reply.Ok && bot.Retries < MaxRetries && bot.Priority == PriorityNone)
            {
                // Keep the turn: the same trigger, seen at the same moment, asked again shortly.
                Log(bot, getReady ? "get ready" : $"day {round}", reply, "failed, asks again", null);
                bot.Retries++;
                bot.Priority = priority;
                bot.Trigger = trigger;
                bot.TriggeredAt = seenAt;
                bot.LastCall = Time.time - botCooldown + RetryDelay;
                bot.Busy = false;
                if (getReady)
                    getReadyLeft++;
                return;
            }
            BotDayDecision decision = BotBrain.ParseDay(ctx, reply.Calls, getReady);
            if (!string.IsNullOrWhiteSpace(decision.Note))
                bot.Note = decision.Note;
            Log(bot, getReady ? "get ready" : $"day {round}", reply, Describe(ctx, decision), decision.Note);
            Act(bot, decision, match, round, seenAt);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            dayCalls.Remove(started);
            bot.Busy = false;
            Debug.LogException(e, this);
        }
    }

    // Posts the reply after a human reading and typing time, then (or after a short pause) votes. Like a person,
    // the bot starts reading when the trigger came (`seenAt`), so the wait for the answer counts toward it.
    private void Act(Bot bot, BotDayDecision decision, int match, int round, float seenAt)
    {
        float now = Time.time;
        float earliest = now + UnityEngine.Random.Range(MinPostDelay, MaxPostDelay);
        float reaction = UnityEngine.Random.Range(ReactionMin, ReactionMax);
        float postAt = now;
        if (!decision.Silent)
        {
            string fix = null;
            string text = bot.Style != null ? bot.Style.Apply(decision.Chat, Turkish, out fix) : decision.Chat;
            // Keyed as the chat will hold it (ChatRules trims and flattens line breaks).
            bot.Sent[ChatRules.TryNormalize(text, out string sent) ? sent : text] = decision.Chat;
            if (fix != null)
                bot.Sent[fix] = null;
#if UNITY_EDITOR
            if (text != decision.Chat || fix != null)
                Debug.Log($"[Bots] {layout.SlotColor(bot.Slot)} types it as '{bot.Style.Name}': \"{text}\"" + (fix != null ? $", then \"{fix}\"" : ""), this);
#endif
            postAt = Mathf.Max(earliest, seenAt + reaction + Mathf.Min(MaxTyping, text.Length / CharsPerSecond));
            Schedule(postAt, match, () =>
            {
                if (timeline.Round == round && timeline.CurrentStep is MatchTimeline.Step.TalkAndVote or MatchTimeline.Step.GetReady)
                    Post(bot.Slot, text);
            });
            // A noticed slip, corrected like people do: "*word" a moment later.
            if (fix != null)
            {
                postAt += UnityEngine.Random.Range(1.2f, 2.8f);
                Schedule(postAt, match, () =>
                {
                    if (timeline.Round == round && timeline.CurrentStep is MatchTimeline.Step.TalkAndVote or MatchTimeline.Step.GetReady)
                        Post(bot.Slot, fix);
                });
            }
        }
        bool votes = decision.Vote >= 0 || decision.Skip || decision.Withdraw;
        float voteAt = decision.Silent ? Mathf.Max(earliest, seenAt + reaction) : postAt + UnityEngine.Random.Range(0.4f, 1.5f);
        if (votes)
            Schedule(voteAt, match, () =>
            {
                if (timeline.Round != round || !layout.Voting || !IsIn(bot.Slot))
                    return;
                Vote(bot.Slot, decision.Withdraw ? MatchFlowService.NoVote
                    : decision.Skip ? MatchFlowService.SkipVote : decision.Vote);
            });
        float doneAt = Mathf.Max(postAt, votes ? voteAt : now);
        Schedule(doneAt, match, () =>
        {
            bot.Busy = false;
            bot.LastCall = Time.time;
        });
    }

    private void Schedule(float at, int match, Action action) => scheduled.Add((at, match, action));

    private void RunScheduled()
    {
        float now = Time.time;
        for (int i = 0; i < scheduled.Count; i++)
        {
            var (at, match, action) = scheduled[i];
            if (at > now)
                continue;
            scheduled.RemoveAt(i--);
            if (match == matchNumber)
                action();
        }
    }

    // ---- What the bots know ----

    private BotContext Context(Bot bot, bool light = false)
    {
        var ctx = new BotContext
        {
            Self = bot.Slot,
            Role = Match[bot.Slot].Role,
            Fish = Match[bot.Slot].Fish,
            ShieldsLeft = Match[bot.Slot].ShieldsLeft,
            Turkish = Turkish,
            Round = timeline.Round,
            SecondsLeft = timeline.SecondsLeft,
            Note = bot.Note,
            Style = bot.Style?.Prompt,
        };
        for (int i = 0; i < Match.Count; i++)
            ctx.Seats.Add(new BotSeat(i, layout.SlotName(i), layout.SlotColor(i), IsIn(i)));
        if (light)
            return ctx;
        ctx.PrivateLog = bot.Private;
        ctx.PublicLog = publicLog;
        var lines = new List<BotChatLine>();
        foreach (ChatMessage message in liveChat != null ? liveChat.Messages : chat.Messages)
        {
            int author = SlotOfAuthor(message.SenderId);
            string text = message.Text;
            if (author == bot.Slot && bot.Sent.TryGetValue(text, out string meant))
            {
                if (meant == null)
                    continue;
                text = meant;
            }
            lines.Add(new BotChatLine(author, text));
        }
        ctx.Chat = lines;
        if (layout.Voting)
        {
            ctx.VoteCounts = new int[Match.Count];
            for (int i = 0; i < Match.Count; i++)
                ctx.VoteCounts[i] = layout.VoteCount(i);
            ctx.SkipCount = layout.SkipCount;
            ctx.Vote = layout.VoteOf(bot.Slot);
            ctx.Skipped = layout.HasSkipped(bot.Slot);
        }
        return ctx;
    }

    // The night as each bot saw it (its own action and result, what touched its igloo), like a human player's
    // view: never another player's role, never whether its own role is fake (a Fool).
    private void OnNightResolved(NightResult night, NightChoice[] choices)
    {
        if (bots == null)
            return;
        foreach (Bot bot in bots)
            if (bot != null && night.Players[bot.Slot].TookPart)
                bot.Private.Add($"Night {night.Night}: " + NightView(night, bot.Slot, Context(bot, light: true)));
    }

    private static string NightView(NightResult night, int self, BotContext ctx)
    {
        NightOutcome o = night.Players[self];
        string Who(int slot) => BotBrain.Who(ctx, slot);
        var text = new StringBuilder();
        if (o.Plan == NightPlan.Home)
            text.Append("you stayed home.");
        else if (o.Plan == NightPlan.Fish)
            text.Append(o.Fishing switch
            {
                FishingResult.Caught => "you went fishing and caught a fish.",
                FishingResult.Missed => "you went fishing but caught nothing.",
                _ => o.KeptHome ? "you wanted to go fishing, but a Watchman kept you home." : "you could not go fishing.",
            });
        else if (o.Blocked == BlockReason.KeptHome)
            text.Append("a Watchman kept you home, so you could not use your role.");
        else if (o.Blocked == BlockReason.KnockedOut)
            text.Append("you were knocked out before you could act.");
        else if (o.Blocked == BlockReason.Trapped)
            text.Append($"you slipped on a banana peel at {Who(o.Target)}'s door and went home without acting.");
        else if (o.Blocked == BlockReason.Shield)
            text.Append($"you went to {Who(o.Target)}'s igloo but bounced off a shield.");
        else
            text.Append(o.Act switch
            {
                NightAct.Shield => "you raised your shield.",
                NightAct.HunterBlow or NightAct.Blow => $"you went into {Who(o.Target)}'s igloo to knock out whoever was inside.",
                NightAct.Watch => $"you kept {Who(o.Target)} home.",
                NightAct.Trap => $"you put a banana peel at {Who(o.Target)}'s door; " + Slips(night, o, self) + ".",
                NightAct.Heal => $"you went to heal at {Who(o.Target)}'s igloo; " + (o.Success ? "you healed someone who had been knocked out." : "nobody there needed healing."),
                NightAct.Poison => o.Success ? $"you poisoned a fish in {Who(o.Target)}'s igloo." : $"you found no fish to poison at {Who(o.Target)}'s igloo.",
                NightAct.Steal => o.Success ? $"you stole a fish from {Who(o.Target)}'s igloo." : $"you found no fish to steal at {Who(o.Target)}'s igloo.",
                NightAct.Clean => $"you cleaned {Who(o.Target)}'s igloo.",
                NightAct.Frame => $"you framed {Who(o.Target)}.",
                NightAct.Detect => o.Roles != null
                    ? $"you investigated {Who(o.Target)}: one of these is its real role: {BotBrain.RoleText(o.Roles[0], ctx.Turkish)} or {BotBrain.RoleText(o.Roles[1], ctx.Turkish)}."
                    : $"you investigated {Who(o.Target)}.",
                NightAct.Track => $"you followed {Who(o.Target)}: " + (o.TrackedTo == NightResult.IceHole ? "it went to the ice hole (fishing)."
                    : o.TrackedTo == NightResult.Nowhere ? "it went nowhere (stayed home)." : $"it went to {Who(o.TrackedTo)}'s igloo."),
                NightAct.Look => $"you watched {Who(o.Target)}'s igloo: " + Sightings(o, Who),
                _ => "you did nothing.",
            });
        var visits = new List<string>();
        foreach (NightVisit visit in night.Visits)
        {
            if (visit.Target != self || visit.Visitor == self)
                continue;
            visits.Add(visit.Blocked == BlockReason.Trapped ? "someone came to your door and left"
                : visit.Blocked == BlockReason.Shield ? "someone bounced off your shield"
                : visit.Act switch
                {
                    NightAct.HunterBlow or NightAct.Blow => "someone came in and knocked you out",
                    NightAct.Heal => "someone came in with a healing glow",
                    NightAct.Poison => "someone poisoned a fish in your igloo",
                    NightAct.Steal => "someone stole a fish from your igloo",
                    NightAct.Watch => "a Watchman came and kept you home",
                    _ => "someone came to your door and left",
                });
        }
        if (visits.Count > 0)
            text.Append(" At your igloo: " + string.Join("; ", visits) + ".");
        if (o.Healed)
            text.Append(" You were knocked out but a Doctor healed you.");
        // The nightly meal, said outright: without it bots took the fish they ate for a theft.
        text.Append(o.Meal switch
        {
            Meal.Fresh => " You ate your fresh catch at the hole.",
            Meal.Home => " You ate 1 fish from home, as every night.",
            Meal.PoisonedHome => " You ate 1 fish from home and it was poisoned.",
            Meal.Hungry => " You had no fish to eat.",
            _ => "",
        });
        if (o.KnockedOut == OutCause.None)
            text.Append($" Fish at home: {o.FishBefore} before the night, {o.FishAfter} now.");
        return text.ToString();
    }

    private static string Slips(NightResult night, NightOutcome o, int self)
    {
        int slips = 0;
        if (o.Fake)
            slips = o.Success ? 1 : 0;
        else
            foreach (NightVisit visit in night.Visits)
                if (visit.Target == o.Target && visit.Blocked == BlockReason.Trapped && visit.Visitor != self)
                    slips++;
        return slips == 0 ? "nobody slipped on it" : slips == 1 ? "someone slipped on it" : $"{slips} players slipped on it";
    }

    private static string Sightings(NightOutcome o, Func<int, string> who)
    {
        if (o.Visitors == null || o.Visitors.Length == 0)
            return "nobody came.";
        var seen = new List<string>();
        foreach (Sighting sighting in o.Visitors)
            seen.Add(who(sighting.Visitor) + sighting.Seen switch
            {
                SightingKind.Slipped => " (slipped on a peel at the door)",
                SightingKind.Watchman => " (a Watchman keeping the owner home)",
                SightingKind.Shielded => " (bounced off the shield)",
                _ => " (went in and came out)",
            });
        return "you saw " + string.Join(", ", seen) + ".";
    }

    private void OnMorning(NightResult night)
    {
        if (bots == null || night == null)
            return;
        var ctx = Context(FirstBot(), light: true);
        if (night.KnockedOut.Count == 0)
        {
            publicLog.Add($"Morning after night {night.Night}: nobody fainted.");
            return;
        }
        foreach (int slot in night.KnockedOut)
        {
            string role = "its role is hidden (a Cleaner)";
            foreach (RoleReveal reveal in night.Reveals)
                if (reveal.Player == slot && !reveal.Hidden)
                    role = "its role was shown: " + BotBrain.RoleText(reveal.Shown, ctx.Turkish);
            publicLog.Add($"Morning after night {night.Night}: {BotBrain.Who(ctx, slot)} fainted and is out; {role}.");
        }
    }

    private void OnVoteClosed(int[] counts, int skips, int voted, RoleReveal? shown)
    {
        if (bots == null)
            return;
        var ctx = Context(FirstBot(), light: true);
        var text = new StringBuilder($"Day {timeline.Round} vote: ");
        for (int i = 0; i < counts.Length; i++)
            if (counts[i] > 0)
                text.Append($"{BotBrain.ColorText(ctx, layout.SlotColor(i))} {counts[i]}, ");
        text.Append($"Skip pressed {skips}");
        if (voted >= 0)
            text.Append($"; {BotBrain.Who(ctx, voted)} was voted out" + (shown is RoleReveal r && !r.Hidden
                ? $", its role was shown: {BotBrain.RoleText(r.Shown, ctx.Turkish)}." : "."));
        else
            text.Append("; nobody was voted out.");
        publicLog.Add(text.ToString());
    }

    private Bot FirstBot()
    {
        foreach (Bot bot in bots)
            if (bot != null)
                return bot;
        return new Bot { Slot = 0 };
    }

    // ---- Editor log ----

    private static string Describe(BotContext ctx, BotDayDecision d)
    {
        var text = new StringBuilder(d.Silent ? "silent" : $"says \"{d.Chat}\"");
        if (d.Vote >= 0)
            text.Append($", votes {BotBrain.Who(ctx, d.Vote)}");
        if (d.Skip)
            text.Append(", skips");
        if (d.Withdraw)
            text.Append(", withdraws");
        return text.ToString();
    }

    private void Log(Bot bot, string phase, BotReply reply, string result, string note)
    {
#if UNITY_EDITOR
        string who = $"{layout.SlotColor(bot.Slot)} ({Match[bot.Slot].Role})";
        string calls = reply.Calls.Count == 0 ? "none" : string.Join(", ", reply.Calls);
        Debug.Log($"[Bots] {who} {phase}: {result}. {(reply.Ok ? "" : $"Failed: {reply.Error}. ")}"
            + $"{reply.Trail} {reply.Seconds:0.0} s, {GeminiClient.SentLastMinute}/{GeminiClient.RequestsPerMinute} in the last minute. Calls: {calls}"
            + (string.IsNullOrWhiteSpace(note) ? "" : $". Note: {note}"), this);
#endif
    }
}

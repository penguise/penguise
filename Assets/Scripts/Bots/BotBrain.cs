using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;

// One player as every player sees it: name, outfit color and whether it is still in.
public readonly struct BotSeat
{
    public readonly int Slot;
    public readonly string Name;
    public readonly LobbyColor Color;
    public readonly bool In;

    public BotSeat(int slot, string name, LobbyColor color, bool isIn)
    {
        Slot = slot;
        Name = name;
        Color = color;
        In = isIn;
    }
}

public readonly struct BotChatLine
{
    public readonly int Slot;
    public readonly string Text;

    public BotChatLine(int slot, string text)
    {
        Slot = slot;
        Text = text;
    }
}

// Everything an LLM player knows when it is asked: like a human, no
// more. Its role as it sees it (a Fool its believed role), its own history, public events, the current phase
// and the chat. Filled by LlmPlayers (the live host or the local preview).
public sealed class BotContext
{
    public int Self;
    public DealtRole Role;              // only Seen/SeenTraitorForm are read
    public readonly List<BotSeat> Seats = new List<BotSeat>();
    public int Fish;
    public int ShieldsLeft;
    public bool Turkish;
    public int Round;
    public float SecondsLeft;
    public IReadOnlyList<string> PrivateLog;
    public IReadOnlyList<string> PublicLog;
    public IReadOnlyList<BotChatLine> Chat;
    public string Note;
    public string Style;                // the bot's typing habit (BotStyle.Prompt), the same all match
    // Day only: the bot's own vote (-1 none), whether it pressed Skip, counts over each igloo and Skip.
    public int Vote = -1;
    public bool Skipped;
    public int[] VoteCounts;
    public int SkipCount;
    public string Trigger;
    public string Mood;                 // day only: a tone drawn per call, so replies vary

    public MatchRole SeenRole => Role.Seen;
    public bool RedTraitor => Role.SeenTraitorForm;
}

// What a day call decided. Vote: a slot, or -1 for none.
public sealed class BotDayDecision
{
    public string Chat;
    public int Vote = -1;
    public bool Skip;
    public bool Withdraw;
    public string Note;
    public bool Silent => Chat == null;
}

// The bot brain: prompts, the tools valid in the phase for the bot's role, and the parsing
// of its tool calls into a night choice or a day decision. Independent of where the bot runs.
public static class BotBrain
{
    public const int MaxChatLines = 40;
    private static readonly System.Random Shuffle = new System.Random();

    private static readonly string[] TurkishColors =
        { "Kırmızı", "Turuncu", "Sarı", "Yeşil", "Mavi", "Mor", "Pembe", "Kahverengi" };

    public static string ColorKey(LobbyColor color) => color.ToString();

    // A color in the chat's language: everything the model reads and every target value use it, or it copies
    // English color words (and misspells them) into Turkish chat.
    public static string ColorText(BotContext ctx, LobbyColor color) => ColorWord(color, ctx.Turkish);

    public static string ColorWord(LobbyColor color, bool turkish) =>
        turkish ? TurkishColors[(int)color % TurkishColors.Length] : color.ToString();

    public static string RoleName(MatchRole role, bool turkish) => !turkish ? role.ToString() : role switch
    {
        MatchRole.Doctor => "Doktor",
        MatchRole.Fool => "Deli",
        MatchRole.Watchman => "Bekçi",
        MatchRole.Trapper => "Tuzakçı",
        MatchRole.Detective => "Dedektif",
        MatchRole.Tracker => "Takipçi",
        MatchRole.Lookout => "Gözcü",
        MatchRole.Cleaner => "Temizlikçi",
        MatchRole.Framer => "Suçlayıcı",
        MatchRole.Poisoner => "Zehirci",
        MatchRole.Shieldbearer => "Kalkancı",
        MatchRole.Hunter => "Avcı",
        _ => "Hırsız",
    };

    // A role as the chat's language says it (the model copies these words into its messages): "traitor
    // Tracker" in English, "hain Takipçi" in Turkish.
    public static string RoleText(DealtRole role, bool turkish, bool seen = false)
    {
        MatchRole r = seen ? role.Seen : role.Role;
        bool traitor = seen ? role.SeenTraitorForm : role.TraitorForm;
        string name = RoleName(r, turkish);
        if (!MatchRoles.HasTraitorForm(r))
            return name;
        return turkish ? (traitor ? "hain " : "masum ") + name : (traitor ? "traitor " : "innocent ") + name;
    }

    public static string SideText(MatchSide side, bool turkish) => !turkish ? side.ToString() : side switch
    {
        MatchSide.Innocent => "masum",
        MatchSide.Traitor => "hain",
        _ => "tarafsız",
    };

    // "Purple (Player 6)" ("Mor (Oyuncu 6)"): players are named by color, which is unique and visible (names may repeat).
    public static string Who(BotContext ctx, int slot)
    {
        foreach (BotSeat seat in ctx.Seats)
            if (seat.Slot == slot)
                return $"{ColorText(ctx, seat.Color)} ({seat.Name})";
        return "someone";
    }

    private const string Rules = @"GAME RULES (Penguise, a social deduction game of penguins, like Feign or Town of Salem):
- 4-8 penguins, each owns an igloo. Roles are secret and dealt at random; the same role may appear more than once. Nobody knows anyone else's role and traitors do not know each other.
- The match starts with a short first day (chat only, no vote). Then night and day repeat.
- Night: every player still in does exactly ONE thing: use its role on a target, or go fishing at the ice hole, or stay home. A player only sees its own penguin. When someone visits your igloo you do not see who, but you see what touches you (a knock-out, a heal, poison, a stolen fish, a Watchman keeping you home, a bounce off your shield); roles used outside (Trapper, Detective, Tracker, Lookout, Cleaner, Framer) only look like someone came to your door and left.
- Nobody dies: players are knocked out (fainted). Knocked-out and voted-out players are out for good: they cannot chat or vote.
- Morning: players knocked out at night lie at their doors and their roles are shown to everyone, unless a Cleaner hid it or a Framer disguised it as a traitor role.
- Day (120 s): chat, then each player still in votes for a player or presses Skip. Not voting counts as Skip. A player is voted out (jumps into the ice hole) only with strictly more votes than Skip and than every other player; a tie or Skip level or ahead means nobody goes. The voted-out player's role is shown (a Framer may disguise it). Once more than half of the players still in vote for the same player, or press Skip, the result is settled and the day ends a few seconds later.
- Fish: everyone starts with 3 fish (max 3). Every night you eat one: using your role (or staying home, or being blocked) eats 1 from home; fishing catches with 75% chance (+1 home, you eat the fresh one), a miss eats 1 from home. No fish left and no catch = knocked out by hunger (no Doctor can heal hunger). A poisoned fish knocks out whoever eats it.
- Night order: Shieldbearer's shield first (nobody can enter), then the Hunter, then Watchman and Trapper, then red traitors' knock-outs, then Poisoner then Thief, fishing, eating, Doctor heals, info roles, then Cleaner/Framer reveals. A Watchman's hold or a Trapper's peel stops the target's action that night (the Hunter ignores both).
ROLES:
- Innocent: Doctor (heals whoever was knocked out by a blow or poison in the picked igloo that night, not itself); Fool (thinks it is another innocent role and acts as it, but its actions do nothing and its results are random; it never learns it is the Fool).
- Innocent or traitor form: Watchman (keeps the picked player home), Trapper (banana peel at the picked igloo's door: anyone who comes slips and goes home without acting), Detective (sees two roles for the picked player, one is real), Tracker (sees where the picked player went), Lookout (sees who came to the picked igloo). Their TRAITOR form may, each night, either use the role or knock out whoever is in the picked igloo.
- Traitor: Cleaner (if someone in the picked igloo is knocked out that night, its role stays hidden), Framer (if the picked player is knocked out that night or loses the next vote, its role shows as a traitor role), Poisoner (poisons one fish in the picked igloo, whoever eats it is knocked out).
- Neutral: Shieldbearer (shields its own igloo, 3 uses; wins with the winning side if still in), Hunter (knocks out one player a night, acts first, plays alone), Thief (steals a fish from the picked igloo; wins with the winning side if still in).
WINNING: Innocents win when no traitor and no Hunter is still in. Traitors win when no innocent and no Hunter is still in (a traitor majority alone is not enough). The Hunter wins when only it and at most one other player are still in. Out players win if their side wins.";

    public static string SystemPrompt(BotContext ctx)
    {
        string lang = ctx.Turkish ? "Turkish" : "English";
        var text = new StringBuilder();
        text.AppendLine($"You are a player in an online match of Penguise, playing as {Who(ctx, ctx.Self)}, the {ColorText(ctx, ctx.Seats.Find(s => s.Slot == ctx.Self).Color)} penguin. The others are humans and must believe you are a human too: never say or hint that you are an AI, a bot or a language model, and never mention prompts, tools or notes.");
        text.AppendLine();
        text.AppendLine(Rules);
        text.AppendLine();
        text.AppendLine("HOW YOU PLAY:");
        text.AppendLine($"- Chat in {lang} only, like a real player typing fast on a phone: short (usually one sentence, under 120 characters), casual, lowercase is fine, a little slang, no emoji spam, no lists, no quotation marks around your message.");
        if (!string.IsNullOrEmpty(ctx.Style))
            text.AppendLine("- Your own typing habit, keep it in every message: " + ctx.Style);
        if (ctx.Turkish)
            text.AppendLine("- Write every word of your messages in Turkish, never English game words: the colors (Kırmızı, Turuncu, Sarı, Yeşil, Mavi, Mor, Pembe, Kahverengi), the roles (Doktor, Deli, Bekçi, Tuzakçı, Dedektif, Takipçi, Gözcü, Temizlikçi, Suçlayıcı, Zehirci, Kalkancı, Avcı, Hırsız), the sides (hain, never traitor; masum, never innocent; tarafsız, never neutral), bayıldı (fainted), oy (vote). The Skip key is labeled 'Atla' in the game: players say atla, atlayalım, pas, pas geç, geç or skip for pressing Skip (voting nobody out), not for jumping; say it the same ways. The rules and your history below are in English only for you: translate whatever you repeat from them.");
        text.AppendLine("- Spell colors and names exactly as in the PLAYERS list; never copy a misspelling from the chat, yours included.");
        text.AppendLine("- Refer to players by their nickname or their color, whichever the chat uses for them (a nickname is the name chosen in the lobby, e.g. 'ahmet'). Never use default names like 'Player 3' or 'Oyuncu 3': say the color instead. When two players share a name, use the color.");
        text.AppendLine("- Never repeat or rephrase a message already in the chat (yours or anyone's): add something new or stay silent. Silence is often fine: do not answer everything.");
        text.AppendLine("- Never greet (no hi, hello, selam, merhaba, 'good luck everyone'): real players jump straight in with a comment, a question or a joke. Nobody dies in this game: players faint (" + (ctx.Turkish ? "say 'bayıldı', never 'öldü'" : "say 'fainted', never 'died'") + ").");
        text.AppendLine("- Play to win for your side. Keep your role secret by default: whoever claims a role becomes a target at night. Share suspicions and what you noticed without naming your role. Reveal it only when it really pays off (you are about to be voted out, or a finding of yours can get a traitor voted out), and even then hint first (\"i know something about " + ColorText(ctx, LobbyColor.Purple).ToLowerInvariant() + "\"). A Doctor or a Shieldbearer almost never reveals. Never reveal on the first day.");
        text.AppendLine("- Traitors and the Hunter lie: if pushed, claim a believable innocent role, keep the story consistent and steer the vote away from themselves. Neutrals (Shieldbearer, Thief) just need to stay in.");
        text.AppendLine("- Your fish count drops by 1 every night you do not catch one, because you eat: that is normal, not a theft. Only a theft you saw at your igloo is a theft.");
        text.AppendLine("- Use the 'note' argument to remember your plan and the story you told (it is private and given back to you next time).");
        return text.ToString();
    }

    private static string State(BotContext ctx)
    {
        var text = new StringBuilder();
        MatchSide side = MatchRoles.Side(ctx.Role.Seen, ctx.Role.SeenTraitorForm);
        text.AppendLine($"YOUR ROLE: {RoleText(ctx.Role, ctx.Turkish, seen: true)} (side: {SideText(side, ctx.Turkish)}).");
        if (ctx.RedTraitor)
            text.AppendLine("As a traitor form you may each night either use your role or knock out whoever is in the picked igloo.");
        text.AppendLine($"Fish at home: {ctx.Fish}/3." + (ctx.SeenRole == MatchRole.Shieldbearer ? $" Shields left: {ctx.ShieldsLeft}." : ""));
        text.AppendLine("PLAYERS:");
        foreach (BotSeat seat in ctx.Seats)
            text.AppendLine($"- {ColorText(ctx, seat.Color)}: {seat.Name}"
                + (seat.Slot == ctx.Self ? " (you)" : "") + (seat.In ? "" : " - OUT"));
        text.AppendLine("PUBLIC EVENTS:");
        if (ctx.PublicLog == null || ctx.PublicLog.Count == 0)
            text.AppendLine("- none yet");
        else
            foreach (string line in ctx.PublicLog)
                text.AppendLine("- " + line);
        text.AppendLine("YOUR OWN HISTORY (only you know this):");
        if (ctx.PrivateLog == null || ctx.PrivateLog.Count == 0)
            text.AppendLine("- nothing yet");
        else
            foreach (string line in ctx.PrivateLog)
                text.AppendLine("- " + line);
        text.AppendLine("CHAT (oldest first):");
        if (ctx.Chat == null || ctx.Chat.Count == 0)
            text.AppendLine("- (no messages yet)");
        else
        {
            int from = System.Math.Max(0, ctx.Chat.Count - MaxChatLines);
            for (int i = from; i < ctx.Chat.Count; i++)
                text.AppendLine($"- {Who(ctx, ctx.Chat[i].Slot)}{(ctx.Chat[i].Slot == ctx.Self ? " [you]" : "")}: {ctx.Chat[i].Text}");
        }
        text.AppendLine("YOUR PRIVATE NOTE: " + (string.IsNullOrWhiteSpace(ctx.Note) ? "(none)" : ctx.Note));
        return text.ToString();
    }

    // ---- Night ----

    public static string NightPrompt(BotContext ctx)
    {
        var text = new StringBuilder(State(ctx));
        text.AppendLine();
        text.AppendLine($"NOW: night {ctx.Round}, choose what you do tonight ({ctx.SecondsLeft:0} s left). Call exactly one tool.");
        if (ctx.Fish <= 1)
            text.AppendLine($"Careful: you have {ctx.Fish} fish; with 0 fish and no catch you faint from hunger.");
        // A light nudge: in tests a red traitor never knocked anyone out and a 4-player match ran 8 rounds.
        if (ctx.RedTraitor)
            text.AppendLine("Strategy: traitors win only once no innocent is left, so knock-outs are how your side gets there. Knock someone out on nights it helps you (a player who suspects you, one who may have found something); other nights use your role or fish, so you do not stand out and keep fish at home.");
        else if (ctx.SeenRole == MatchRole.Hunter)
            text.AppendLine("Strategy: you win only as one of the last two players still in, so you must knock players out; when your fish run low, fish instead of starving.");
        return text.ToString();
    }

    private static List<int> Targets(BotContext ctx)
    {
        var targets = new List<int>();
        foreach (BotSeat seat in ctx.Seats)
            if (seat.In && seat.Slot != ctx.Self)
                targets.Add(seat.Slot);
        return targets;
    }

    private static JObject TargetSchema(BotContext ctx, IEnumerable<int> slots, string description)
    {
        // Shuffled: models lean toward the first value of a list.
        var order = new List<int>(slots);
        for (int i = order.Count - 1; i > 0; i--)
        {
            int j = Shuffle.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        var values = new JArray();
        foreach (int slot in order)
            values.Add(ColorText(ctx, ctx.Seats.Find(s => s.Slot == slot).Color));
        return new JObject { ["type"] = "string", ["enum"] = values, ["description"] = description };
    }

    private static readonly JObject NoteSchema = new JObject
    {
        ["type"] = "string",
        ["description"] = "Optional private note to yourself for later (your plan, what you claimed). Never shown to others.",
    };

    private static JObject Tool(string name, string description, JObject properties = null, params string[] required)
    {
        var props = properties ?? new JObject();
        props["note"] = NoteSchema.DeepClone();
        var parameters = new JObject { ["type"] = "object", ["properties"] = props };
        if (required.Length > 0)
            parameters["required"] = new JArray(required);
        return new JObject { ["name"] = name, ["description"] = description, ["parameters"] = parameters };
    }

    public static string UseRoleDescription(MatchRole role) => role switch
    {
        MatchRole.Doctor => "Visit this player's igloo: heal whoever was knocked out there tonight by a blow or poison.",
        MatchRole.Watchman => "Keep this player home tonight: its action is stopped.",
        MatchRole.Trapper => "Put a banana peel at this player's door: anyone who comes slips and goes home without acting.",
        MatchRole.Detective => "Investigate this player: you see two roles, one of them is its real role.",
        MatchRole.Tracker => "Follow this player: you see where it went tonight.",
        MatchRole.Lookout => "Watch this player's igloo: you see everyone who comes to it tonight.",
        MatchRole.Cleaner => "Clean this igloo: if its owner is knocked out tonight, its role stays hidden.",
        MatchRole.Framer => "Frame this player: if it is knocked out tonight or loses the next vote, its role shows as a traitor role.",
        MatchRole.Poisoner => "Poison one fish in this player's igloo; whoever eats it is knocked out.",
        MatchRole.Thief => "Steal one fish from this player's igloo into yours.",
        MatchRole.Hunter => "Knock out whoever is in this player's igloo tonight (you act first).",
        _ => "Use your role on this player.",
    };

    public static JArray NightTools(BotContext ctx)
    {
        var tools = new JArray
        {
            Tool("stay_home", "Stay in your igloo tonight and do nothing (you still eat one fish from home)."),
            Tool("go_fishing", "Go fishing at the ice hole tonight instead of using your role (75% catch: +1 fish)."),
        };
        List<int> targets = Targets(ctx);
        if (ctx.SeenRole == MatchRole.Shieldbearer)
        {
            if (ctx.ShieldsLeft > 0)
                tools.Add(Tool("raise_shield", $"Shield your own igloo tonight: nobody can enter it. Uses left: {ctx.ShieldsLeft}."));
            return tools;
        }
        if (targets.Count == 0)
            return tools;
        tools.Add(Tool("use_role", UseRoleDescription(ctx.SeenRole),
            new JObject { ["target"] = TargetSchema(ctx, targets, "The player's color.") }, "target"));
        if (ctx.RedTraitor)
            tools.Add(Tool("knock_out", "Instead of your role: visit this player's igloo and knock out whoever is inside.",
                new JObject { ["target"] = TargetSchema(ctx, targets, "The player's color.") }, "target"));
        return tools;
    }

    // The first valid night call; false when there is none (the caller falls back).
    public static bool ParseNight(BotContext ctx, IReadOnlyList<BotToolCall> calls, out NightChoice choice, out string note)
    {
        choice = NightChoice.Home;
        note = null;
        foreach (BotToolCall call in calls)
        {
            note = call.Text("note");
            switch (call.Name)
            {
                case "stay_home":
                    choice = NightChoice.Home;
                    return true;
                case "go_fishing":
                    choice = NightChoice.Fishing;
                    return true;
                case "raise_shield" when ctx.SeenRole == MatchRole.Shieldbearer:
                    choice = NightChoice.UseRole(ctx.Self);
                    return true;
                case "use_role" when TryTarget(ctx, call.Text("target"), out int target):
                    choice = NightChoice.UseRole(target);
                    return true;
                case "knock_out" when ctx.RedTraitor && TryTarget(ctx, call.Text("target"), out int target):
                    choice = NightChoice.KnockOut(target);
                    return true;
            }
        }
        return false;
    }

    private static bool TryTarget(BotContext ctx, string color, out int slot)
    {
        slot = -1;
        if (string.IsNullOrEmpty(color))
            return false;
        foreach (BotSeat seat in ctx.Seats)
            if (seat.In && seat.Slot != ctx.Self && (string.Equals(ColorText(ctx, seat.Color), color.Trim(),
                    System.StringComparison.OrdinalIgnoreCase) || string.Equals(ColorKey(seat.Color), color.Trim(),
                    System.StringComparison.OrdinalIgnoreCase)))
            {
                slot = seat.Slot;
                return true;
            }
        return false;
    }

    // ---- Day ----

    public static string DayPrompt(BotContext ctx, bool getReady)
    {
        var text = new StringBuilder(State(ctx));
        text.AppendLine();
        if (getReady)
        {
            text.AppendLine($"NOW: the first day, everyone just learned their role. Short chat only, no vote; night falls in {ctx.SecondsLeft:0} s.");
            text.AppendLine("Most players say nothing yet. If you talk, keep it short, do not greet and do not reveal or hint at your role; otherwise call stay_silent.");
        }
        else
        {
            text.AppendLine($"NOW: day {ctx.Round}, talk and vote, {ctx.SecondsLeft:0} s left.");
            var votes = new StringBuilder();
            foreach (BotSeat seat in ctx.Seats)
                if (seat.In && ctx.VoteCounts != null && seat.Slot < ctx.VoteCounts.Length && ctx.VoteCounts[seat.Slot] > 0)
                    votes.Append($"{ColorText(ctx, seat.Color)} {ctx.VoteCounts[seat.Slot]}, ");
            text.AppendLine($"Votes so far (count per igloo, voters are not shown): {(votes.Length > 0 ? votes.ToString() : "none, ")}Skip pressed {ctx.SkipCount}.");
            text.AppendLine("Your vote: " + (ctx.Vote >= 0 ? Who(ctx, ctx.Vote) : ctx.Skipped ? "Skip" : "none yet (counts as Skip)"));
            int stillIn = ctx.Seats.FindAll(seat => seat.In).Count;
            text.AppendLine($"Skip pressed by {ctx.SkipCount} of the {stillIn} players still in" + (ctx.Skipped ? " (you included)." : "."));
            if (!ctx.Skipped && 2 * ctx.SkipCount <= stillIn && 2 * (ctx.SkipCount + 1) > stillIn)
                text.AppendLine("If you press Skip too, more than half have skipped: the day ends in a few seconds and night falls.");
            text.AppendLine("You may call send_chat and a vote tool together, or stay_silent. Vote when you are fairly sure, or near the end.");
            text.AppendLine("If your message says to skip, or to vote someone out, set my_vote in send_chat to match: people do what they say.");
        }
        if (!string.IsNullOrEmpty(ctx.Mood))
            text.AppendLine("Your mood right now (only the tone, if you talk): " + ctx.Mood + ".");
        if (!string.IsNullOrEmpty(ctx.Trigger))
            text.AppendLine("Why you are asked now: " + ctx.Trigger);
        return text.ToString();
    }

    private const string KeepVote = "keep", SkipVote = "skip", WithdrawVote = "withdraw";

    public static JArray DayTools(BotContext ctx, bool getReady)
    {
        var chat = new JObject
        {
            ["text"] = new JObject { ["type"] = "string", ["description"] = $"The message, at most {ChatRules.MaxLength} characters." },
        };
        List<int> targets = Targets(ctx);
        if (!getReady)
            chat["my_vote"] = MyVoteSchema(ctx, targets);
        var tools = new JArray
        {
            // While voting the message carries the bot's vote too (required): models wrote "let's skip" and never
            // called skip_vote; a field they must fill is never forgotten.
            getReady ? Tool("send_chat", "Post one chat message.", chat, "text")
                : Tool("send_chat", "Post one chat message, and say what you do with your vote at the same time.", chat, "text", "my_vote"),
            Tool("stay_silent", "Say nothing right now."),
        };
        if (getReady)
            return tools;
        if (targets.Count > 0)
            tools.Add(Tool("vote", "Vote to send this player into the ice hole (moves your vote if you already voted).",
                new JObject { ["target"] = TargetSchema(ctx, targets, "The player's color.") }, "target"));
        if (!ctx.Skipped)
            tools.Add(Tool("skip_vote", "Press Skip: you vote to send nobody today."));
        if (ctx.Vote >= 0 || ctx.Skipped)
            tools.Add(Tool("withdraw_vote", "Take back your vote or your Skip."));
        return tools;
    }

    // "keep" first (the usual answer), then Skip/withdraw when they apply, then the players' colors (shuffled).
    private static JObject MyVoteSchema(BotContext ctx, List<int> targets)
    {
        var values = new JArray { KeepVote };
        if (!ctx.Skipped)
            values.Add(SkipVote);
        if (ctx.Vote >= 0 || ctx.Skipped)
            values.Add(WithdrawVote);
        foreach (JToken color in (JArray)TargetSchema(ctx, targets, "")["enum"])
            values.Add(color);
        return new JObject
        {
            ["type"] = "string",
            ["enum"] = values,
            ["description"] = "What you do with your vote now: 'keep' leaves it as it is (the usual answer); 'skip' presses Skip; "
                + "'withdraw' takes back your vote or Skip; a color votes that player out. If your message says to skip "
                + "or to vote someone out, this must match it.",
        };
    }

    public static BotDayDecision ParseDay(BotContext ctx, IReadOnlyList<BotToolCall> calls, bool getReady)
    {
        var decision = new BotDayDecision();
        foreach (BotToolCall call in calls)
        {
            decision.Note = call.Text("note") ?? decision.Note;
            switch (call.Name)
            {
                case "send_chat":
                    string raw = call.Text("text");
                    if (raw != null && raw.Length > ChatRules.MaxLength)
                        raw = raw.Substring(0, ChatRules.MaxLength);
                    if (decision.Chat == null && ChatRules.TryNormalize(raw, out string text))
                        decision.Chat = text.Trim('"');
                    string myVote = getReady ? null : call.Text("my_vote")?.Trim();
                    if (string.Equals(myVote, SkipVote, System.StringComparison.OrdinalIgnoreCase))
                        (decision.Vote, decision.Skip, decision.Withdraw) = (-1, true, false);
                    else if (string.Equals(myVote, WithdrawVote, System.StringComparison.OrdinalIgnoreCase))
                        (decision.Vote, decision.Skip, decision.Withdraw) = (-1, false, true);
                    else if (!string.IsNullOrEmpty(myVote) && !string.Equals(myVote, KeepVote, System.StringComparison.OrdinalIgnoreCase)
                        && TryTarget(ctx, myVote, out int chosen))
                        (decision.Vote, decision.Skip, decision.Withdraw) = (chosen, false, false);
                    break;
                case "vote" when !getReady && TryTarget(ctx, call.Text("target"), out int target):
                    (decision.Vote, decision.Skip, decision.Withdraw) = (target, false, false);
                    break;
                case "skip_vote" when !getReady:
                    (decision.Vote, decision.Skip, decision.Withdraw) = (-1, true, false);
                    break;
                case "withdraw_vote" when !getReady:
                    (decision.Vote, decision.Skip, decision.Withdraw) = (-1, false, true);
                    break;
            }
        }
        if (decision.Chat != null && decision.Chat.Length == 0)
            decision.Chat = null;
        return decision;
    }
}

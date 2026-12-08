using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// The live match's messages, host-authoritative over NGO named messages (beside MatchChat and MatchRoleService
// on the NetworkManager object). Only transport and the host's inbox live here; MatchTimeline runs the match.
// - Clock: the host starts the match clock once every player has loaded Game and shares the NGO server time it
//   started at (and every later shift: a day ended by Skip). Every client runs the same steps from it.
// - Night: clients send their pick while choosing (the latest one counts); the host resolves the night when the
//   role step starts and sends each player only its own view (NightPlayback.ViewFor). Morning: who is knocked
//   out and how their roles show (everyone), plus the player's own fish and shields.
// - Day: clients send their vote or Skip; the host applies it and shares the vote table. At the end of the day
//   the host sends who was voted out (or nobody) and the shown role.
// - A player who leaves mid-match is out (Left). Game end: the winner and every player's real role.
// Nothing here trusts a client's slot: the sender comes from NGO and maps to the frozen roster.
[RequireComponent(typeof(NetworkManager), typeof(LobbyProfiles))]
public sealed class MatchFlowService : MonoBehaviour
{
    private const string SyncMessage = "Match.Flow.Sync.v1";
    private const string ClockMessage = "Match.Flow.Clock.v1";
    private const string ChoiceMessage = "Match.Flow.Choice.v1";
    private const string NightMessage = "Match.Flow.Night.v1";
    private const string MorningMessage = "Match.Flow.Morning.v1";
    private const string VoteMessage = "Match.Flow.Vote.v1";
    private const string VotesMessage = "Match.Flow.Votes.v1";
    private const string VoteResultMessage = "Match.Flow.VoteResult.v1";
    private const string LeftMessage = "Match.Flow.Left.v1";
    private const string EndMessage = "Match.Flow.End.v1";
    private static readonly string[] MessageNames =
    {
        SyncMessage, ClockMessage, ChoiceMessage, NightMessage, MorningMessage, VoteMessage, VotesMessage,
        VoteResultMessage, LeftMessage, EndMessage,
    };
    private const int SmallBytes = 64;
    private const int LargeBytes = 1024;

    // Vote table values besides a slot.
    public const int NoVote = -1, SkipVote = -2;

    public readonly struct ClockState
    {
        public readonly double Started;       // NGO server time when getting ready started
        public readonly int SkippedRound;     // a day ended by Skip: that round's dusk starts from SkippedFrom
        public readonly float SkippedFrom;
        public readonly int ShortDayRound;    // a day ended early by a majority: its vote result starts from
        public readonly float ShortDayFrom;   // ShortDayFrom (the hour the day had reached)

        public ClockState(double started, int skippedRound, float skippedFrom, int shortDayRound = -1,
            float shortDayFrom = 0f)
        {
            Started = started;
            SkippedRound = skippedRound;
            SkippedFrom = skippedFrom;
            ShortDayRound = shortDayRound;
            ShortDayFrom = shortDayFrom;
        }
    }

    public sealed class Morning
    {
        public int Round;
        public int Fish;
        public int ShieldsLeft;
        public List<int> KnockedOut = new();
        public List<RoleReveal> Reveals = new();
    }

    public sealed class End
    {
        public MatchWinner Winner;
        public DealtRole[] Roles;
        public OutCause[] Out;
    }

    private NetworkManager network;
    private LobbyProfiles profiles;
    private bool registered;
    private readonly Dictionary<int, NightChoice> choices = new();
    private int choicesRound = -1;
    private readonly HashSet<int> outSlots = new();

    public bool IsHost => network != null && network.IsServer;
    public double Now => network.ServerTime.Time;
    // Host: every player has loaded the Game scene (or timed out); the clock may start.
    public bool AllLoaded { get; private set; }
    // No chat from dusk until the day starts (user requirement), set from each side's own match clock: a
    // player knocked out at night stays able to chat until the morning marks it out, and could have told
    // what it learned that night before anyone knew it was out.
    public bool ChatClosed { get; set; }
    public ClockState? Clock { get; private set; }
    public event Action ClockChanged;
    public event Action<NightResult> NightReceived;
    public event Action<Morning> MorningReceived;
    public event Action<int, int[]> VotesReceived;          // round, vote per slot
    public event Action<int, int, RoleReveal> VoteResultReceived; // round, slot or -1, shown role
    public event Action<int> PlayerLeft;                     // slot (host: disconnected; client: told)
    public event Action<End> EndReceived;
    public event Action<int, int> HostVoteRequested;         // host: slot, value (slot, NoVote or SkipVote)
    // Raised when a player is out (knocked out, voted out, left): chat refuses out players.
    public event Action OutChanged;

    private void Awake()
    {
        network = GetComponent<NetworkManager>();
        profiles = GetComponent<LobbyProfiles>();
        network.OnServerStarted += OnServerStarted;
        network.OnClientStarted += RegisterMessages;
        network.OnClientStopped += OnStopped;
        network.OnClientDisconnectCallback += OnDisconnected;
        profiles.Changed += OnProfilesChanged;
    }

    private void OnServerStarted()
    {
        RegisterMessages();
        network.SceneManager.OnLoadEventCompleted += OnLoadEventCompleted;
    }

    private void RegisterMessages()
    {
        if (registered)
            return;
        var messaging = network.CustomMessagingManager;
        messaging.RegisterNamedMessageHandler(SyncMessage, ReceiveSync);
        messaging.RegisterNamedMessageHandler(ClockMessage, ReceiveClock);
        messaging.RegisterNamedMessageHandler(ChoiceMessage, ReceiveChoice);
        messaging.RegisterNamedMessageHandler(NightMessage, ReceiveNight);
        messaging.RegisterNamedMessageHandler(MorningMessage, ReceiveMorning);
        messaging.RegisterNamedMessageHandler(VoteMessage, ReceiveVote);
        messaging.RegisterNamedMessageHandler(VotesMessage, ReceiveVotes);
        messaging.RegisterNamedMessageHandler(VoteResultMessage, ReceiveVoteResult);
        messaging.RegisterNamedMessageHandler(LeftMessage, ReceiveLeft);
        messaging.RegisterNamedMessageHandler(EndMessage, ReceiveEnd);
        registered = true;
    }

    private void OnStopped(bool wasHost)
    {
        if (wasHost && network.SceneManager != null)
            network.SceneManager.OnLoadEventCompleted -= OnLoadEventCompleted;
        registered = false;
        Clear();
    }

    // A new match starts with a locked roster; the lobby (unlocked) forgets the last one.
    private void OnProfilesChanged()
    {
        if (!profiles.Roster.IsLocked)
            Clear();
    }

    private void Clear()
    {
        AllLoaded = false;
        ChatClosed = false;
        Clock = null;
        choices.Clear();
        choicesRound = -1;
        outSlots.Clear();
    }

    private void OnLoadEventCompleted(string sceneName, LoadSceneMode mode, List<ulong> completed, List<ulong> timedOut)
    {
        if (sceneName == RoomSessionManager.GameScene && profiles.Roster.IsLocked)
            AllLoaded = true;
    }

    private void OnDisconnected(ulong clientId)
    {
        if (!network.IsServer || clientId == network.LocalClientId || !profiles.Roster.IsLocked)
            return;
        int slot = SlotOf(clientId);
        if (slot >= 0)
            PlayerLeft?.Invoke(slot);
    }

    // Host only: whether a slot is an LLM player (run on the host; clients never know).
    public bool IsBotSlot(int slot)
    {
        var players = profiles.Roster.Players;
        return network != null && network.IsServer && slot >= 0 && slot < players.Count
            && profiles.IsBot(players[slot].ClientId);
    }

    // Host only: an LLM player's vote, Skip (SkipVote) or neither (NoVote), applied like a client's.
    public void SubmitBotVote(int slot, int value)
    {
        if (IsBotSlot(slot) && VotingRound >= 0)
            HostVoteRequested?.Invoke(slot, value);
    }

    // Roster order is slot order (GameLayout draws it the same way).
    public int SlotOf(ulong clientId)
    {
        var players = profiles.Roster.Players;
        for (int i = 0; i < players.Count; i++)
            if (players[i].ClientId == clientId)
                return i;
        return -1;
    }

    private bool TryClientOf(int slot, out ulong clientId)
    {
        var players = profiles.Roster.Players;
        clientId = slot >= 0 && slot < players.Count ? players[slot].ClientId : 0;
        return slot >= 0 && slot < players.Count && clientId != network.LocalClientId
            && network.ConnectedClients.ContainsKey(clientId);
    }

    private List<ulong> OtherClients()
    {
        var targets = new List<ulong>();
        foreach (var id in network.ConnectedClientsIds)
            if (id != network.LocalClientId && SlotOf(id) >= 0)
                targets.Add(id);
        return targets;
    }

    private void SendToOthers(string name, FastBufferWriter writer)
    {
        var targets = OtherClients();
        if (targets.Count > 0)
            network.CustomMessagingManager.SendNamedMessage(name, targets, writer, NetworkDelivery.ReliableFragmentedSequenced);
    }

    private void SendTo(int slot, string name, FastBufferWriter writer)
    {
        if (TryClientOf(slot, out ulong id))
            network.CustomMessagingManager.SendNamedMessage(name, id, writer, NetworkDelivery.ReliableFragmentedSequenced);
    }

    private bool FromHost(ulong sender) => !network.IsServer && sender == NetworkManager.ServerClientId;

    // Out players (both sides): the host marks them as it tells everyone; clients as they hear it.
    public bool IsOut(int slot) => outSlots.Contains(slot);
    public bool IsOutClient(ulong clientId) => outSlots.Contains(SlotOf(clientId));

    private void MarkOut(int slot)
    {
        if (slot >= 0 && outSlots.Add(slot))
            OutChanged?.Invoke();
    }

    // --- Clock ---

    // Client: asks for the clock once the Game scene is ready (one sent before it loaded is kept anyway).
    public void RequestSync()
    {
        if (network == null || !network.IsConnectedClient || network.IsServer)
            return;
        using var writer = new FastBufferWriter(SmallBytes, Allocator.Temp);
        network.CustomMessagingManager.SendNamedMessage(SyncMessage, NetworkManager.ServerClientId, writer);
    }

    private void ReceiveSync(ulong sender, FastBufferReader reader)
    {
        if (!network.IsServer || !Clock.HasValue || SlotOf(sender) < 0)
            return;
        using var writer = WriteClock(Clock.Value);
        network.CustomMessagingManager.SendNamedMessage(ClockMessage, sender, writer);
    }

    // Host: the clock (match start or a shift); every client follows it.
    public void SetClock(ClockState clock)
    {
        if (!network.IsServer)
            return;
        Clock = clock;
        using var writer = WriteClock(clock);
        SendToOthers(ClockMessage, writer);
        ClockChanged?.Invoke();
    }

    private static FastBufferWriter WriteClock(ClockState clock)
    {
        var writer = new FastBufferWriter(SmallBytes, Allocator.Temp);
        writer.WriteValueSafe(clock.Started);
        writer.WriteValueSafe(clock.SkippedRound);
        writer.WriteValueSafe(clock.SkippedFrom);
        writer.WriteValueSafe(clock.ShortDayRound);
        writer.WriteValueSafe(clock.ShortDayFrom);
        return writer;
    }

    private void ReceiveClock(ulong sender, FastBufferReader reader)
    {
        if (!FromHost(sender))
            return;
        if (!TryRead(() =>
            {
                reader.ReadValueSafe(out double started);
                reader.ReadValueSafe(out int round);
                reader.ReadValueSafe(out float from);
                reader.ReadValueSafe(out int shortRound);
                reader.ReadValueSafe(out float shortFrom);
                Clock = new ClockState(started, round, from, shortRound, shortFrom);
            }))
            return;
        ClockChanged?.Invoke();
    }

    // --- Night ---

    // Client (or the host for itself): the current pick for `round`; the latest one counts.
    public void SendChoice(int round, NightChoice choice)
    {
        if (network.IsServer)
        {
            StoreChoice(SlotOf(network.LocalClientId), round, choice);
            return;
        }
        using var writer = new FastBufferWriter(SmallBytes, Allocator.Temp);
        writer.WriteValueSafe(round);
        writer.WriteValueSafe((byte)choice.Plan);
        writer.WriteValueSafe(choice.Target);
        network.CustomMessagingManager.SendNamedMessage(ChoiceMessage, NetworkManager.ServerClientId, writer);
    }

    private void ReceiveChoice(ulong sender, FastBufferReader reader)
    {
        if (!network.IsServer)
            return;
        TryRead(() =>
        {
            reader.ReadValueSafe(out int round);
            reader.ReadValueSafe(out byte plan);
            reader.ReadValueSafe(out int target);
            if (plan > (byte)NightPlan.KnockOut)
                return;
            var choice = (NightPlan)plan switch
            {
                NightPlan.Fish => NightChoice.Fishing,
                NightPlan.Role => NightChoice.UseRole(target),
                NightPlan.KnockOut => NightChoice.KnockOut(target),
                _ => NightChoice.Home,
            };
            StoreChoice(SlotOf(sender), round, choice);
        });
    }

    private void StoreChoice(int slot, int round, NightChoice choice)
    {
        if (slot < 0)
            return;
        if (round != choicesRound)
        {
            choices.Clear();
            choicesRound = round;
        }
        choices[slot] = choice;
    }

    // Host: a player's last pick for `round` (validated later by NightResolver), Home without one.
    public NightChoice ChoiceOf(int slot, int round) =>
        round == choicesRound && choices.TryGetValue(slot, out var choice) ? choice : NightChoice.Home;

    // Host: a player's own view of the resolved night.
    public void SendNight(int slot, NightResult view)
    {
        if (!network.IsServer)
            return;
        using var writer = new FastBufferWriter(LargeBytes, Allocator.Temp, 16 * LargeBytes);
        WriteNight(writer, view);
        SendTo(slot, NightMessage, writer);
    }

    private void ReceiveNight(ulong sender, FastBufferReader reader)
    {
        if (!FromHost(sender))
            return;
        NightResult view = null;
        if (TryRead(() => view = ReadNight(reader)) && view != null)
            NightReceived?.Invoke(view);
    }

    // A player's view (NightPlayback.ViewFor): the night, the player count, its own outcome and the visits it
    // may see. Public for the checks.
    public static void WriteNight(FastBufferWriter writer, NightResult view)
    {
        int local = Array.FindIndex(view.Players, p => p.TookPart);
        writer.WriteValueSafe(view.Night);
        writer.WriteValueSafe((byte)view.Players.Length);
        writer.WriteValueSafe((sbyte)local);
        if (local >= 0)
        {
            NightOutcome me = view.Players[local];
            writer.WriteValueSafe((byte)me.Plan);
            writer.WriteValueSafe((byte)me.Act);
            writer.WriteValueSafe((sbyte)me.Target);
            writer.WriteValueSafe((byte)me.Blocked);
            writer.WriteValueSafe(me.KeptHome);
            writer.WriteValueSafe(me.Shielded);
            writer.WriteValueSafe((byte)me.Fishing);
            writer.WriteValueSafe(me.Success);
            writer.WriteValueSafe((sbyte)me.TrackedTo);
            writer.WriteValueSafe((sbyte)(me.Visitors?.Length ?? -1));
            if (me.Visitors != null)
                foreach (Sighting sighting in me.Visitors)
                {
                    writer.WriteValueSafe((byte)sighting.Visitor);
                    writer.WriteValueSafe((byte)sighting.Seen);
                }
            writer.WriteValueSafe(me.Roles != null);
            if (me.Roles != null)
                foreach (DealtRole role in me.Roles)
                    WriteRole(writer, role);
        }
        writer.WriteValueSafe((byte)view.Visits.Count);
        foreach (NightVisit visit in view.Visits)
        {
            writer.WriteValueSafe((byte)visit.Visitor);
            writer.WriteValueSafe((byte)visit.Target);
            writer.WriteValueSafe((byte)visit.Act);
            writer.WriteValueSafe((byte)visit.Blocked);
        }
    }

    public static NightResult ReadNight(FastBufferReader reader)
    {
        reader.ReadValueSafe(out int night);
        reader.ReadValueSafe(out byte count);
        reader.ReadValueSafe(out sbyte local);
        if (count < RoomSessionManager.MinPlayers || count > RoomSessionManager.MaxPlayers || local >= count)
            return null;
        var view = new NightResult { Night = night, Players = new NightOutcome[count] };
        if (local >= 0)
        {
            var me = new NightOutcome { TookPart = true };
            reader.ReadValueSafe(out byte plan);
            reader.ReadValueSafe(out byte act);
            reader.ReadValueSafe(out sbyte target);
            reader.ReadValueSafe(out byte blocked);
            reader.ReadValueSafe(out me.KeptHome);
            reader.ReadValueSafe(out me.Shielded);
            reader.ReadValueSafe(out byte fishing);
            reader.ReadValueSafe(out me.Success);
            reader.ReadValueSafe(out sbyte trackedTo);
            reader.ReadValueSafe(out sbyte visitors);
            (me.Plan, me.Act, me.Target, me.Blocked, me.Fishing, me.TrackedTo) =
                ((NightPlan)plan, (NightAct)act, target, (BlockReason)blocked, (FishingResult)fishing, trackedTo);
            if (visitors >= 0)
            {
                me.Visitors = new Sighting[visitors];
                for (int i = 0; i < visitors; i++)
                {
                    reader.ReadValueSafe(out byte visitor);
                    reader.ReadValueSafe(out byte seen);
                    if (visitor >= count)
                        return null;
                    me.Visitors[i] = new Sighting { Visitor = visitor, Seen = (SightingKind)seen };
                }
            }
            reader.ReadValueSafe(out bool hasRoles);
            if (hasRoles)
                me.Roles = new[] { ReadRole(reader), ReadRole(reader) };
            if (me.Target >= count)
                return null;
            view.Players[local] = me;
        }
        reader.ReadValueSafe(out byte visits);
        for (int i = 0; i < visits; i++)
        {
            reader.ReadValueSafe(out byte visitor);
            reader.ReadValueSafe(out byte target);
            reader.ReadValueSafe(out byte act);
            reader.ReadValueSafe(out byte blocked);
            if (visitor >= count || target >= count)
                return null;
            view.Visits.Add(new NightVisit
            {
                Visitor = visitor, Target = target, Act = (NightAct)act, Blocked = (BlockReason)blocked,
            });
        }
        return view;
    }

    // Host: the morning for one player (knock-outs and reveals are the same for everyone).
    public void SendMorning(int slot, Morning morning)
    {
        if (!network.IsServer)
            return;
        foreach (int knocked in morning.KnockedOut)
            MarkOut(knocked);
        using var writer = new FastBufferWriter(LargeBytes, Allocator.Temp, 4 * LargeBytes);
        writer.WriteValueSafe(morning.Round);
        writer.WriteValueSafe((byte)morning.Fish);
        writer.WriteValueSafe((byte)morning.ShieldsLeft);
        writer.WriteValueSafe((byte)morning.KnockedOut.Count);
        foreach (int knocked in morning.KnockedOut)
            writer.WriteValueSafe((byte)knocked);
        writer.WriteValueSafe((byte)morning.Reveals.Count);
        foreach (RoleReveal reveal in morning.Reveals)
            WriteReveal(writer, reveal);
        SendTo(slot, MorningMessage, writer);
    }

    private void ReceiveMorning(ulong sender, FastBufferReader reader)
    {
        if (!FromHost(sender))
            return;
        var morning = new Morning();
        if (!TryRead(() =>
            {
                reader.ReadValueSafe(out morning.Round);
                reader.ReadValueSafe(out byte fish);
                reader.ReadValueSafe(out byte shields);
                (morning.Fish, morning.ShieldsLeft) = (fish, shields);
                reader.ReadValueSafe(out byte knocked);
                for (int i = 0; i < knocked; i++)
                {
                    reader.ReadValueSafe(out byte slot);
                    morning.KnockedOut.Add(slot);
                }
                reader.ReadValueSafe(out byte reveals);
                for (int i = 0; i < reveals; i++)
                    morning.Reveals.Add(ReadReveal(reader));
            }))
            return;
        foreach (int knocked in morning.KnockedOut)
            MarkOut(knocked);
        MorningReceived?.Invoke(morning);
    }

    // --- Day vote ---

    // Client (or the host for itself): its vote (a slot), NoVote or SkipVote for `round`.
    public void SendVote(int round, int value)
    {
        if (network.IsServer)
        {
            HostVoteRequested?.Invoke(SlotOf(network.LocalClientId), value);
            return;
        }
        using var writer = new FastBufferWriter(SmallBytes, Allocator.Temp);
        writer.WriteValueSafe(round);
        writer.WriteValueSafe((sbyte)value);
        network.CustomMessagingManager.SendNamedMessage(VoteMessage, NetworkManager.ServerClientId, writer);
    }

    // Host: the round whose votes it accepts (MatchTimeline sets it while the day's vote runs; -1 otherwise).
    public int VotingRound { get; set; } = -1;

    private void ReceiveVote(ulong sender, FastBufferReader reader)
    {
        if (!network.IsServer)
            return;
        TryRead(() =>
        {
            reader.ReadValueSafe(out int round);
            reader.ReadValueSafe(out sbyte value);
            int slot = SlotOf(sender);
            if (slot >= 0 && round == VotingRound && !IsOut(slot))
                HostVoteRequested?.Invoke(slot, value);
        });
    }

    // Host: the whole vote table (one value per slot).
    public void SendVotes(int round, int[] table)
    {
        if (!network.IsServer)
            return;
        using var writer = new FastBufferWriter(SmallBytes, Allocator.Temp);
        writer.WriteValueSafe(round);
        writer.WriteValueSafe((byte)table.Length);
        foreach (int value in table)
            writer.WriteValueSafe((sbyte)value);
        SendToOthers(VotesMessage, writer);
    }

    private void ReceiveVotes(ulong sender, FastBufferReader reader)
    {
        if (!FromHost(sender))
            return;
        int round = 0;
        int[] table = null;
        if (TryRead(() =>
            {
                reader.ReadValueSafe(out round);
                reader.ReadValueSafe(out byte count);
                if (count > RoomSessionManager.MaxPlayers)
                    return;
                table = new int[count];
                for (int i = 0; i < count; i++)
                {
                    reader.ReadValueSafe(out sbyte value);
                    table[i] = value;
                }
            }) && table != null)
            VotesReceived?.Invoke(round, table);
    }

    // Host: the end of the day's vote: who goes (-1 nobody) and the role everyone sees.
    public void SendVoteResult(int round, int slot, RoleReveal reveal)
    {
        if (!network.IsServer)
            return;
        MarkOut(slot);
        using var writer = new FastBufferWriter(SmallBytes, Allocator.Temp);
        writer.WriteValueSafe(round);
        writer.WriteValueSafe((sbyte)slot);
        if (slot >= 0)
            WriteReveal(writer, reveal);
        SendToOthers(VoteResultMessage, writer);
    }

    private void ReceiveVoteResult(ulong sender, FastBufferReader reader)
    {
        if (!FromHost(sender))
            return;
        int round = 0, slot = -1;
        RoleReveal reveal = default;
        if (!TryRead(() =>
            {
                reader.ReadValueSafe(out round);
                reader.ReadValueSafe(out sbyte voted);
                slot = voted;
                if (slot >= 0)
                    reveal = ReadReveal(reader);
            }))
            return;
        MarkOut(slot);
        VoteResultReceived?.Invoke(round, slot, reveal);
    }

    // --- Leaving and the end ---

    // Host: a player left the match (it is out).
    public void SendLeft(int slot)
    {
        if (!network.IsServer)
            return;
        MarkOut(slot);
        using var writer = new FastBufferWriter(SmallBytes, Allocator.Temp);
        writer.WriteValueSafe((byte)slot);
        SendToOthers(LeftMessage, writer);
    }

    private void ReceiveLeft(ulong sender, FastBufferReader reader)
    {
        if (!FromHost(sender))
            return;
        int slot = -1;
        if (!TryRead(() =>
            {
                reader.ReadValueSafe(out byte left);
                slot = left;
            }))
            return;
        MarkOut(slot);
        PlayerLeft?.Invoke(slot);
    }

    // Host: the winner and every player's real role and how it left.
    public void SendEnd(MatchWinner winner, MatchState match)
    {
        if (!network.IsServer)
            return;
        using var writer = new FastBufferWriter(SmallBytes * 2, Allocator.Temp);
        writer.WriteValueSafe((byte)winner);
        writer.WriteValueSafe((byte)match.Count);
        for (int i = 0; i < match.Count; i++)
        {
            DealtRole role = match[i].Role;
            WriteRole(writer, new DealtRole(role.Role, role.TraitorForm));
            WriteRole(writer, new DealtRole(role.Seen, role.SeenTraitorForm));
            writer.WriteValueSafe((byte)match[i].Out);
        }
        SendToOthers(EndMessage, writer);
    }

    private void ReceiveEnd(ulong sender, FastBufferReader reader)
    {
        if (!FromHost(sender))
            return;
        End end = null;
        if (!TryRead(() =>
            {
                reader.ReadValueSafe(out byte winner);
                reader.ReadValueSafe(out byte count);
                if (count < RoomSessionManager.MinPlayers || count > RoomSessionManager.MaxPlayers)
                    return;
                var result = new End
                {
                    Winner = (MatchWinner)winner, Roles = new DealtRole[count], Out = new OutCause[count],
                };
                for (int i = 0; i < count; i++)
                {
                    DealtRole real = ReadRole(reader);
                    DealtRole seen = ReadRole(reader);
                    reader.ReadValueSafe(out byte cause);
                    result.Roles[i] = new DealtRole(real.Role, real.TraitorForm, seen.Role, seen.TraitorForm);
                    result.Out[i] = (OutCause)cause;
                }
                end = result;
            }) || end == null)
            return;
        EndReceived?.Invoke(end);
    }

    // --- Encoding ---

    private static void WriteRole(FastBufferWriter writer, DealtRole role)
    {
        writer.WriteValueSafe((byte)role.Role);
        writer.WriteValueSafe(role.TraitorForm);
    }

    private static DealtRole ReadRole(FastBufferReader reader)
    {
        reader.ReadValueSafe(out byte value);
        reader.ReadValueSafe(out bool traitorForm);
        if (!Enum.IsDefined(typeof(MatchRole), (int)value))
            throw new ArgumentException("Unknown role.");
        return new DealtRole((MatchRole)value, traitorForm);
    }

    private static void WriteReveal(FastBufferWriter writer, RoleReveal reveal)
    {
        writer.WriteValueSafe((byte)reveal.Player);
        writer.WriteValueSafe(reveal.Hidden);
        writer.WriteValueSafe(reveal.Framed);
        WriteRole(writer, reveal.Hidden ? new DealtRole(MatchRole.Doctor, false) : reveal.Shown);
    }

    private static RoleReveal ReadReveal(FastBufferReader reader)
    {
        reader.ReadValueSafe(out byte player);
        reader.ReadValueSafe(out bool hidden);
        reader.ReadValueSafe(out bool framed);
        DealtRole shown = ReadRole(reader);
        return hidden ? RoleReveal.HiddenRole(player) : new RoleReveal(player, false, framed, shown);
    }

    private static bool TryRead(Action read)
    {
        try
        {
            read();
            return true;
        }
        catch (Exception exception) when (exception is OverflowException || exception is ArgumentException
            || exception is IndexOutOfRangeException)
        {
            Debug.LogWarning("Ignored a malformed match message.");
            return false;
        }
    }

    private void OnDestroy()
    {
        if (profiles != null)
            profiles.Changed -= OnProfilesChanged;
        if (network == null)
            return;
        network.OnServerStarted -= OnServerStarted;
        network.OnClientStarted -= RegisterMessages;
        network.OnClientStopped -= OnStopped;
        network.OnClientDisconnectCallback -= OnDisconnected;
        if (network.SceneManager != null)
            network.SceneManager.OnLoadEventCompleted -= OnLoadEventCompleted;
        if (registered && network.CustomMessagingManager != null)
            foreach (string name in MessageNames)
                network.CustomMessagingManager.UnregisterNamedMessageHandler(name);
    }
}

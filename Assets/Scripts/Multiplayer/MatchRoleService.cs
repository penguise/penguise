using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

// Host-authoritative role dealing over NGO named messages (beside MatchChat on the NetworkManager object).
// When the match roster locks, the host deals every participant a role (RoleDeck, with the memory of each
// player's previous match in this room) and sends each player only what that player may see: its own role
// as it believes it (a Fool gets its believed role, never "Fool"). Nobody else's role ever leaves the host
// until the host reveals it (Reveal: a player who is out, to everyone). Clients also ask for their role
// when the Game scene starts, so a role sent before a handler was ready is never lost. Roles are cleared
// when a start is cancelled or the connection stops; the previous-match memory lives while the host runs.
[RequireComponent(typeof(NetworkManager), typeof(LobbyProfiles))]
public sealed class MatchRoleService : MonoBehaviour
{
    private const string RequestMessageName = "Match.Role.Request.v1";
    private const string AssignMessageName = "Match.Role.Assign.v1";
    private const string RevealMessageName = "Match.Role.Reveal.v1";
    private const int PayloadBytes = 32;

    private readonly Dictionary<ulong, DealtRole> hostRoles = new Dictionary<ulong, DealtRole>();
    private readonly Dictionary<ulong, DealtRole> previousRoles = new Dictionary<ulong, DealtRole>();
    private readonly Dictionary<ulong, DealtRole> revealed = new Dictionary<ulong, DealtRole>();
    private readonly System.Random random = new System.Random();
    private NetworkManager network;
    private LobbyProfiles profiles;
    private bool registered;
    private bool dealt;

    // The local player's role as it sees it (Seen); null until it arrives.
    public DealtRole? LocalRole { get; private set; }
    public event Action LocalRoleChanged;
    // A player who is out, with the role everyone now sees (client id, role).
    public event Action<ulong, DealtRole> Revealed;
    public IReadOnlyDictionary<ulong, DealtRole> RevealedRoles => revealed;

    private void Awake()
    {
        network = GetComponent<NetworkManager>();
        profiles = GetComponent<LobbyProfiles>();
        network.OnServerStarted += RegisterMessages;
        network.OnClientStarted += RegisterMessages;
        network.OnClientStopped += OnStopped;
        profiles.Changed += OnProfilesChanged;
    }

    private void RegisterMessages()
    {
        if (registered)
            return;
        network.CustomMessagingManager.RegisterNamedMessageHandler(RequestMessageName, ReceiveRequest);
        network.CustomMessagingManager.RegisterNamedMessageHandler(AssignMessageName, ReceiveAssign);
        network.CustomMessagingManager.RegisterNamedMessageHandler(RevealMessageName, ReceiveReveal);
        registered = true;
    }

    private void OnStopped(bool wasHost)
    {
        registered = false;
        Clear();
        previousRoles.Clear();
    }

    private void OnProfilesChanged()
    {
        bool locked = profiles.Roster.IsLocked;
        if (locked == dealt)
            return;
        if (locked && network.IsServer)
            HostDeal();
        else if (!locked)
            Clear();
    }

    private void Clear()
    {
        dealt = false;
        hostRoles.Clear();
        revealed.Clear();
        if (LocalRole == null)
            return;
        LocalRole = null;
        LocalRoleChanged?.Invoke();
    }

    // Host: deals the locked roster (in roster order) and sends each connected player its own role.
    private void HostDeal()
    {
        var players = profiles.Roster.Players;
        if (players.Count < RoomSessionManager.MinPlayers || players.Count > RoomSessionManager.MaxPlayers)
            return;
        var previous = new DealtRole?[players.Count];
        for (int i = 0; i < players.Count; i++)
            if (previousRoles.TryGetValue(players[i].ClientId, out var before))
                previous[i] = before;
        DealtRole[] roles = RoleDeck.DealMatch(players.Count, previous, random);
        hostRoles.Clear();
        revealed.Clear();
        for (int i = 0; i < players.Count; i++)
        {
            hostRoles[players[i].ClientId] = roles[i];
            previousRoles[players[i].ClientId] = roles[i];
        }
        dealt = true;
        foreach (var player in players)
            if (player.ClientId != network.LocalClientId && network.ConnectedClients.ContainsKey(player.ClientId))
                SendAssign(player.ClientId);
        SetLocal(hostRoles.TryGetValue(network.LocalClientId, out var own) ? own : (DealtRole?)null);
    }

    private void SetLocal(DealtRole? role)
    {
        // Only what the player may see: a Fool's real role never reaches its own client either.
        DealtRole? seen = role.HasValue ? new DealtRole(role.Value.Seen, role.Value.SeenTraitorForm) : (DealtRole?)null;
        if (Nullable.Equals(seen, LocalRole))
            return;
        LocalRole = seen;
        LocalRoleChanged?.Invoke();
    }

    // Client: asks the host for its role (once the Game scene is ready to show it).
    public void RequestRole()
    {
        if (network == null || !network.IsConnectedClient || network.IsServer || LocalRole.HasValue)
            return;
        using var writer = new FastBufferWriter(PayloadBytes, Allocator.Temp);
        network.CustomMessagingManager.SendNamedMessage(RequestMessageName, NetworkManager.ServerClientId, writer);
    }

    private void ReceiveRequest(ulong sender, FastBufferReader reader)
    {
        if (!network.IsServer || sender == network.LocalClientId || !dealt || !hostRoles.ContainsKey(sender))
            return;
        SendAssign(sender);
    }

    private void SendAssign(ulong clientId)
    {
        DealtRole role = hostRoles[clientId];
        using var writer = new FastBufferWriter(PayloadBytes, Allocator.Temp);
        writer.WriteValueSafe((byte)role.Seen);
        writer.WriteValueSafe(role.SeenTraitorForm);
        network.CustomMessagingManager.SendNamedMessage(AssignMessageName, clientId, writer);
    }

    private void ReceiveAssign(ulong sender, FastBufferReader reader)
    {
        if (network.IsServer || sender != NetworkManager.ServerClientId || !profiles.Roster.IsLocked)
            return;
        if (!TryReadRole(reader, out var role))
            return;
        dealt = true;
        SetLocal(role);
    }

    // Host only: shows a player's role to everyone (the player is out). `shown` is the role everyone sees;
    // by default the real one (the Cleaner and Framer will pass something else once their actions exist).
    public void Reveal(ulong clientId, DealtRole? shown = null)
    {
        if (!network.IsServer || !hostRoles.TryGetValue(clientId, out var real))
            return;
        DealtRole role = shown ?? new DealtRole(real.Role, real.TraitorForm);
        using var writer = new FastBufferWriter(PayloadBytes, Allocator.Temp);
        writer.WriteValueSafe(clientId);
        writer.WriteValueSafe((byte)role.Role);
        writer.WriteValueSafe(role.TraitorForm);
        var targets = new List<ulong>();
        foreach (var id in network.ConnectedClientsIds)
            if (id != network.LocalClientId)
                targets.Add(id);
        if (targets.Count > 0)
            network.CustomMessagingManager.SendNamedMessage(RevealMessageName, targets, writer);
        AddReveal(clientId, role);
    }

    private void ReceiveReveal(ulong sender, FastBufferReader reader)
    {
        if (network.IsServer || sender != NetworkManager.ServerClientId)
            return;
        try
        {
            reader.ReadValueSafe(out ulong clientId);
            if (TryReadRole(reader, out var role) && profiles.Roster.TryGet(clientId, out _))
                AddReveal(clientId, role);
        }
        catch (Exception exception) when (exception is OverflowException || exception is ArgumentException)
        {
            Debug.LogWarning("Ignored a malformed role reveal.");
        }
    }

    private void AddReveal(ulong clientId, DealtRole role)
    {
        revealed[clientId] = role;
        Revealed?.Invoke(clientId, role);
    }

    private static bool TryReadRole(FastBufferReader reader, out DealtRole role)
    {
        role = default;
        try
        {
            reader.ReadValueSafe(out byte value);
            reader.ReadValueSafe(out bool traitorForm);
            if (!Enum.IsDefined(typeof(MatchRole), (int)value))
                return false;
            role = new DealtRole((MatchRole)value, traitorForm);
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    // Host only (checks and future match logic): a player's real role.
    public bool TryGetHostRole(ulong clientId, out DealtRole role) => hostRoles.TryGetValue(clientId, out role);

    private void OnDestroy()
    {
        if (profiles != null)
            profiles.Changed -= OnProfilesChanged;
        if (network == null)
            return;
        network.OnServerStarted -= RegisterMessages;
        network.OnClientStarted -= RegisterMessages;
        network.OnClientStopped -= OnStopped;
        if (registered && network.CustomMessagingManager != null)
        {
            network.CustomMessagingManager.UnregisterNamedMessageHandler(RequestMessageName);
            network.CustomMessagingManager.UnregisterNamedMessageHandler(AssignMessageName);
            network.CustomMessagingManager.UnregisterNamedMessageHandler(RevealMessageName);
        }
    }
}

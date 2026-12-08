using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.SmartFormat.PersistentVariables;

[RequireComponent(typeof(NetworkManager))]
public sealed class LobbyProfiles : MonoBehaviour
{
    private const string RequestMessage = "Lobby.Profile.Request.v1";
    private const string SnapshotMessage = "Lobby.Profile.Snapshot.v1";
    private const string ResultMessage = "Lobby.Profile.Result.v1";
    private const string SyncMessage = "Lobby.Profile.Sync.v1";
    public LobbyRoster Roster { get; } = new LobbyRoster();
    public event Action Changed;
    public event Action<ProfileResult> RequestCompleted;
    public bool IsPending { get; private set; }
    public ulong LocalClientId => network.LocalClientId;
    public bool IsConnected => network != null && network.IsConnectedClient;
    private NetworkManager network;
    private bool registered;
    private uint requestId;
    private float requestDeadline;
    private string[] defaultNames;
    // Host only: the LLM players' roster ids (no NGO client behind them). Never sent anywhere: to every other
    // player an LLM player is an ordinary roster entry (user requirement: nobody can tell it is a bot).
    private readonly List<ulong> bots = new List<ulong>();
    private ulong nextBotId = BotIdBase;
    // Far above NGO's client ids, which count up from 0.
    private const ulong BotIdBase = 1UL << 40;

    public int BotCount => bots.Count;
    public bool IsBot(ulong clientId) => bots.Contains(clientId);
    // Roster players with a connection (everyone but the LLM players).
    public int HumanCount => Roster.Players.Count - bots.Count;

    private void Awake()
    {
        network = GetComponent<NetworkManager>();
        network.OnServerStarted += RegisterMessages;
        network.OnClientStarted += RegisterMessages;
        network.OnClientConnectedCallback += OnConnected;
        network.OnClientDisconnectCallback += OnDisconnected;
        network.OnClientStopped += OnStopped;
    }

    private void RegisterMessages()
    {
        if (registered)
            return;
        Roster.Clear();
        network.CustomMessagingManager.RegisterNamedMessageHandler(RequestMessage, ReceiveRequest);
        network.CustomMessagingManager.RegisterNamedMessageHandler(SnapshotMessage, ReceiveSnapshot);
        network.CustomMessagingManager.RegisterNamedMessageHandler(ResultMessage, ReceiveResult);
        network.CustomMessagingManager.RegisterNamedMessageHandler(SyncMessage, ReceiveSync);
        registered = true;
    }

    private void OnStopped(bool wasHost)
    {
        registered = false;
        IsPending = false;
        bots.Clear();
        Roster.Clear();
        Changed?.Invoke();
    }

    private void OnConnected(ulong clientId)
    {
        if (network.IsServer)
        {
            // People come first: an open lobby full with LLM players gives the newest one's seat to the joiner.
            if (!Roster.IsLocked && Roster.Players.Count >= LobbyRoster.ColorCount && bots.Count > 0
                && !Roster.TryGet(clientId, out _))
                RemoveBotEntry(bots[bots.Count - 1]);
            if (!Roster.Join(clientId, DefaultName))
            {
                network.DisconnectClient(clientId);
                BroadcastSnapshot();
                return;
            }
            BroadcastSnapshot();
        }
        else if (clientId == LocalClientId)
        {
            using var writer = new FastBufferWriter(1, Allocator.Temp);
            network.CustomMessagingManager.SendNamedMessage(SyncMessage, NetworkManager.ServerClientId, writer);
        }
    }

    public async Task PrepareDefaultNamesAsync()
    {
        var names = new string[LobbyRoster.ColorCount];
        for (int i = 0; i < names.Length; i++)
        {
            var text = new LocalizedString("Lobby", "lobby.player");
            text.Add("number", new IntVariable { Value = i + 1 });
            var operation = text.GetLocalizedStringAsync();
            var name = await operation.Task;
            if (operation.Status != UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus.Succeeded
                || !LobbyRoster.TryNormalizeName(name, out names[i]))
                throw new InvalidOperationException("Could not prepare localized lobby player names.", operation.OperationException);
        }
        defaultNames = names;
    }

    // Connection callbacks must never trigger synchronous Addressables loading on WebGL.
    private string DefaultName(int number) => defaultNames != null
        ? defaultNames[number - 1]
        : throw new InvalidOperationException("Prepare lobby player names before starting the host.");

    private void OnDisconnected(ulong clientId)
    {
        if (network.IsServer)
        {
            Roster.Leave(clientId);
            BroadcastSnapshot();
        }
        if (clientId == LocalClientId)
            IsPending = false;
    }

    private void ReceiveSync(ulong sender, FastBufferReader reader)
    {
        if (network.IsServer && network.ConnectedClients.ContainsKey(sender))
            SendSnapshot(sender);
    }

    public void RequestChange(string name, LobbyColor color)
    {
        if (IsPending)
            return;
        if (!IsConnected || !Roster.TryGet(LocalClientId, out _))
        {
            RequestCompleted?.Invoke(ProfileResult.Unavailable);
            return;
        }
        if (!LobbyRoster.TryNormalizeName(name, out var normalized))
        {
            RequestCompleted?.Invoke(ProfileResult.InvalidName);
            return;
        }
        IsPending = true;
        requestDeadline = Time.unscaledTime + 10f;
        requestId++;
        Changed?.Invoke();
        if (network.IsServer)
        {
            var result = Roster.Change(LocalClientId, normalized, color);
            if (result == ProfileResult.Accepted)
                BroadcastSnapshot();
            CompleteRequest(result);
            return;
        }
        using var writer = new FastBufferWriter(160, Allocator.Temp);
        writer.WriteValueSafe(requestId);
        writer.WriteValueSafe(new FixedString128Bytes(normalized));
        writer.WriteValueSafe((byte)color);
        network.CustomMessagingManager.SendNamedMessage(RequestMessage, NetworkManager.ServerClientId, writer);
    }

    private void ReceiveRequest(ulong sender, FastBufferReader reader)
    {
        if (!network.IsServer || !network.ConnectedClients.ContainsKey(sender))
            return;
        try
        {
            reader.ReadValueSafe(out uint id);
            reader.ReadValueSafe(out FixedString128Bytes name);
            reader.ReadValueSafe(out byte color);
            // NGO invokes handlers on the main thread; validation and reservation are synchronous.
            var result = Roster.Change(sender, name.ToString(), (LobbyColor)color);
            if (result == ProfileResult.Accepted)
                BroadcastSnapshot();
            using var writer = new FastBufferWriter(8, Allocator.Temp);
            writer.WriteValueSafe(id);
            writer.WriteValueSafe((byte)result);
            network.CustomMessagingManager.SendNamedMessage(ResultMessage, sender, writer);
        }
        catch (Exception exception) when (exception is OverflowException || exception is ArgumentException)
        {
            Debug.LogWarning("Rejected a malformed lobby profile request.");
        }
    }

    private void ReceiveResult(ulong sender, FastBufferReader reader)
    {
        if (network.IsServer || sender != NetworkManager.ServerClientId)
            return;
        reader.ReadValueSafe(out uint id);
        reader.ReadValueSafe(out byte result);
        if (IsPending && id == requestId)
            CompleteRequest((ProfileResult)result);
    }

    private void CompleteRequest(ProfileResult result)
    {
        IsPending = false;
        RequestCompleted?.Invoke(result);
        Changed?.Invoke();
    }

    private void Update()
    {
        if (IsPending && Time.unscaledTime >= requestDeadline)
            CompleteRequest(ProfileResult.Unavailable);
    }

    // Host only, open lobby: an LLM player takes the next free seat with a default name and the first free
    // color, like a person who just joined. False when the room is full or not open.
    public bool AddBot()
    {
        if (!network.IsServer || Roster.IsLocked || Roster.Players.Count >= LobbyRoster.ColorCount)
            return false;
        ulong id = nextBotId++;
        if (!Roster.Join(id, DefaultName))
            return false;
        bots.Add(id);
        BroadcastSnapshot();
        return true;
    }

    // Host only, open lobby: removes an LLM player (its seat, color and default name become free).
    public bool RemoveBot(ulong clientId)
    {
        if (!network.IsServer || Roster.IsLocked || !bots.Contains(clientId))
            return false;
        RemoveBotEntry(clientId);
        BroadcastSnapshot();
        return true;
    }

    private void RemoveBotEntry(ulong clientId)
    {
        bots.Remove(clientId);
        Roster.Leave(clientId);
    }

    // Host only: freezes names and colors for the match and shares the final snapshot.
    public bool TryStartMatch()
    {
        var manager = RoomSessionManager.Instance;
        if (!network.IsServer || manager == null || !manager.IsReadyToStart || !Roster.TryLock())
            return false;
        Roster.ShuffleSeats(new System.Random());
        BroadcastSnapshot();
        return true;
    }

    // Host only: reopens the lobby after a start that failed before the Game scene loaded.
    public void CancelMatchStart()
    {
        if (!network.IsServer || !Roster.IsLocked)
            return;
        Roster.Unlock(id => network.ConnectedClients.ContainsKey(id) || bots.Contains(id));
        BroadcastSnapshot();
    }

    private void BroadcastSnapshot()
    {
        foreach (var id in network.ConnectedClientsIds)
            if (id != LocalClientId)
                SendSnapshot(id);
        Changed?.Invoke();
    }

    private void SendSnapshot(ulong target)
    {
        using var writer = new FastBufferWriter(1200, Allocator.Temp);
        writer.WriteValueSafe(Roster.IsLocked);
        writer.WriteValueSafe((byte)Roster.Players.Count);
        foreach (var player in Roster.Players)
        {
            writer.WriteValueSafe(player.ClientId);
            writer.WriteValueSafe(new FixedString128Bytes(player.Name));
            writer.WriteValueSafe((byte)player.Color);
        }
        network.CustomMessagingManager.SendNamedMessage(SnapshotMessage, target, writer);
    }

    private void ReceiveSnapshot(ulong sender, FastBufferReader reader)
    {
        if (network.IsServer || sender != NetworkManager.ServerClientId)
            return;
        reader.ReadValueSafe(out bool locked);
        reader.ReadValueSafe(out byte count);
        if (count > LobbyRoster.ColorCount)
            return;
        var snapshot = new List<LobbyPlayer>(count);
        for (int i = 0; i < count; i++)
        {
            reader.ReadValueSafe(out ulong id);
            reader.ReadValueSafe(out FixedString128Bytes name);
            reader.ReadValueSafe(out byte color);
            snapshot.Add(new LobbyPlayer(id, name.ToString(), (LobbyColor)color));
        }
        Roster.ApplySnapshot(snapshot, locked);
        Changed?.Invoke();
    }

    private void OnDestroy()
    {
        if (network == null)
            return;
        network.OnServerStarted -= RegisterMessages;
        network.OnClientStarted -= RegisterMessages;
        network.OnClientConnectedCallback -= OnConnected;
        network.OnClientDisconnectCallback -= OnDisconnected;
        network.OnClientStopped -= OnStopped;
        if (registered && network.CustomMessagingManager != null)
        {
            network.CustomMessagingManager.UnregisterNamedMessageHandler(RequestMessage);
            network.CustomMessagingManager.UnregisterNamedMessageHandler(SnapshotMessage);
            network.CustomMessagingManager.UnregisterNamedMessageHandler(ResultMessage);
            network.CustomMessagingManager.UnregisterNamedMessageHandler(SyncMessage);
        }
    }
}

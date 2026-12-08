using System;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(NetworkManager), typeof(MultiplayerBootstrap), typeof(LobbyProfiles))]
public class RoomSessionManager : MonoBehaviour
{
    public const string LobbyScene = "Lobby";
    public const string MenuScene = "MainMenu";
    public const string GameScene = "Game";
    public const int MinPlayers = 4;
    public const int MaxPlayers = 8;
    public static RoomSessionManager Instance { get; private set; }
    public event Action SessionChanged;

    public ISession ActiveSession { get; private set; }
    public bool IsBusy { get; private set; }
    public LobbyProfiles Profiles { get; private set; }
    public MatchChat Chat { get; private set; }
    public MatchRoleService Roles { get; private set; }
    public MatchFlowService Flow { get; private set; }
    public bool CanStartGame => !IsBusy && IsReadyToStart;

    // Start eligibility apart from pending room operations, so StartMatchAsync can re-check it
    // after its own asynchronous session update.
    public bool IsReadyToStart =>
        !returningToMenu
        && ActiveSession != null
        && ActiveSession.IsHost
        && Profiles != null
        && Profiles.IsConnected
        && !Profiles.IsPending
        && !Profiles.Roster.IsLocked
        // LLM players have a roster seat but no session entry or connection.
        && Profiles.HumanCount == ActiveSession.Players.Count
        && Profiles.HumanCount == GetComponent<NetworkManager>().ConnectedClientsIds.Count
        && Profiles.Roster.Players.Count >= MinPlayers
        && Profiles.Roster.Players.Count <= MaxPlayers;

    private bool returningToMenu;

    // MainMenu table key of a notice the menu shows once it opens (the player was sent back without asking).
    public const string ConnectionLostNotice = "menu.connection_lost";
    private string menuNotice;

    // The pending menu notice, once: null when there is none.
    public string TakeMenuNotice()
    {
        string notice = menuNotice;
        menuNotice = null;
        return notice;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        Profiles = GetComponent<LobbyProfiles>() ?? gameObject.AddComponent<LobbyProfiles>();
        Chat = GetComponent<MatchChat>();
        if (Chat == null)
            Chat = gameObject.AddComponent<MatchChat>();
        Roles = GetComponent<MatchRoleService>();
        if (Roles == null)
            Roles = gameObject.AddComponent<MatchRoleService>();
        Flow = GetComponent<MatchFlowService>();
        if (Flow == null)
            Flow = gameObject.AddComponent<MatchFlowService>();
        var network = GetComponent<NetworkManager>();
        network.OnServerStarted += OnServerStarted;
        network.OnServerStopped += OnServerStopped;
        network.OnClientStopped += OnClientStopped;
        DontDestroyOnLoad(gameObject);
    }

    public Task<ISession> CreateRoomAsync(string roomName) => ConnectAsync(roomName, true);

    public Task<ISession> JoinRoomAsync(string roomCode) => ConnectAsync(roomCode, false);

    private async Task<ISession> ConnectAsync(string value, bool create)
    {
        if (IsBusy || returningToMenu || ActiveSession != null)
            throw new InvalidOperationException("A room operation or session is already active.");
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("A room name or code is required.", nameof(value));

        IsBusy = true;
        try
        {
            await GetComponent<MultiplayerBootstrap>().InitializeAsync();
            await UnityEngine.Localization.Settings.LocalizationSettings.InitializationOperation.Task;
            if (create)
            {
                await Profiles.PrepareDefaultNamesAsync();
                var options = new SessionOptions
                {
                    Name = value.Trim(),
                    MaxPlayers = MaxPlayers,
                    IsPrivate = true,
                }.WithRelayNetwork();
                ActiveSession = await MultiplayerService.Instance.CreateSessionAsync(options);
            }
            else
            {
                ActiveSession = await MultiplayerService.Instance.JoinSessionByCodeAsync(
                    value.Trim().ToUpperInvariant()
                );
            }

            ActiveSession.Deleted += OnSessionEnded;
            ActiveSession.RemovedFromSession += OnSessionEnded;
            SessionChanged?.Invoke();

            if (create)
            {
                var status = GetComponent<NetworkManager>()
                    .SceneManager.LoadScene(LobbyScene, LoadSceneMode.Single);
                if (status != SceneEventProgressStatus.Started)
                {
                    await ActiveSession.AsHost().DeleteAsync();
                    ClearSession();
                    throw new InvalidOperationException($"Lobby scene loading failed: {status}.");
                }
            }
            return ActiveSession;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Host only: closes the room to new joins, freezes the roster, and moves every connected
    // player into the Game scene through NGO scene management. Reverts both locks on failure.
    public async Task StartMatchAsync()
    {
        if (!CanStartGame)
            throw new InvalidOperationException("The match cannot start yet.");

        IsBusy = true;
        SessionChanged?.Invoke();
        var host = ActiveSession.AsHost();
        bool sessionLocked = false;
        try
        {
            host.IsLocked = true;
            await host.SavePropertiesAsync();
            sessionLocked = true;
            if (!Profiles.TryStartMatch())
                throw new InvalidOperationException("The players changed while the match was starting.");
            var status = GetComponent<NetworkManager>().SceneManager.LoadScene(GameScene, LoadSceneMode.Single);
            if (status != SceneEventProgressStatus.Started)
            {
                Profiles.CancelMatchStart();
                throw new InvalidOperationException($"Game scene loading failed: {status}.");
            }
        }
        catch
        {
            host.IsLocked = false;
            if (sessionLocked && ActiveSession != null)
            {
                try
                {
                    await host.SavePropertiesAsync();
                }
                catch (Exception unlockError)
                {
                    Debug.LogException(unlockError, this);
                }
            }
            throw;
        }
        finally
        {
            IsBusy = false;
            SessionChanged?.Invoke();
        }
    }

    // Host only, after the game ended: every player goes back to the lobby through NGO scene management. Once
    // the Lobby scene has loaded everywhere the roster unlocks (players who left are dropped) and the room
    // opens to joins again (OnLoadEventCompleted).
    public void ReturnToLobby()
    {
        var network = GetComponent<NetworkManager>();
        if (IsBusy || returningToMenu || ActiveSession == null || !ActiveSession.IsHost || !network.IsServer
            || !Profiles.Roster.IsLocked)
            throw new InvalidOperationException("Only the host can return a started match to the lobby.");
        var status = network.SceneManager.LoadScene(LobbyScene, LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started)
            throw new InvalidOperationException($"Lobby scene loading failed: {status}.");
    }

    private void OnServerStarted() =>
        GetComponent<NetworkManager>().SceneManager.OnLoadEventCompleted += OnLoadEventCompleted;

    private void OnServerStopped(bool wasHost)
    {
        var sceneManager = GetComponent<NetworkManager>().SceneManager;
        if (sceneManager != null)
            sceneManager.OnLoadEventCompleted -= OnLoadEventCompleted;
    }

    private async void OnLoadEventCompleted(string sceneName, LoadSceneMode mode,
        System.Collections.Generic.List<ulong> completed, System.Collections.Generic.List<ulong> timedOut)
    {
        if (sceneName != LobbyScene || !Profiles.Roster.IsLocked || ActiveSession == null || !ActiveSession.IsHost)
            return;
        // Back from a match: same as a cancelled start (CancelMatchStart drops players who left meanwhile).
        Profiles.CancelMatchStart();
        IsBusy = true;
        SessionChanged?.Invoke();
        try
        {
            var host = ActiveSession.AsHost();
            host.IsLocked = false;
            await host.SavePropertiesAsync();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
        finally
        {
            IsBusy = false;
            SessionChanged?.Invoke();
        }
    }

    public async Task LeaveRoomAsync()
    {
        if (IsBusy)
            throw new InvalidOperationException("A room operation is already active.");
        if (ActiveSession == null)
            return;

        IsBusy = true;
        try
        {
            if (ActiveSession.IsHost)
                await ActiveSession.AsHost().DeleteAsync();
            else
                await ActiveSession.LeaveAsync();
            ClearSession();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ClearSession()
    {
        if (ActiveSession == null)
            return;
        ActiveSession.Deleted -= OnSessionEnded;
        ActiveSession.RemovedFromSession -= OnSessionEnded;
        ActiveSession = null;
        SessionChanged?.Invoke();
    }

    private void OnSessionEnded()
    {
        ClearSession();
        SendBackToMenu();
    }

    // The local connection dropped (a timeout, a hidden tab, the host gone) while in a room: without this the
    // player stayed in a Game with an emptied roster (no igloos) or a dead Lobby. A shutdown of our own (leaving,
    // a failed join) is already handled where it happens.
    private void OnClientStopped(bool wasHost)
    {
        if (returningToMenu)
            return;
        SendBackToMenu();
    }

    // Back to MainMenu from Lobby or Game when the player did not ask to leave, with a notice there.
    private async void SendBackToMenu()
    {
        var scene = SceneManager.GetActiveScene().name;
        if (IsBusy || returningToMenu || (scene != LobbyScene && scene != GameScene))
            return;
        menuNotice = ConnectionLostNotice;
        try
        {
            await ReturnToMenuAsync(force: true);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    // `force`: the player was sent back (connection or session lost), so a failed leave request (no network)
    // still goes on to the menu; a leave the player asked for throws instead and stays where it is.
    public async Task ReturnToMenuAsync(bool force = false)
    {
        if (returningToMenu)
            return;
        returningToMenu = true;
        try
        {
            try
            {
                await LeaveRoomAsync();
            }
            catch (Exception exception) when (force && exception is not OperationCanceledException)
            {
                Debug.LogWarning($"Leaving the room failed; returning to the menu anyway: {exception.Message}", this);
                ClearSession();
            }
            var networkManager = GetComponent<NetworkManager>();
            if (networkManager.IsListening)
                networkManager.Shutdown();
            while (networkManager.ShutdownInProgress)
                await Awaitable.NextFrameAsync(destroyCancellationToken);
            await SceneManager.LoadSceneAsync(MenuScene);
        }
        finally
        {
            returningToMenu = false;
        }
    }

    private void OnDestroy()
    {
        var network = GetComponent<NetworkManager>();
        if (network != null)
        {
            network.OnServerStarted -= OnServerStarted;
            network.OnServerStopped -= OnServerStopped;
            network.OnClientStopped -= OnClientStopped;
        }
        ClearSession();
        if (Instance == this)
            Instance = null;
    }
}

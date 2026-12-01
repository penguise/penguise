using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEngine;

// Role dealing checks. Run() (Editor): pools, counts, Fool beliefs, equal chances, repeats and the
// previous-match memory. RunNetworkAsync() (Play mode from MainMenu, no active room): a loopback host and
// three clients; each client gets only its own role as it sees it (a Fool its believed role), a client that
// asks again gets the same, and a reveal reaches everyone with the real role.
public static class RoleChecks
{
    public static string Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition)
                throw new InvalidOperationException(message);
        }

        Check(RoleDeck.Red.Length == 6 && RoleDeck.Blue.Length == 5 && RoleDeck.Green.Length == 7, "Pool sizes 6/5/7");
        foreach (var role in RoleDeck.Red)
            Check(role.Pool == RolePool.Red && (role.Role == MatchRole.Hunter || role.TraitorForm), $"{role} is red");
        foreach (var role in RoleDeck.Blue)
            Check(role.Pool == RolePool.Blue && !role.TraitorForm, $"{role} is blue");
        foreach (var role in RoleDeck.Green)
            Check(role.Pool == RolePool.Green && role.Side == MatchSide.Innocent, $"{role} is green and innocent");
        foreach (var belief in RoleDeck.FoolBeliefs)
            Check(belief.Role != MatchRole.Fool && belief.Side == MatchSide.Innocent, "A Fool believes an innocent role");

        var random = new System.Random(1234);
        var expected = new Dictionary<int, (int, int, int)>
            { [4] = (1, 1, 2), [5] = (1, 1, 3), [6] = (1, 2, 3), [7] = (2, 1, 4), [8] = (2, 2, 4) };
        var seenRoles = new Dictionary<RolePool, Dictionary<string, int>>
            { [RolePool.Red] = new(), [RolePool.Blue] = new(), [RolePool.Green] = new() };
        bool repeated = false;
        var beliefs = new HashSet<MatchRole>();
        const int Draws = 6000;
        foreach (var pair in expected)
            for (int draw = 0; draw < Draws; draw++)
            {
                DealtRole[] dealt = RoleDeck.DealMatch(pair.Key, null, random);
                Check(dealt.Length == pair.Key, "One role per player");
                int red = 0, blue = 0, green = 0, redKnockers = 0;
                var names = new HashSet<string>();
                foreach (var role in dealt)
                {
                    switch (role.Pool)
                    {
                        case RolePool.Red: red++; redKnockers++; break;
                        case RolePool.Blue: blue++; break;
                        default: green++; break;
                    }
                    string name = role.TraitorForm + " " + role.Role;
                    repeated |= !names.Add(name);
                    seenRoles[role.Pool].TryGetValue(name, out int n);
                    seenRoles[role.Pool][name] = n + 1;
                    if (role.Role == MatchRole.Fool)
                    {
                        Check(role.Seen != MatchRole.Fool && role.SeenSide == MatchSide.Innocent, "The Fool sees an innocent role");
                        beliefs.Add(role.Seen);
                    }
                    else
                        Check(role.Seen == role.Role && role.SeenTraitorForm == role.TraitorForm, "Only a Fool sees another role");
                }
                Check((red, blue, green) == pair.Value, $"{pair.Key} players draw {pair.Value} red/blue/green");
                Check(redKnockers >= 1, "Every match has a red role");
            }
        Check(repeated, "The same role may appear twice in a match");
        Check(beliefs.Count == RoleDeck.FoolBeliefs.Length, "A Fool may believe any innocent role");
        foreach (var pool in seenRoles)
        {
            int total = 0;
            foreach (var count in pool.Value.Values)
                total += count;
            float share = 1f / pool.Value.Count;
            foreach (var count in pool.Value)
                Check(Mathf.Abs((float)count.Value / total - share) < 0.03f,
                    $"{pool.Key} {count.Key} drawn {count.Value * 100f / total:F1}% (equal share {share * 100f:F1}%)");
        }
        Check(seenRoles[RolePool.Red].Count == 6 && seenRoles[RolePool.Blue].Count == 5 && seenRoles[RolePool.Green].Count == 7,
            "Every role of every pool turns up");

        // Memory of the previous match: far fewer same roles and same pools than a plain shuffle.
        int plainRole = 0, plainPool = 0, keptRole = 0, keptPool = 0;
        const int Matches = 3000;
        for (int players = 4; players <= 8; players++)
        {
            DealtRole?[] previous = new DealtRole?[players];
            DealtRole?[] previousPlain = new DealtRole?[players];
            for (int match = 0; match < Matches; match++)
            {
                DealtRole[] kept = RoleDeck.DealMatch(players, previous, random);
                DealtRole[] plain = RoleDeck.Deal(RoleDeck.DrawSet(players, random), null, random);
                for (int i = 0; i < players; i++)
                {
                    if (previous[i].HasValue)
                    {
                        keptRole += previous[i].Value.Role == kept[i].Role && previous[i].Value.TraitorForm == kept[i].TraitorForm ? 1 : 0;
                        keptPool += previous[i].Value.Pool == kept[i].Pool ? 1 : 0;
                        plainRole += previousPlain[i].Value.Role == plain[i].Role && previousPlain[i].Value.TraitorForm == plain[i].TraitorForm ? 1 : 0;
                        plainPool += previousPlain[i].Value.Pool == plain[i].Pool ? 1 : 0;
                    }
                    previous[i] = kept[i];
                    previousPlain[i] = plain[i];
                }
            }
        }
        Check(keptRole * 4 < plainRole && keptPool * 2 < plainPool,
            $"Memory makes repeats rare (same role {keptRole} vs {plainRole}, same pool {keptPool} vs {plainPool})");
        return $"PASS: {checks} role checks; repeats with memory: same role {keptRole} vs {plainRole} plain, "
            + $"same pool {keptPool} vs {plainPool} plain.";
    }

    public static async Task<string> RunNetworkAsync()
    {
        var manager = RoomSessionManager.Instance;
        if (!EditorApplication.isPlaying || manager == null || manager.ActiveSession != null)
            throw new InvalidOperationException("Run in Play mode from MainMenu with no active room.");
        var host = manager.GetComponent<NetworkManager>();
        if (host.IsListening)
            throw new InvalidOperationException("A network session is already running.");
        var transport = host.GetComponent<UnityTransport>();
        var oldConnection = transport.ConnectionData;
        var oldSceneManagement = host.NetworkConfig.EnableSceneManagement;
        var clients = new List<NetworkManager>();
        async Task WaitFor(Func<bool> condition, string what)
        {
            var deadline = Time.realtimeSinceStartup + 15f;
            while (!condition())
            {
                if (Time.realtimeSinceStartup >= deadline)
                    throw new TimeoutException("Role check timed out: " + what);
                await Awaitable.NextFrameAsync();
            }
        }
        void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }
        const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        try
        {
            await manager.Profiles.PrepareDefaultNamesAsync();
            host.NetworkConfig.EnableSceneManagement = false;
            transport.SetConnectionData("127.0.0.1", 17894, "127.0.0.1");
            Require(host.StartHost(), "Loopback host did not start.");
            var services = new List<MatchRoleService>();
            for (int i = 0; i < 3; i++)
            {
                var go = new GameObject("Role check client " + i);
                var client = go.AddComponent<NetworkManager>();
                clients.Add(client);
                var clientTransport = go.AddComponent<UnityTransport>();
                clientTransport.UseWebSockets = transport.UseWebSockets;
                clientTransport.SetConnectionData("127.0.0.1", 17894);
                client.NetworkConfig = new NetworkConfig
                {
                    NetworkTransport = clientTransport,
                    EnableSceneManagement = false,
                    RpcHashSize = host.NetworkConfig.RpcHashSize,
                };
                go.AddComponent<LobbyProfiles>();
                services.Add(go.AddComponent<MatchRoleService>());
                Require(client.StartClient(), "Loopback client did not start.");
                await WaitFor(() => client.IsConnectedClient, "client connect");
            }
            await WaitFor(() => services.TrueForAll(s => s.GetComponent<LobbyProfiles>().Roster.Players.Count == 4), "rosters");
            var hostRoles = manager.Roles;
            Require(hostRoles.LocalRole == null && services.TrueForAll(s => s.LocalRole == null), "No role in the lobby");

            // Lock as a match start does: the host deals and sends each client its own role.
            // (TryStartMatch also needs a real session, so lock and share the snapshot directly.)
            Require(manager.Profiles.Roster.TryLock(), "Four players can start");
            typeof(LobbyProfiles).GetMethod("BroadcastSnapshot", Private).Invoke(manager.Profiles, null);
            await WaitFor(() => services.TrueForAll(s => s.LocalRole.HasValue) && hostRoles.LocalRole.HasValue, "roles arrive");
            for (int i = 0; i < 3; i++)
            {
                Require(hostRoles.TryGetHostRole(clients[i].LocalClientId, out var real), "The host knows every role");
                var got = services[i].LocalRole.Value;
                Require(got.Role == real.Seen && got.TraitorForm == real.SeenTraitorForm && got.Seen == got.Role,
                    $"Client {i} gets only its role as it sees it ({got} for {real})");
                Require(!services[i].TryGetHostRole(clients[0].LocalClientId, out _) && services[i].RevealedRoles.Count == 0,
                    "A client knows no other role");
            }

            // A Fool is told its believed role, also when it asks again.
            ulong foolId = clients[1].LocalClientId;
            var hostTable = (Dictionary<ulong, DealtRole>)typeof(MatchRoleService).GetField("hostRoles", Private).GetValue(hostRoles);
            hostTable[foolId] = new DealtRole(MatchRole.Fool, false, MatchRole.Doctor, false);
            typeof(MatchRoleService).GetProperty(nameof(MatchRoleService.LocalRole)).SetValue(services[1], null);
            services[1].RequestRole();
            await WaitFor(() => services[1].LocalRole.HasValue, "role on request");
            Require(services[1].LocalRole.Value.Role == MatchRole.Doctor, "A Fool is told its believed role, never Fool");

            // Out: everyone sees the real role.
            hostRoles.Reveal(foolId);
            await WaitFor(() => services.TrueForAll(s => s.RevealedRoles.ContainsKey(foolId)), "reveal");
            Require(services.TrueForAll(s => s.RevealedRoles[foolId].Role == MatchRole.Fool)
                && hostRoles.RevealedRoles[foolId].Role == MatchRole.Fool, "A reveal shows the real role to everyone");

            // A cancelled start clears every role.
            manager.Profiles.CancelMatchStart();
            await WaitFor(() => services.TrueForAll(s => s.LocalRole == null) && hostRoles.LocalRole == null, "clear on cancel");
            return "PASS: roles dealt on lock; each of 4 players gets only its own role as it sees it; the Fool is told its "
                + "believed role (also on request); a reveal shows the real role to everyone; a cancelled start clears roles.";
        }
        finally
        {
            foreach (var client in clients)
                if (client != null)
                {
                    client.Shutdown();
                    UnityEngine.Object.Destroy(client.gameObject);
                }
            host.Shutdown();
            while (host.ShutdownInProgress)
                await Awaitable.NextFrameAsync();
            host.NetworkConfig.EnableSceneManagement = oldSceneManagement;
            transport.ConnectionData = oldConnection;
        }
    }
}

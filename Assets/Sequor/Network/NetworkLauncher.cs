#if SEQUOR_SDK
// Starts a shared Fusion session for room registration and motion updates.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fusion;
using Fusion.Sockets;
using UnityEngine;

namespace TryAR.Network
{
    public class NetworkLauncher : MonoBehaviour, INetworkRunnerCallbacks
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Room Settings")]
        [Tooltip("Use exactly the same session name on both Quest headsets.")]
        [SerializeField] private string _sessionName = "sequor-demo";

        [Header("Behavior")]
        [Tooltip("Connect automatically in Start(). When disabled, call Connect() explicitly.")]
        [SerializeField] private bool _autoConnectOnStart = true;

        [Tooltip("Seconds to wait before retrying a failed connection. Set to 0 to disable retries.")]
        [SerializeField] private float _reconnectDelaySec = 5f;

        // ── Singleton ──────────────────────────────────────────────────────────
        public static NetworkLauncher Instance { get; private set; }

        // ── Connection state ───────────────────────────────────────────────────
        public NetworkRunner Runner        { get; private set; }
        public bool          IsConnected   => Runner != null && Runner.IsRunning;
        public PlayerRef     LocalPlayer   => Runner != null ? Runner.LocalPlayer : default;
        public IReadOnlyCollection<PlayerRef> RemotePlayers => _remotePlayers;

        private readonly HashSet<PlayerRef> _remotePlayers = new HashSet<PlayerRef>();
        private bool _isConnecting;

        // ── Events raised on the main thread ───────────────────────────────────
        public event Action          OnConnected;
        public event Action          OnDisconnected;
        public event Action<PlayerRef> OnRemotePlayerJoined;
        public event Action<PlayerRef> OnRemotePlayerLeft;

        // ── Lifecycle ──────────────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private async void Start()
        {
            if (_autoConnectOnStart)
                await Connect();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Runner?.Shutdown();
        }

        // ── Public API ─────────────────────────────────────────────────────────

        /// <summary>Start Fusion and join the configured session.</summary>
        public async Task Connect()
        {
            if (Runner != null || _isConnecting)
            {
                Debug.LogWarning("[Network] Connect() skipped because runner is already starting/running.");
                return;
            }

            _isConnecting = true;
            Debug.Log($"[Network] Connecting to session: \"{_sessionName}\" ...");

            try
            {
                while (this != null)
                {
                    // Attach the runner to this GameObject. This session does not use a network scene manager.
                    Runner = gameObject.GetComponent<NetworkRunner>() ?? gameObject.AddComponent<NetworkRunner>();
                    var attempt = Runner;
                    Runner.ProvideInput = false;
                    Runner.AddCallbacks(this);
                    RegisterSiblingCallbacks();

                    var args = new StartGameArgs
                    {
                        GameMode    = GameMode.Shared,
                        SessionName = _sessionName,
                    };

                    StartGameResult result = await Runner.StartGame(args);

                    if (result.Ok)
                    {
                        Debug.Log($"[Network] Connected. LocalPlayer={Runner.LocalPlayer}");
                        return;
                    }

                    Debug.LogError($"[Network] Connection failed: {result.ShutdownReason}");
                    if (attempt != null) Destroy(attempt);
                    Runner = null;
                    if (_reconnectDelaySec <= 0) return;
                    Debug.Log($"[Network] Retrying in {_reconnectDelaySec}s ...");
                    await Task.Delay(TimeSpan.FromSeconds(_reconnectDelaySec));
                    await Task.Yield();
                }
            }
            finally
            {
                _isConnecting = false;
            }
        }

        /// <summary>Disconnect from the current session.</summary>
        public void Disconnect()
        {
            Runner?.Shutdown();
        }

        // ── INetworkRunnerCallbacks ───────────────────────────────────────────

        public void OnConnectedToServer(NetworkRunner runner)
        {
            Debug.Log("[Network] Connected to server.");
            OnConnected?.Invoke();
        }

        public void OnPlayerJoined(NetworkRunner runner, PlayerRef player)
        {
            if (player == runner.LocalPlayer)
            {
                Debug.Log($"[Network] Local player joined: {player}");
                return;
            }

            _remotePlayers.Add(player);
            Debug.Log($"[Network] Remote player joined: {player}");
            OnRemotePlayerJoined?.Invoke(player);
        }

        public void OnPlayerLeft(NetworkRunner runner, PlayerRef player)
        {
            _remotePlayers.Remove(player);
            Debug.Log($"[Network] Player left: {player}");
            OnRemotePlayerLeft?.Invoke(player);
        }

        public void OnDisconnectedFromServer(NetworkRunner runner, NetDisconnectReason reason)
        {
            Debug.Log($"[Network] Disconnected: {reason}");
            OnDisconnected?.Invoke();
        }

        public void OnShutdown(NetworkRunner runner, ShutdownReason shutdownReason)
        {
            Debug.Log($"[Network] Shutdown: {shutdownReason}");
            _remotePlayers.Clear();
            Runner = null;
        }

        public void OnReliableDataReceived(NetworkRunner runner, PlayerRef player, ReliableKey key, ArraySegment<byte> data)
        {
            SyncDataBridge.Instance?.HandleReliableData(player, key, data);
        }

        // ── Unused callbacks required by INetworkRunnerCallbacks ───────────────

        public void OnInput(NetworkRunner runner, NetworkInput input) { }
        public void OnInputMissing(NetworkRunner runner, PlayerRef player, NetworkInput input) { }
        public void OnConnectRequest(NetworkRunner runner, NetworkRunnerCallbackArgs.ConnectRequest request, byte[] token) { }
        public void OnConnectFailed(NetworkRunner runner, NetAddress remoteAddress, NetConnectFailedReason reason)
            => Debug.LogError($"[Network] Connect failed to {remoteAddress}: {reason}");
        public void OnUserSimulationMessage(NetworkRunner runner, SimulationMessagePtr message) { }
        public void OnSessionListUpdated(NetworkRunner runner, List<SessionInfo> sessionList) { }
        public void OnCustomAuthenticationResponse(NetworkRunner runner, Dictionary<string, object> data) { }
        public void OnHostMigration(NetworkRunner runner, HostMigrationToken hostMigrationToken) { }
        public void OnSceneLoadDone(NetworkRunner runner) { }
        public void OnSceneLoadStart(NetworkRunner runner) { }
        public void OnObjectExitAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
        public void OnObjectEnterAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
        public void OnReliableDataProgress(NetworkRunner runner, PlayerRef player, ReliableKey key, float progress) { }

        private void RegisterSiblingCallbacks()
        {
            if (Runner == null)
                return;

            MonoBehaviour[] components = GetComponents<MonoBehaviour>();
            foreach (MonoBehaviour component in components)
            {
                if (component == null || ReferenceEquals(component, this))
                    continue;

                if (component is INetworkRunnerCallbacks callbacks)
                    Runner.AddCallbacks(callbacks);
            }
        }
    }
}
#endif

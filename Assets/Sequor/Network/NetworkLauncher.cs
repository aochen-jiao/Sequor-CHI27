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
        [Tooltip("两台 Quest 必须使用完全相同的房间名。")]
        [SerializeField] private string _sessionName = "sequor-demo";

        [Header("Behavior")]
        [Tooltip("勾选后 Start() 时自动连接，取消则需外部调用 Connect()。")]
        [SerializeField] private bool _autoConnectOnStart = true;

        [Tooltip("连接失败后等待几秒重试。0 = 不重试。")]
        [SerializeField] private float _reconnectDelaySec = 5f;

        // ── 单例 ──────────────────────────────────────────────────────────────
        public static NetworkLauncher Instance { get; private set; }

        // ── 状态 ──────────────────────────────────────────────────────────────
        public NetworkRunner Runner        { get; private set; }
        public bool          IsConnected   => Runner != null && Runner.IsRunning;
        public PlayerRef     LocalPlayer   => Runner != null ? Runner.LocalPlayer : default;
        public IReadOnlyCollection<PlayerRef> RemotePlayers => _remotePlayers;

        private readonly HashSet<PlayerRef> _remotePlayers = new HashSet<PlayerRef>();
        private bool _isConnecting;

        // ── 事件（主线程触发）────────────────────────────────────────────────
        public event Action          OnConnected;
        public event Action          OnDisconnected;
        public event Action<PlayerRef> OnRemotePlayerJoined;
        public event Action<PlayerRef> OnRemotePlayerLeft;

        // ── 生命周期 ──────────────────────────────────────────────────────────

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

        // ── 公开 API ──────────────────────────────────────────────────────────

        /// <summary>启动 Fusion 并加入固定房间。</summary>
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
                // NetworkRunner 挂在同一个 GameObject 上即可，不需要场景同步管理器。
                Runner = gameObject.GetComponent<NetworkRunner>() ?? gameObject.AddComponent<NetworkRunner>();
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
                Destroy(Runner);
                Runner = null;

                if (_reconnectDelaySec > 0)
                {
                    Debug.Log($"[Network] Retrying in {_reconnectDelaySec}s ...");
                    await Task.Delay(TimeSpan.FromSeconds(_reconnectDelaySec));
                    if (this != null)
                        await Connect();
                }
            }
            finally
            {
                _isConnecting = false;
            }
        }

        /// <summary>断开当前连接。</summary>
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

        // ── 必须实现的空接口方法 ──────────────────────────────────────────────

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

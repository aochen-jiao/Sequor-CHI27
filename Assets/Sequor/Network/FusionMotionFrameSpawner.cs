#if SEQUOR_SDK
using System;
using Fusion;
using UnityEngine;

namespace TryAR.Network
{
    /// <summary>
    /// Ensures each local player owns exactly one Fusion relay object for latest-state MotionFrame sync.
    /// Registers the relay prefab with the runner at runtime if the editor missed it.
    /// This allows the build to spawn the relay even when the Fusion configuration
    /// was last imported before the prefab was created.
    /// </summary>
    public sealed class FusionMotionFrameSpawner : MonoBehaviour
    {
        private const string RelayPrefabResourcePath = "Network/FusionMotionFrameRelay";

        public static FusionMotionFrameSpawner Instance { get; private set; }

        public string Status { get; private set; } = "boot";

        private float _lastSpawnAttemptTime = float.NegativeInfinity;
        private FusionMotionFrameRelay _localRelay;
        private NetworkObject _cachedRelayPrefab;
        private bool _prefabRegistrationAttempted;
        private bool _prefabRegistered;
        private NetworkRunner _registeredOnRunner;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        private void Update()
        {
            TryEnsureLocalRelay();
        }

        private void TryEnsureLocalRelay()
        {
            if (_localRelay != null && _localRelay.HasLocalStateAuthority)
            {
                Status = $"local_relay_ready id={_localRelay.Object.Id}";
                return;
            }

            if (FusionMotionFrameRelay.TryGetLocalAuthority(out FusionMotionFrameRelay existingRelay))
            {
                _localRelay = existingRelay;
                Status = $"existing_relay_found id={existingRelay.Object.Id}";
                return;
            }

            NetworkLauncher launcher = NetworkLauncher.Instance;
            if (launcher == null || !launcher.IsConnected || launcher.Runner == null)
            {
                Status = "waiting_runner";
                return;
            }

            // Throttle spawn retries
            if (Time.unscaledTime - _lastSpawnAttemptTime < 0.5f)
                return;
            _lastSpawnAttemptTime = Time.unscaledTime;

            NetworkObject relayPrefab = LoadRelayPrefab();
            if (relayPrefab == null)
            {
                Status = $"prefab_missing path=Resources/{RelayPrefabResourcePath}";
                Debug.LogError($"[MotionRelaySpawner] Missing Resources/{RelayPrefabResourcePath}.prefab");
                return;
            }

            // Make sure Fusion knows about this prefab. If the editor didn't re-import the
            // .fusion config after the prefab was created, the prefab table won't have it,
            // and Runner.Spawn(prefab) will fail. Registering at runtime makes us robust.
            if (!EnsurePrefabRegistered(launcher.Runner, relayPrefab))
                return;

            try
            {
                NetworkObject spawned = launcher.Runner.Spawn(
                    relayPrefab,
                    Vector3.zero,
                    Quaternion.identity,
                    launcher.LocalPlayer);

                if (spawned == null)
                {
                    Status = "spawn_returned_null";
                    Debug.LogWarning("[MotionRelaySpawner] Runner.Spawn returned null. Will retry.");
                    return;
                }

                _localRelay = spawned.GetComponent<FusionMotionFrameRelay>();
                if (_localRelay == null)
                {
                    Status = "spawn_missing_component";
                    Debug.LogError("[MotionRelaySpawner] Spawned object missing FusionMotionFrameRelay component.");
                    return;
                }

                Status = $"spawned id={spawned.Id}";
                Debug.Log($"[MotionRelaySpawner] Spawned local Fusion motion relay (id={spawned.Id}).");
            }
            catch (Exception ex)
            {
                Status = $"spawn_exception {ex.GetType().Name}";
                Debug.LogError($"[MotionRelaySpawner] Runner.Spawn threw {ex.GetType().Name}: {ex.Message}");
            }
        }

        private NetworkObject LoadRelayPrefab()
        {
            if (_cachedRelayPrefab != null)
                return _cachedRelayPrefab;

            _cachedRelayPrefab = Resources.Load<NetworkObject>(RelayPrefabResourcePath);
            return _cachedRelayPrefab;
        }

        private bool EnsurePrefabRegistered(NetworkRunner runner, NetworkObject relayPrefab)
        {
            if (_prefabRegistered && ReferenceEquals(_registeredOnRunner, runner))
                return true;

            // A new runner instance — re-register
            if (!ReferenceEquals(_registeredOnRunner, runner))
            {
                _prefabRegistrationAttempted = false;
                _prefabRegistered = false;
                _registeredOnRunner = runner;
            }

            if (!relayPrefab.TryGetComponent(out FusionMotionFrameRelay relay) ||
                string.IsNullOrEmpty(relay.PrefabGuid) ||
                !NetworkObjectGuid.TryParse(relay.PrefabGuid, out NetworkObjectGuid guid))
            {
                Status = "bad_prefab_guid";
                Debug.LogError("[MotionRelaySpawner] Rebuild the Fusion motion relay prefab from Tools/TryAR.");
                return false;
            }

            // Already registered (e.g. via editor-time .fusion import)?
            NetworkPrefabId existingId = runner.Prefabs.GetId(guid);
            if (existingId.IsValid)
            {
                _prefabRegistered = true;
                return true;
            }

            if (_prefabRegistrationAttempted)
            {
                // We already tried — fall through and let Runner.Spawn raise its own error.
                return true;
            }

            _prefabRegistrationAttempted = true;

            try
            {
                var source = new NetworkPrefabSourceResource
                {
                    ResourcePath = RelayPrefabResourcePath,
                    SubObjectName = string.Empty,
                    AssetGuid = guid,
                };

                if (runner.Prefabs.TryAddSource(source, out NetworkPrefabId newId))
                {
                    _prefabRegistered = true;
                    Debug.Log($"[MotionRelaySpawner] Registered relay prefab in runner.Prefabs (id={newId}).");
                    return true;
                }

                Status = "prefab_register_failed";
                Debug.LogError("[MotionRelaySpawner] runner.Prefabs.TryAddSource returned false.");
                return false;
            }
            catch (Exception ex)
            {
                Status = $"prefab_register_exception {ex.GetType().Name}";
                Debug.LogError($"[MotionRelaySpawner] Failed to register relay prefab: {ex.Message}");
                return false;
            }
        }
    }
}
#endif

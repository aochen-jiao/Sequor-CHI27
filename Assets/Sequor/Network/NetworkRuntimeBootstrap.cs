#if SEQUOR_SDK
// =============================================================================
// NetworkRuntimeBootstrap.cs
// Creates missing networking components at runtime to simplify scene setup.
//
// The same build runs on both headsets. At startup, it ensures the scene has
//   1. A persistent NetworkLauncher with SyncDataBridge and FusionMotionFrameSpawner.
//   2. An AvatarDataSender linked to the scene's coordinator.
//   3. A ReceivedDataDisplay for inspecting incoming data in the HUD.
//   4. A RemoteAvatarVisualizer to drive the remote avatar in the local room.
// =============================================================================

using IntentPrediction;
using TryAR.MarkerTracking;
using UnityEngine;

namespace TryAR.Network
{
    [DefaultExecutionOrder(-10000)]
    public sealed class NetworkRuntimeBootstrap : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateBootstrap()
        {
            // Leave other scenes in the host project untouched.
            if (FindFirstObjectByType<ChArUcoTrackingAppCoordinator>() == null ||
                FindFirstObjectByType<NetworkRuntimeBootstrap>() != null)
                return;

            var go = new GameObject("[NetworkRuntimeBootstrap]");
            DontDestroyOnLoad(go);
            go.AddComponent<NetworkRuntimeBootstrap>();
        }

        private void Start()
        {
            EnsureNetworkCore();
            EnsureSender();
            EnsureDisplay();
            EnsureRemoteAvatarVisualizer();
        }

        private void Update()
        {
            EnsureSender();
            EnsureRemoteAvatarVisualizer();
        }

        private static void EnsureNetworkCore()
        {
            NetworkLauncher launcher = FindFirstObjectByType<NetworkLauncher>();
            GameObject go;

            if (launcher != null)
            {
                go = launcher.gameObject;
            }
            else
            {
                go = new GameObject("[NetworkCore]");
                go.AddComponent<NetworkLauncher>();
            }

            DontDestroyOnLoad(go);

            if (go.GetComponent<SyncDataBridge>() == null)
                go.AddComponent<SyncDataBridge>();

            if (go.GetComponent<FusionMotionFrameSpawner>() == null)
                go.AddComponent<FusionMotionFrameSpawner>();
        }

        private static void EnsureSender()
        {
            ChArUcoTrackingAppCoordinator coordinator = FindFirstObjectByType<ChArUcoTrackingAppCoordinator>();
            if (coordinator == null)
                return;

            IntentPredictionManager intentManager = coordinator.IntentPredictionManagerRef;
            AvatarDataSender sender = FindFirstObjectByType<AvatarDataSender>();
            if (sender == null)
            {
                var go = new GameObject("[AvatarDataSender]");
                sender = go.AddComponent<AvatarDataSender>();
            }

            sender.Configure(coordinator, intentManager);
        }

        private static void EnsureDisplay()
        {
            if (FindFirstObjectByType<ReceivedDataDisplay>() != null)
                return;

            var go = new GameObject("[ReceivedDataDisplay]");
            DontDestroyOnLoad(go);
            go.AddComponent<ReceivedDataDisplay>();
        }

        private static void EnsureRemoteAvatarVisualizer()
        {
            if (FindFirstObjectByType<RemoteAvatarVisualizer>() != null)
                return;

            var go = new GameObject("[RemoteAvatarVisualizer]");
            DontDestroyOnLoad(go);
            go.AddComponent<RemoteAvatarVisualizer>();
        }
    }
}
#endif

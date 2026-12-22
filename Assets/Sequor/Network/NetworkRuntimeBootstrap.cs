// =============================================================================
// NetworkRuntimeBootstrap.cs
// 运行时自动创建网络所需组件，减少场景手工配置。
//
// 当前项目只有一个主场景，且目标是“同一 APK 双端运行”。因此直接在启动时确保：
//   1. 存在一个持久化的 NetworkLauncher + SyncDataBridge + FusionMotionFrameSpawner
//   2. 存在一个 AvatarDataSender，并自动指向场景里的 coordinator
//   3. 存在一个 ReceivedDataDisplay，用于接收侧 HUD 验证
//   4. 存在一个 RemoteAvatarVisualizer，用于在本地布局中驱动远端 avatar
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

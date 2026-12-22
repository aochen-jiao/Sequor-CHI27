#if SEQUOR_SDK
// =============================================================================
// ReceivedDataDisplay.cs
// Subscribes to SyncDataBridge events and displays received data in a floating HUD.
//
// On the receiving headset, the panel sits below the center of view and shows
//   - Network connection status
//   - Incoming head position and velocity
//   - Idle probability, confidence and the most likely destination
//   - Room initialization data
//
// =============================================================================

using Fusion;
using UnityEngine;
using UnityEngine.UI;

namespace TryAR.Network
{
    public class ReceivedDataDisplay : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("HUD Layout")]
        [Tooltip("Distance from the headset to the HUD in meters.")]
        [SerializeField] private float _distance       = 0.80f;
        [Tooltip("Vertical offset from the center of view. Negative values move the panel down.")]
        [SerializeField] private float _verticalOffset = -0.12f;
        [Tooltip("HUD width in world-space meters.")]
        [SerializeField] private float _panelWidth     = 0.55f;
        [Tooltip("HUD height in world-space meters.")]
        [SerializeField] private float _panelHeight    = 0.34f;
        [Tooltip("Hide the connection/status HUD once the Photon runner is connected.")]
        [SerializeField] private bool _hideAfterNetworkConnected = true;

        // ── Internal state ─────────────────────────────────────────────────────

        private GameObject _overlayRoot;
        private Text _statusText;
        private Text _motionText;
        private Text _intentText;
        private Text _roomText;
        private Text _avatarText;

        private MotionFramePayload _lastMotion;
        private RoomInitPayload    _lastRoom;
        private PlayerRef _lastSender;

        // Incoming frame rate
        private int   _frameCount;
        private float _fpsTimer;
        private float _fps;
        private float _lastReceiveRealtime = float.NegativeInfinity;

        private bool _subscribed;

        // ── Lifecycle ──────────────────────────────────────────────────────────

        private void OnEnable()
        {
            // Retry until the bridge has initialized its singleton and we can subscribe.
            InvokeRepeating(nameof(TrySubscribe), 0f, 0.5f);
        }

        private void OnDisable()
        {
            CancelInvoke(nameof(TrySubscribe));
            Unsubscribe();
        }

        private void Update()
        {
            EnsureOverlay();
            if (UpdateOverlayVisibility())
                return;

            PositionOverlay();
            UpdateReceiveFps();

            // Refresh the network and avatar status labels.
            UpdateStatusText();
            UpdateAvatarText();
        }

        private bool UpdateOverlayVisibility()
        {
            if (_overlayRoot == null)
                return true;

            bool shouldHide =
                _hideAfterNetworkConnected &&
                NetworkLauncher.Instance != null &&
                NetworkLauncher.Instance.IsConnected;

            if (_overlayRoot.activeSelf == shouldHide)
                _overlayRoot.SetActive(!shouldHide);

            return shouldHide;
        }

        // ── Event subscriptions ────────────────────────────────────────────────

        private void TrySubscribe()
        {
            if (_subscribed) return;

            var bridge = SyncDataBridge.Instance;
            if (bridge == null) return;

            bridge.OnMotionFrameReceived += HandleMotionFrame;
            bridge.OnRoomInitReceived    += HandleRoomInit;
            _subscribed = true;
            CancelInvoke(nameof(TrySubscribe));
            Debug.Log("[Display] Subscribed to SyncDataBridge.");
        }

        private void Unsubscribe()
        {
            if (!_subscribed) return;
            var bridge = SyncDataBridge.Instance;
            if (bridge != null)
            {
                bridge.OnMotionFrameReceived -= HandleMotionFrame;
                bridge.OnRoomInitReceived    -= HandleRoomInit;
            }
            _subscribed = false;
        }

        // ── Incoming data ──────────────────────────────────────────────────────

        private void HandleMotionFrame(MotionFramePayload payload, PlayerRef sender)
        {
            _lastMotion = payload;
            _lastSender = sender;
            _lastReceiveRealtime = Time.unscaledTime;

            _frameCount++;

            RefreshMotionText();
            RefreshIntentText();
        }

        private void HandleRoomInit(RoomInitPayload payload, PlayerRef sender)
        {
            _lastRoom = payload;
            RefreshRoomText();
        }

        // ── Refresh the HUD ────────────────────────────────────────────────────

        private void UpdateStatusText()
        {
            if (_statusText == null) return;

            var launcher = NetworkLauncher.Instance;
            if (launcher == null)
            {
                _statusText.text = "<color=#FF6666>NetworkLauncher not found</color>";
                return;
            }

            if (!launcher.IsConnected)
            {
                _statusText.text = "<color=#FFAA44>Connecting to Photon...</color>";
                return;
            }

            string syncStatus = _subscribed
                ? (_lastMotion != null ? $"<color=#88FF88>RECEIVING  {_fps:F0} fps</color>"
                                       : "<color=#FFFF88>Connected — waiting for data</color>")
                : "<color=#FFAA44>Waiting for SyncBridge...</color>";

            string relayStatus = FusionMotionFrameSpawner.Instance != null
                ? FusionMotionFrameSpawner.Instance.Status
                : "no_spawner";

            _statusText.text =
                $"Player {launcher.LocalPlayer}  |  {syncStatus}\n" +
                $"<color=#AACCFF>relay: {relayStatus}</color>";
        }

        private void RefreshMotionText()
        {
            if (_motionText == null || _lastMotion == null) return;
            _motionText.text =
                $"HEAD  from {_lastSender}  age {Mathf.Max(0f, Time.unscaledTime - _lastReceiveRealtime):F2}s\n" +
                $"      pos ({_lastMotion.headPosX:F2}, {_lastMotion.headPosY:F2}, {_lastMotion.headPosZ:F2})\n" +
                $"      vel ({_lastMotion.velX:F2}, {_lastMotion.velY:F2}, {_lastMotion.velZ:F2}) m/s";
        }

        private void RefreshIntentText()
        {
            if (_intentText == null || _lastMotion == null) return;

            string probStr = "—";
            if (_lastMotion.targetProbs != null && _lastMotion.targetProbs.Length > 0)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < _lastMotion.targetProbs.Length; i++)
                {
                    int markerId = (_lastMotion.targetMarkerIds != null && i < _lastMotion.targetMarkerIds.Length)
                        ? _lastMotion.targetMarkerIds[i]
                        : i;
                    sb.Append($"M{markerId}:{_lastMotion.targetProbs[i]:F2} ");
                }
                probStr = sb.ToString().TrimEnd();
            }

            string topTarget = _lastMotion.topTargetMarkerId >= 0
                ? $"Marker {_lastMotion.topTargetMarkerId}"
                : "idle";

            _intentText.text =
                $"INTENT  → {topTarget}  idle={_lastMotion.idleProb:F2}  " +
                $"conf={_lastMotion.confidence:F2}  dir={_lastMotion.directedness:F2}\n" +
                $"probs: {probStr}";
        }

        private void RefreshRoomText()
        {
            if (_roomText == null || _lastRoom == null) return;
            int count = _lastRoom.markers?.Length ?? 0;
            _roomText.text = $"ROOM  {count} markers received";
            if (_lastRoom.markers != null)
            {
                var sb = new System.Text.StringBuilder();
                foreach (var m in _lastRoom.markers)
                    sb.Append($"  M{m.markerId}({m.posX:F1},{m.posY:F1},{m.posZ:F1})");
                _roomText.text += sb.ToString();
            }
        }

        private void UpdateAvatarText()
        {
            if (_avatarText == null)
                return;

            RemoteAvatarVisualizer visualizer = FindFirstObjectByType<RemoteAvatarVisualizer>();
            if (visualizer == null)
            {
                _avatarText.text = "<color=#FF8888>AVATAR  visualizer missing</color>";
                return;
            }

            if (!visualizer.IsAvatarInitialized)
            {
                _avatarText.text = $"<color=#FFCC66>AVATAR  {visualizer.Status}</color>";
                return;
            }

            Vector3 pos = visualizer.AvatarPosition;
            _avatarText.text =
                $"<color=#88FFEE>AVATAR  {visualizer.Status}</color>\n" +
                $"cube pos ({pos.x:F2}, {pos.y:F2}, {pos.z:F2})";
        }

        // ── Create and position the overlay ────────────────────────────────────

        private void EnsureOverlay()
        {
            if (_overlayRoot != null) return;
            if (Camera.main == null)  return;

            _overlayRoot = new GameObject("ReceivedDataDisplay_Overlay");
            _overlayRoot.transform.SetParent(Camera.main.transform, false);

            // World-space canvas with one pixel per millimeter.
            var canvas = _overlayRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var ct = _overlayRoot.GetComponent<RectTransform>();
            ct.sizeDelta     = new Vector2(_panelWidth * 1000f, _panelHeight * 1000f);
            ct.localPosition = new Vector3(0f, _verticalOffset, _distance);
            ct.localRotation = Quaternion.identity;
            ct.localScale    = Vector3.one * 0.001f;

            // Background panel
            var bg = CreatePanel(_overlayRoot.transform,
                                 new Color(0f, 0f, 0f, 0.72f),
                                 new Vector2(0f, 0f), new Vector2(1f, 1f));

            // Text rows from top to bottom
            _statusText = CreateLabel(bg, new Vector2(0f, 0.79f), new Vector2(1f, 0.98f), 13, new Color(1f, 0.85f, 0.2f));
            _motionText = CreateLabel(bg, new Vector2(0f, 0.52f), new Vector2(1f, 0.77f), 11, Color.white);
            _intentText = CreateLabel(bg, new Vector2(0f, 0.28f), new Vector2(1f, 0.48f), 11, new Color(0.5f, 1f, 0.5f));
            _roomText   = CreateLabel(bg, new Vector2(0f, 0.14f), new Vector2(1f, 0.26f), 10, new Color(0.6f, 0.85f, 1f));
            _avatarText = CreateLabel(bg, new Vector2(0f, 0.02f), new Vector2(1f, 0.12f), 10, new Color(1f, 0.9f, 0.5f));

            _statusText.text = "Initializing...";
            _motionText.text = "—";
            _intentText.text = "—";
            _roomText.text   = "—";
            _avatarText.text = "—";
        }

        private void PositionOverlay()
        {
            // EnsureOverlay positions the panel under Camera.main, so it follows the headset automatically.
        }

        private void UpdateReceiveFps()
        {
            if (_frameCount == 0)
                return;

            _fpsTimer += Time.unscaledDeltaTime;
            if (_fpsTimer < 1f)
                return;

            _fps = _frameCount / _fpsTimer;
            _frameCount = 0;
            _fpsTimer = 0f;
        }

        // ── UI helpers ─────────────────────────────────────────────────────────

        private static GameObject CreatePanel(Transform parent, Color color,
                                              Vector2 anchorMin, Vector2 anchorMax)
        {
            var go = new GameObject("Panel");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            go.AddComponent<Image>().color = color;
            return go;
        }

        private static Text CreateLabel(GameObject parent,
                                        Vector2 anchorMin, Vector2 anchorMax,
                                        int fontSize, Color color)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(parent.transform, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin + new Vector2(0.01f, 0f);
            rt.anchorMax = anchorMax - new Vector2(0.01f, 0f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;

            var text = go.AddComponent<Text>();
            text.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize  = fontSize;
            text.color     = color;
            text.alignment = TextAnchor.UpperLeft;
            return text;
        }
    }
}
#endif

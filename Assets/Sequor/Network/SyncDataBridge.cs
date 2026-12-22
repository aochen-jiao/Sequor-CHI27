#if SEQUOR_SDK
// =============================================================================
// SyncDataBridge.cs
// Routes room data and motion updates between headsets.
//
// Each message type uses a different transport.
//   - RoomInit uses Fusion's reliable data streaming API.
//   - MotionFrame uses replicated [Networked] state on a Fusion NetworkObject.
//
// Both arrive as local events. Old motion samples do not queue behind reliable messages.
// =============================================================================

using System;
using System.Text;
using Fusion;
using Fusion.Sockets;
using UnityEngine;

namespace TryAR.Network
{
    /// <summary>
    /// Attach this component to the same GameObject as the NetworkRunner.
    /// It provides a common interface so other scripts can exchange data without calling Photon directly.
    /// </summary>
    public class SyncDataBridge : MonoBehaviour
    {
        private const int MessageTypeRoomInit = 1001;

        public static SyncDataBridge Instance { get; private set; }

        public event Action<MotionFramePayload, PlayerRef> OnMotionFrameReceived;
        public event Action<RoomInitPayload, PlayerRef> OnRoomInitReceived;

        private int _nextRoomSequence   = 1;
        private string _lastRoomInitJson;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        public void SendRoomInit(RoomInitPayload payload)
        {
            string json = JsonUtility.ToJson(payload);
            _lastRoomInitJson = json;

            if (!TryGetRunner(out var runner))
                return;

            byte[] bytes = Encoding.UTF8.GetBytes(json);
            BroadcastReliable(runner, MessageTypeRoomInit, ref _nextRoomSequence, bytes);
        }

        public void HandleReliableData(PlayerRef sender, ReliableKey key, ArraySegment<byte> data)
        {
            HandleReliableData(sender, key, Encoding.UTF8.GetString(data.Array, data.Offset, data.Count));
        }

        public void HandleReliableData(PlayerRef sender, ReliableKey key, ReadOnlySpan<byte> data)
        {
            HandleReliableData(sender, key, Encoding.UTF8.GetString(data));
        }

        public void ResendLatestRoomInitTo(PlayerRef player)
        {
            if (string.IsNullOrEmpty(_lastRoomInitJson) || !TryGetRunner(out var runner))
                return;

            byte[] bytes = Encoding.UTF8.GetBytes(_lastRoomInitJson);
            ReliableKey key = ReliableKey.FromInts(MessageTypeRoomInit, _nextRoomSequence++, player.RawEncoded, 0);
            runner.SendReliableDataToPlayer(player, key, bytes);
            Debug.Log($"[SyncBridge] Re-sent RoomInit to {player}.");
        }

        public void PublishMotionFrame(MotionFramePayload payload, PlayerRef sender)
        {
            OnMotionFrameReceived?.Invoke(payload, sender);
        }

        private void HandleReliableData(PlayerRef sender, ReliableKey key, string json)
        {
            key.GetInts(out int messageType, out _, out _, out _);

            switch (messageType)
            {
                case MessageTypeRoomInit:
                {
                    var payload = JsonUtility.FromJson<RoomInitPayload>(json);
                    if (payload == null)
                    {
                        Debug.LogWarning("[SyncBridge] Failed to parse RoomInitPayload.");
                        return;
                    }

                    OnRoomInitReceived?.Invoke(payload, sender);
                    return;
                }

                default:
                    Debug.LogWarning($"[SyncBridge] Unknown reliable message type: {messageType}. MotionFrame now uses networked state sync.");
                    return;
            }
        }

        private void BroadcastReliable(NetworkRunner runner, int messageType, ref int sequence, byte[] data)
        {
            var remotePlayers = NetworkLauncher.Instance?.RemotePlayers;
            if (remotePlayers == null)
                return;

            foreach (var player in remotePlayers)
            {
                ReliableKey key = ReliableKey.FromInts(messageType, sequence++, player.RawEncoded, 0);
                runner.SendReliableDataToPlayer(player, key, data);
            }
        }

        private static bool TryGetRunner(out NetworkRunner runner)
        {
            runner = NetworkLauncher.Instance?.Runner;
            if (runner == null || !runner.IsRunning)
            {
                Debug.LogWarning("[SyncBridge] Runner is not ready yet.");
                return false;
            }

            return true;
        }
    }
}
#endif

#if SEQUOR_SDK
using System;
using Fusion;
using UnityEngine;

namespace TryAR.Network
{
    /// <summary>
    /// Owns the latest MotionFrame state for one player and republishes it to the local bridge
    /// when remote state changes arrive through Fusion's normal state replication.
    /// </summary>
    public sealed class FusionMotionFrameRelay : NetworkBehaviour
    {
        public const int MaxTargets = 16;

        // The editor assigns the host project's GUID after creating the prefab.
        [SerializeField, HideInInspector] private string _prefabGuid;
        public string PrefabGuid => _prefabGuid;

        [Networked, OnChangedRender(nameof(OnPacketSequenceChanged))]
        private int PacketSequence { get; set; }

        [Networked] private long TimestampMs { get; set; }

        [Networked] private float HeadPosX { get; set; }
        [Networked] private float HeadPosY { get; set; }
        [Networked] private float HeadPosZ { get; set; }
        [Networked] private float HeadRotX { get; set; }
        [Networked] private float HeadRotY { get; set; }
        [Networked] private float HeadRotZ { get; set; }
        [Networked] private float HeadRotW { get; set; }
        [Networked] private float HeadLookYawDeg { get; set; }
        [Networked] private float HeadLookPitchDeg { get; set; }
        [Networked] private float HeadLookConfidence { get; set; }
        [Networked] private float BodyFacingYawDeg { get; set; }
        [Networked] private float TurnInPlaceConfidence { get; set; }
        [Networked] private bool LeftHandTracked { get; set; }
        [Networked] private float LeftHandPosX { get; set; }
        [Networked] private float LeftHandPosY { get; set; }
        [Networked] private float LeftHandPosZ { get; set; }
        [Networked] private float LeftHandRotX { get; set; }
        [Networked] private float LeftHandRotY { get; set; }
        [Networked] private float LeftHandRotZ { get; set; }
        [Networked] private float LeftHandRotW { get; set; }
        [Networked] private bool RightHandTracked { get; set; }
        [Networked] private float RightHandPosX { get; set; }
        [Networked] private float RightHandPosY { get; set; }
        [Networked] private float RightHandPosZ { get; set; }
        [Networked] private float RightHandRotX { get; set; }
        [Networked] private float RightHandRotY { get; set; }
        [Networked] private float RightHandRotZ { get; set; }
        [Networked] private float RightHandRotW { get; set; }
        [Networked] private bool LeftFingersTracked { get; set; }
        [Networked] private float LeftThumbCurl { get; set; }
        [Networked] private float LeftIndexCurl { get; set; }
        [Networked] private float LeftMiddleCurl { get; set; }
        [Networked] private float LeftRingCurl { get; set; }
        [Networked] private float LeftPinkyCurl { get; set; }
        [Networked] private bool RightFingersTracked { get; set; }
        [Networked] private float RightThumbCurl { get; set; }
        [Networked] private float RightIndexCurl { get; set; }
        [Networked] private float RightMiddleCurl { get; set; }
        [Networked] private float RightRingCurl { get; set; }
        [Networked] private float RightPinkyCurl { get; set; }

        [Networked] private bool BodyJointsTracked { get; set; }
        [Networked] private bool ArmsTracked { get; set; }
        [Networked] private bool SpineTracked { get; set; }
        [Networked] private bool LegsTracked { get; set; }
        [Networked] private float LeftShoulderPosX { get; set; }
        [Networked] private float LeftShoulderPosY { get; set; }
        [Networked] private float LeftShoulderPosZ { get; set; }
        [Networked] private float RightShoulderPosX { get; set; }
        [Networked] private float RightShoulderPosY { get; set; }
        [Networked] private float RightShoulderPosZ { get; set; }
        [Networked] private float LeftElbowPosX { get; set; }
        [Networked] private float LeftElbowPosY { get; set; }
        [Networked] private float LeftElbowPosZ { get; set; }
        [Networked] private float RightElbowPosX { get; set; }
        [Networked] private float RightElbowPosY { get; set; }
        [Networked] private float RightElbowPosZ { get; set; }
        [Networked] private float LeftWristPosX { get; set; }
        [Networked] private float LeftWristPosY { get; set; }
        [Networked] private float LeftWristPosZ { get; set; }
        [Networked] private float RightWristPosX { get; set; }
        [Networked] private float RightWristPosY { get; set; }
        [Networked] private float RightWristPosZ { get; set; }

        [Networked] private float HipsPosX { get; set; }
        [Networked] private float HipsPosY { get; set; }
        [Networked] private float HipsPosZ { get; set; }
        [Networked] private float SpineLowerPosX { get; set; }
        [Networked] private float SpineLowerPosY { get; set; }
        [Networked] private float SpineLowerPosZ { get; set; }
        [Networked] private float SpineMiddlePosX { get; set; }
        [Networked] private float SpineMiddlePosY { get; set; }
        [Networked] private float SpineMiddlePosZ { get; set; }
        [Networked] private float SpineUpperPosX { get; set; }
        [Networked] private float SpineUpperPosY { get; set; }
        [Networked] private float SpineUpperPosZ { get; set; }
        [Networked] private float NeckPosX { get; set; }
        [Networked] private float NeckPosY { get; set; }
        [Networked] private float NeckPosZ { get; set; }

        [Networked] private float LeftUpperLegPosX { get; set; }
        [Networked] private float LeftUpperLegPosY { get; set; }
        [Networked] private float LeftUpperLegPosZ { get; set; }
        [Networked] private float LeftLowerLegPosX { get; set; }
        [Networked] private float LeftLowerLegPosY { get; set; }
        [Networked] private float LeftLowerLegPosZ { get; set; }
        [Networked] private float LeftFootPosX { get; set; }
        [Networked] private float LeftFootPosY { get; set; }
        [Networked] private float LeftFootPosZ { get; set; }
        [Networked] private float RightUpperLegPosX { get; set; }
        [Networked] private float RightUpperLegPosY { get; set; }
        [Networked] private float RightUpperLegPosZ { get; set; }
        [Networked] private float RightLowerLegPosX { get; set; }
        [Networked] private float RightLowerLegPosY { get; set; }
        [Networked] private float RightLowerLegPosZ { get; set; }
        [Networked] private float RightFootPosX { get; set; }
        [Networked] private float RightFootPosY { get; set; }
        [Networked] private float RightFootPosZ { get; set; }

        [Networked] private float VelX { get; set; }
        [Networked] private float VelY { get; set; }
        [Networked] private float VelZ { get; set; }
        [Networked] private float AngVelX { get; set; }
        [Networked] private float AngVelY { get; set; }
        [Networked] private float AngVelZ { get; set; }

        [Networked] private float IdleProb { get; set; }
        [Networked] private float Confidence { get; set; }
        [Networked] private float Directedness { get; set; }
        [Networked] private bool WalkGateOpen { get; set; }
        [Networked] private float TargetEntropy { get; set; }
        [Networked] private int TopTargetIndex { get; set; }
        [Networked] private int TopTargetMarkerId { get; set; }
        [Networked] private int TargetCount { get; set; }
        [Networked] private int SemanticTargetMarkerId { get; set; }
        [Networked] private int RemotePoseStateValue { get; set; }
        [Networked] private int RemoteInteractionStateValue { get; set; }
        [Networked] private float InteractionConfidence { get; set; }

        [Networked, Capacity(MaxTargets)]
        private NetworkArray<int> TargetMarkerIds => default;

        [Networked, Capacity(MaxTargets)]
        private NetworkArray<float> TargetProbs => default;

        private MotionFramePayload _pendingLocalPayload;
        private int _pendingLocalVersion;
        private int _appliedLocalVersion;
        private int _lastPublishedSequence;

        public bool HasLocalStateAuthority => Object != null && HasStateAuthority;

        public override void Spawned()
        {
            if (!HasStateAuthority && PacketSequence > 0)
            {
                PublishLatestState();
            }
        }

        public void SetLatestLocalPayload(MotionFramePayload payload)
        {
            _pendingLocalPayload = payload;
            _pendingLocalVersion++;
        }

        public void ClearLatestLocalPayload()
        {
            _pendingLocalPayload = null;
        }

        public override void FixedUpdateNetwork()
        {
            if (!HasStateAuthority)
                return;

            if (_pendingLocalPayload != null && _pendingLocalVersion != _appliedLocalVersion)
            {
                ApplyPayloadToNetworkState(_pendingLocalPayload);
                _appliedLocalVersion = _pendingLocalVersion;
            }
        }

        private void OnPacketSequenceChanged()
        {
            if (HasStateAuthority)
                return;

            PublishLatestState();
        }

        private void PublishLatestState()
        {
            if (PacketSequence <= 0 || PacketSequence == _lastPublishedSequence)
                return;

            _lastPublishedSequence = PacketSequence;

            MotionFramePayload payload = BuildPayloadFromNetworkState();
            PlayerRef sender = Object != null ? Object.StateAuthority : default;
            SyncDataBridge.Instance?.PublishMotionFrame(payload, sender);
        }

        private void ApplyPayloadToNetworkState(MotionFramePayload payload)
        {
            TimestampMs = payload.timestampMs;

            HeadPosX = payload.headPosX;
            HeadPosY = payload.headPosY;
            HeadPosZ = payload.headPosZ;
            HeadRotX = payload.headRotX;
            HeadRotY = payload.headRotY;
            HeadRotZ = payload.headRotZ;
            HeadRotW = payload.headRotW;
            HeadLookYawDeg = payload.headLookYawDeg;
            HeadLookPitchDeg = payload.headLookPitchDeg;
            HeadLookConfidence = payload.headLookConfidence;
            BodyFacingYawDeg = payload.bodyFacingYawDeg;
            TurnInPlaceConfidence = payload.turnInPlaceConfidence;
            LeftHandTracked = payload.leftHandTracked;
            LeftHandPosX = payload.leftHandPosX;
            LeftHandPosY = payload.leftHandPosY;
            LeftHandPosZ = payload.leftHandPosZ;
            LeftHandRotX = payload.leftHandRotX;
            LeftHandRotY = payload.leftHandRotY;
            LeftHandRotZ = payload.leftHandRotZ;
            LeftHandRotW = payload.leftHandRotW;
            RightHandTracked = payload.rightHandTracked;
            RightHandPosX = payload.rightHandPosX;
            RightHandPosY = payload.rightHandPosY;
            RightHandPosZ = payload.rightHandPosZ;
            RightHandRotX = payload.rightHandRotX;
            RightHandRotY = payload.rightHandRotY;
            RightHandRotZ = payload.rightHandRotZ;
            RightHandRotW = payload.rightHandRotW;
            LeftFingersTracked = payload.leftFingersTracked;
            LeftThumbCurl = payload.leftThumbCurl;
            LeftIndexCurl = payload.leftIndexCurl;
            LeftMiddleCurl = payload.leftMiddleCurl;
            LeftRingCurl = payload.leftRingCurl;
            LeftPinkyCurl = payload.leftPinkyCurl;
            RightFingersTracked = payload.rightFingersTracked;
            RightThumbCurl = payload.rightThumbCurl;
            RightIndexCurl = payload.rightIndexCurl;
            RightMiddleCurl = payload.rightMiddleCurl;
            RightRingCurl = payload.rightRingCurl;
            RightPinkyCurl = payload.rightPinkyCurl;

            BodyJointsTracked = payload.bodyJointsTracked;
            ArmsTracked = payload.armsTracked;
            SpineTracked = payload.spineTracked;
            LegsTracked = payload.legsTracked;
            LeftShoulderPosX = payload.leftShoulderPosX;
            LeftShoulderPosY = payload.leftShoulderPosY;
            LeftShoulderPosZ = payload.leftShoulderPosZ;
            RightShoulderPosX = payload.rightShoulderPosX;
            RightShoulderPosY = payload.rightShoulderPosY;
            RightShoulderPosZ = payload.rightShoulderPosZ;
            LeftElbowPosX = payload.leftElbowPosX;
            LeftElbowPosY = payload.leftElbowPosY;
            LeftElbowPosZ = payload.leftElbowPosZ;
            RightElbowPosX = payload.rightElbowPosX;
            RightElbowPosY = payload.rightElbowPosY;
            RightElbowPosZ = payload.rightElbowPosZ;
            LeftWristPosX = payload.leftWristPosX;
            LeftWristPosY = payload.leftWristPosY;
            LeftWristPosZ = payload.leftWristPosZ;
            RightWristPosX = payload.rightWristPosX;
            RightWristPosY = payload.rightWristPosY;
            RightWristPosZ = payload.rightWristPosZ;

            HipsPosX = payload.hipsPosX;
            HipsPosY = payload.hipsPosY;
            HipsPosZ = payload.hipsPosZ;
            SpineLowerPosX = payload.spineLowerPosX;
            SpineLowerPosY = payload.spineLowerPosY;
            SpineLowerPosZ = payload.spineLowerPosZ;
            SpineMiddlePosX = payload.spineMiddlePosX;
            SpineMiddlePosY = payload.spineMiddlePosY;
            SpineMiddlePosZ = payload.spineMiddlePosZ;
            SpineUpperPosX = payload.spineUpperPosX;
            SpineUpperPosY = payload.spineUpperPosY;
            SpineUpperPosZ = payload.spineUpperPosZ;
            NeckPosX = payload.neckPosX;
            NeckPosY = payload.neckPosY;
            NeckPosZ = payload.neckPosZ;

            LeftUpperLegPosX = payload.leftUpperLegPosX;
            LeftUpperLegPosY = payload.leftUpperLegPosY;
            LeftUpperLegPosZ = payload.leftUpperLegPosZ;
            LeftLowerLegPosX = payload.leftLowerLegPosX;
            LeftLowerLegPosY = payload.leftLowerLegPosY;
            LeftLowerLegPosZ = payload.leftLowerLegPosZ;
            LeftFootPosX = payload.leftFootPosX;
            LeftFootPosY = payload.leftFootPosY;
            LeftFootPosZ = payload.leftFootPosZ;
            RightUpperLegPosX = payload.rightUpperLegPosX;
            RightUpperLegPosY = payload.rightUpperLegPosY;
            RightUpperLegPosZ = payload.rightUpperLegPosZ;
            RightLowerLegPosX = payload.rightLowerLegPosX;
            RightLowerLegPosY = payload.rightLowerLegPosY;
            RightLowerLegPosZ = payload.rightLowerLegPosZ;
            RightFootPosX = payload.rightFootPosX;
            RightFootPosY = payload.rightFootPosY;
            RightFootPosZ = payload.rightFootPosZ;

            VelX = payload.velX;
            VelY = payload.velY;
            VelZ = payload.velZ;
            AngVelX = payload.angVelX;
            AngVelY = payload.angVelY;
            AngVelZ = payload.angVelZ;

            IdleProb = payload.idleProb;
            Confidence = payload.confidence;
            Directedness = payload.directedness;
            WalkGateOpen = payload.walkGateOpen;
            TargetEntropy = payload.targetEntropy;
            TopTargetIndex = payload.topTargetIndex;
            TopTargetMarkerId = payload.topTargetMarkerId;
            SemanticTargetMarkerId = payload.semanticTargetMarkerId;
            RemotePoseStateValue = payload.remotePoseState;
            RemoteInteractionStateValue = payload.remoteInteractionState;
            InteractionConfidence = payload.interactionConfidence;

            int count = Mathf.Min(
                MaxTargets,
                Mathf.Min(payload.targetMarkerIds?.Length ?? 0, payload.targetProbs?.Length ?? 0));

            TargetCount = count;
            for (int i = 0; i < MaxTargets; i++)
            {
                int markerId = i < count ? payload.targetMarkerIds[i] : -1;
                float prob = i < count ? payload.targetProbs[i] : 0f;
                TargetMarkerIds.Set(i, markerId);
                TargetProbs.Set(i, prob);
            }

            PacketSequence++;
        }

        private MotionFramePayload BuildPayloadFromNetworkState()
        {
            int count = Mathf.Clamp(TargetCount, 0, MaxTargets);
            int[] markerIds = count > 0 ? new int[count] : Array.Empty<int>();
            float[] probs = count > 0 ? new float[count] : Array.Empty<float>();

            for (int i = 0; i < count; i++)
            {
                markerIds[i] = TargetMarkerIds.Get(i);
                probs[i] = TargetProbs.Get(i);
            }

            return new MotionFramePayload
            {
                timestampMs = TimestampMs,

                headPosX = HeadPosX,
                headPosY = HeadPosY,
                headPosZ = HeadPosZ,
                headRotX = HeadRotX,
                headRotY = HeadRotY,
                headRotZ = HeadRotZ,
                headRotW = HeadRotW,
                headLookYawDeg = HeadLookYawDeg,
                headLookPitchDeg = HeadLookPitchDeg,
                headLookConfidence = HeadLookConfidence,
                bodyFacingYawDeg = BodyFacingYawDeg,
                turnInPlaceConfidence = TurnInPlaceConfidence,
                leftHandTracked = LeftHandTracked,
                leftHandPosX = LeftHandPosX,
                leftHandPosY = LeftHandPosY,
                leftHandPosZ = LeftHandPosZ,
                leftHandRotX = LeftHandRotX,
                leftHandRotY = LeftHandRotY,
                leftHandRotZ = LeftHandRotZ,
                leftHandRotW = LeftHandRotW,
                rightHandTracked = RightHandTracked,
                rightHandPosX = RightHandPosX,
                rightHandPosY = RightHandPosY,
                rightHandPosZ = RightHandPosZ,
                rightHandRotX = RightHandRotX,
                rightHandRotY = RightHandRotY,
                rightHandRotZ = RightHandRotZ,
                rightHandRotW = RightHandRotW,
                leftFingersTracked = LeftFingersTracked,
                leftThumbCurl = LeftThumbCurl,
                leftIndexCurl = LeftIndexCurl,
                leftMiddleCurl = LeftMiddleCurl,
                leftRingCurl = LeftRingCurl,
                leftPinkyCurl = LeftPinkyCurl,
                rightFingersTracked = RightFingersTracked,
                rightThumbCurl = RightThumbCurl,
                rightIndexCurl = RightIndexCurl,
                rightMiddleCurl = RightMiddleCurl,
                rightRingCurl = RightRingCurl,
                rightPinkyCurl = RightPinkyCurl,

                bodyJointsTracked = BodyJointsTracked,
                armsTracked = ArmsTracked,
                spineTracked = SpineTracked,
                legsTracked = LegsTracked,
                leftShoulderPosX = LeftShoulderPosX,
                leftShoulderPosY = LeftShoulderPosY,
                leftShoulderPosZ = LeftShoulderPosZ,
                rightShoulderPosX = RightShoulderPosX,
                rightShoulderPosY = RightShoulderPosY,
                rightShoulderPosZ = RightShoulderPosZ,
                leftElbowPosX = LeftElbowPosX,
                leftElbowPosY = LeftElbowPosY,
                leftElbowPosZ = LeftElbowPosZ,
                rightElbowPosX = RightElbowPosX,
                rightElbowPosY = RightElbowPosY,
                rightElbowPosZ = RightElbowPosZ,
                leftWristPosX = LeftWristPosX,
                leftWristPosY = LeftWristPosY,
                leftWristPosZ = LeftWristPosZ,
                rightWristPosX = RightWristPosX,
                rightWristPosY = RightWristPosY,
                rightWristPosZ = RightWristPosZ,

                hipsPosX = HipsPosX,
                hipsPosY = HipsPosY,
                hipsPosZ = HipsPosZ,
                spineLowerPosX = SpineLowerPosX,
                spineLowerPosY = SpineLowerPosY,
                spineLowerPosZ = SpineLowerPosZ,
                spineMiddlePosX = SpineMiddlePosX,
                spineMiddlePosY = SpineMiddlePosY,
                spineMiddlePosZ = SpineMiddlePosZ,
                spineUpperPosX = SpineUpperPosX,
                spineUpperPosY = SpineUpperPosY,
                spineUpperPosZ = SpineUpperPosZ,
                neckPosX = NeckPosX,
                neckPosY = NeckPosY,
                neckPosZ = NeckPosZ,

                leftUpperLegPosX = LeftUpperLegPosX,
                leftUpperLegPosY = LeftUpperLegPosY,
                leftUpperLegPosZ = LeftUpperLegPosZ,
                leftLowerLegPosX = LeftLowerLegPosX,
                leftLowerLegPosY = LeftLowerLegPosY,
                leftLowerLegPosZ = LeftLowerLegPosZ,
                leftFootPosX = LeftFootPosX,
                leftFootPosY = LeftFootPosY,
                leftFootPosZ = LeftFootPosZ,
                rightUpperLegPosX = RightUpperLegPosX,
                rightUpperLegPosY = RightUpperLegPosY,
                rightUpperLegPosZ = RightUpperLegPosZ,
                rightLowerLegPosX = RightLowerLegPosX,
                rightLowerLegPosY = RightLowerLegPosY,
                rightLowerLegPosZ = RightLowerLegPosZ,
                rightFootPosX = RightFootPosX,
                rightFootPosY = RightFootPosY,
                rightFootPosZ = RightFootPosZ,

                velX = VelX,
                velY = VelY,
                velZ = VelZ,
                angVelX = AngVelX,
                angVelY = AngVelY,
                angVelZ = AngVelZ,

                idleProb = IdleProb,
                confidence = Confidence,
                directedness = Directedness,
                walkGateOpen = WalkGateOpen,
                targetEntropy = TargetEntropy,
                topTargetIndex = TopTargetIndex,
                topTargetMarkerId = TopTargetMarkerId,
                semanticTargetMarkerId = SemanticTargetMarkerId,
                remotePoseState = RemotePoseStateValue,
                remoteInteractionState = RemoteInteractionStateValue,
                interactionConfidence = InteractionConfidence,
                targetMarkerIds = markerIds,
                targetProbs = probs,
            };
        }

        public static bool TryGetLocalAuthority(out FusionMotionFrameRelay relay)
        {
            FusionMotionFrameRelay[] relays =
                FindObjectsByType<FusionMotionFrameRelay>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            for (int i = 0; i < relays.Length; i++)
            {
                if (relays[i] != null && relays[i].HasLocalStateAuthority)
                {
                    relay = relays[i];
                    return true;
                }
            }

            relay = null;
            return false;
        }
    }
}
#endif

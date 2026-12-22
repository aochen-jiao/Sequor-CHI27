#if SEQUOR_SDK
// =============================================================================
// AvatarDataSender.cs
// Samples local tracking data and sends it to the other Quest headset.
//
// The sender publishes two types of data.
//   1. RoomInitPayload sends the room layout once when capture starts with A.
//   2. MotionFramePayload updates the local Fusion relay throughout capture.
//
// Threading
//   Unity, XR and camera APIs must be read on the main thread.
//   Inference can run on a worker thread. Sampling and replication work as follows.
//     - Update() samples the latest motion and replaces the previous snapshot.
//     - FusionMotionFrameRelay copies the latest state on each network tick.
//
// SyncDataBridge sends RoomInit over Fusion's reliable data stream.
// =============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using IntentPrediction;
using TryAR.MarkerTracking;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace TryAR.Network
{
    public class AvatarDataSender : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Data Sources")]
        [Tooltip("ChArUcoTrackingAppCoordinator in this scene.")]
        [SerializeField] private ChArUcoTrackingAppCoordinator _coordinator;

        [Tooltip("IntentPredictionManager in this scene. Leave empty to use the coordinator's manager.")]
        [SerializeField] private IntentPredictionManager _intentManager;

        [Tooltip("World-space pose source for the left hand or controller. Leave empty to find its anchor on the XR rig.")]
        [SerializeField] private Transform _leftHandPoseSource;

        [Tooltip("World-space pose source for the right hand or controller. Leave empty to find its anchor on the XR rig.")]
        [SerializeField] private Transform _rightHandPoseSource;

        [Tooltip("Read XRNode.LeftHand and XRNode.RightHand first. Fall back to the hand or controller anchors if tracking is unavailable.")]
        [SerializeField] private bool _preferXrNodeHandPose = true;

        [Header("Finger Tracking")]
        [Tooltip("Read curl values for all five fingers from Meta/OVR hand tracking to animate the remote avatar's fingers.")]
        [SerializeField] private bool _enableFingerTracking = true;
        [Tooltip("Only synchronize finger poses when hand tracking reports high confidence.")]
        [SerializeField] private bool _requireHighConfidenceFingers = false;
        [SerializeField] private float _fingerCurlOpenAngle = 12f;
        [SerializeField] private float _fingerCurlClosedAngle = 85f;
        private const float MaxFingerCurlClosedAngle = 85f;
        private const float ThumbCurlOpenTipDistanceScale = 0.9f;
        private const float ThumbCurlClosedTipDistanceScale = 0.42f;

        [Header("Body Tracking (Quest 3+)")]
        [Tooltip("Enable Meta body tracking to measure shoulder and elbow positions. Requires Quest 3+ with body tracking enabled in OVR Manager.")]
        [SerializeField] private bool _enableBodyJointTracking = true;
        [Tooltip("UpperBody is enough for shoulder/elbow/wrist and is more reliable than requiring full-body calibration.")]
        [SerializeField] private OVRPlugin.BodyJointSet _bodyJointSet = OVRPlugin.BodyJointSet.UpperBody;
        [SerializeField] private OVRPlugin.BodyTrackingFidelity2 _bodyTrackingFidelity = OVRPlugin.BodyTrackingFidelity2.High;
        [SerializeField] private float _bodyTrackingStartRetrySeconds = 1.0f;
        [SerializeField] private float _bodyTrackingDiagnosticLogSeconds = 2.0f;

        [Header("Debug")]
        [Tooltip("Log each motion sample for debugging. This can reduce performance.")]
        [SerializeField] private bool _verboseLogs = false;
        [SerializeField] private bool _showBodyTrackingHud = false;
        [SerializeField] private float _bodyTrackingHudDistance = 0.75f;
        [SerializeField] private float _bodyTrackingHudHorizontalOffset = -0.16f;
        [SerializeField] private float _bodyTrackingHudVerticalOffset = -0.18f;
        [SerializeField] private float _bodyTrackingHudRefreshIntervalSeconds = 0.1f;

        [Header("Chair Sitting Detection")]
        [SerializeField] private bool _enableChairSittingDetection = true;
        [SerializeField] private int _chairMarkerId = 0;
        [SerializeField] private float _chairNearHoldSeconds = 0.6f;
        [SerializeField] private float _chairLowSpeedHoldSeconds = 0.4f;
        [SerializeField] private float _chairLowHeightHoldSeconds = 0.6f;
        [SerializeField] private float _sitEnterHoldSeconds = 0.6f;
        [SerializeField] private float _sitExitHoldSeconds = 0.8f;
        [SerializeField] private float _chairCenterEnterRadius = 0.75f;
        [SerializeField] private float _chairCenterExitRadius = 0.85f;
        [SerializeField] private float _chairForwardMin = -0.20f;
        [SerializeField] private float _chairForwardMax = 0.70f;
        [SerializeField] private float _chairSideMax = 0.55f;
        [SerializeField] private float _chairLowSpeedThreshold = 0.18f;
        [SerializeField] private float _sitHeadDropThreshold = 0.25f;
        [SerializeField] private float _standHeadRiseThreshold = 0.18f;
        [SerializeField] private float _standingBaselineTauSeconds = 1.5f;
        [SerializeField] private bool _writeSittingDetectionLog = true;

        [Header("Remote Pose State Machine")]
        [Tooltip("Enter Walking after horizontal HMD speed stays above this threshold.")]
        [SerializeField] private float _walkEnterSpeedThreshold = 0.30f;
        [Tooltip("Exit Walking after horizontal HMD speed stays below this threshold.")]
        [SerializeField] private float _walkExitSpeedThreshold = 0.18f;
        [SerializeField] private float _walkEnterHoldSeconds = 0.25f;
        [SerializeField] private float _walkExitHoldSeconds = 0.35f;
        [Tooltip("Suppress Walking enter when the HMD is mostly rotating in place and the intent model still looks idle.")]
        [SerializeField] private float _turnInPlaceAngularSpeedThreshold = 0.9f;
        [SerializeField] private float _turnInPlaceMaxLinearSpeed = 0.55f;
        [SerializeField] private float _turnInPlaceIdleProbThreshold = 0.65f;
        [SerializeField] private float _turnInPlaceDirectednessThreshold = 0.20f;

        [Header("Turn In Place Detection")]
        [SerializeField] private float _turnInPlaceMaxHorizontalSpeed = 0.14f;
        [SerializeField] private float _turnInPlaceEnterHeadYawDegrees = 62f;
        [SerializeField] private float _turnInPlaceExitHeadYawDegrees = 24f;
        [SerializeField] private float _turnInPlaceEnterYawSpeedRadians = 0.9f;
        [SerializeField] private float _turnInPlaceExitYawSpeedRadians = 0.18f;
        [SerializeField] private float _turnInPlaceEnterHoldSeconds = 0.42f;
        [SerializeField] private float _turnInPlaceExitHoldSeconds = 0.45f;
        [SerializeField] private float _turnInPlaceBodyFollowSeconds = 0.26f;
        [SerializeField] private float _turnInPlaceMaxBodyYawSpeedDegrees = 160f;

        // ── Internal state ─────────────────────────────────────────────────────

        private bool  _roomInitSent    = false;
        private bool  _calibratedOnce  = false;   // Whether the first calibration has completed.
        private bool  _recordingSessionActive = false;
        private float _lastAutoWireAttemptTime = float.NegativeInfinity;

        private MotionFramePayload _latestMotionFrame;
        private FusionMotionFrameRelay _localMotionRelay;
        private RemotePoseState _poseState = RemotePoseState.Standing;
        private RemoteInteractionState _interactionState = RemoteInteractionState.None;
        private float _chairNearHoldTime;
        private float _chairLowSpeedHoldTime;
        private float _chairLowHeightHoldTime;
        private float _sitEnterHoldTime;
        private float _sitExitHoldTime;
        private float _walkEnterHoldTime;
        private float _walkExitHoldTime;
        private float _turnEnterHoldTime;
        private float _turnExitHoldTime;
        private bool _turnInPlaceActive;
        private int _activeChairMarkerId = -1;
        private float _standingBaselineHeadHeight;
        private bool _hasStandingBaseline;
        private Vector3 _lastHeadLookBodyForwardWorld = Vector3.forward;
        private bool _hasHeadLookBodyForwardWorld;
        private OVRPlugin.HandState _leftOvrHandState;
        private OVRPlugin.HandState _rightOvrHandState;
        private OVRPlugin.BodyState _cachedBodyState;
        private OVRPlugin.BodyJointSet _activeBodyJointSet = OVRPlugin.BodyJointSet.None;
        private float _nextBodyTrackingStartAttemptTime = float.NegativeInfinity;
        private float _nextBodyTrackingDiagnosticLogTime = float.NegativeInfinity;
        private bool _bodyTrackingStartedBySender;
        private bool _bodyTrackingFallbackAttempted;
        private GameObject _bodyTrackingHudRoot;
        private Text _bodyTrackingHudText;
        private Image _bodyTrackingHudPanel;
        private string _bodyTrackingHudPhase = "Starting";
        private string _lastBodyTrackingStatus = "not sampled";
        private float _nextBodyTrackingHudRefreshTime = float.NegativeInfinity;
        private float _lastBodyTrackingSampleTime = float.NegativeInfinity;
        private bool _lastBodyStateActive;
        private bool _lastBodyTrackingFidelityApplied;
        private bool _lastArmsOk;
        private bool _lastSpineOk;
        private bool _lastLegsOk;
        private bool _lastLeftShoulderOk;
        private bool _lastRightShoulderOk;
        private bool _lastLeftElbowOk;
        private bool _lastRightElbowOk;
        private bool _lastLeftWristOk;
        private bool _lastRightWristOk;
        private bool _lastLeftHandTracked;
        private bool _lastRightHandTracked;
        private bool _lastLeftFingersTracked;
        private bool _lastRightFingersTracked;
        private StreamWriter _sittingLogWriter;
        private string _sittingLogPath;
        private int _sittingLogLinesSinceFlush;
        private const int SittingLogFlushInterval = 30;

        // Mirrors the room settings JSON structure in ChArUcoTrackingAppCoordinator.
        [Serializable] private class RoomSettingFile   { public string updatedAt; public RoomMarkerEntry[] markers; }
        [Serializable] private class RoomMarkerEntry
        {
            public int markerId;
            public Vector3 relativePosition;
            public Quaternion relativeRotation;
            public int numObservations;
            public int semanticKind;
            public string semanticLabel;
            public Vector2 sizeMeters;
            public bool markerAtTopCenter;
            public Vector3 localLengthAxis;
            public Vector3 localWidthAxis;
            public string semanticDescription;
        }

        // ── Lifecycle ──────────────────────────────────────────────────────────

        private void Start()
        {
            TryAutoWireSources(forceLog: true);

            if (NetworkLauncher.Instance != null)
                NetworkLauncher.Instance.OnRemotePlayerJoined += HandleRemotePlayerJoined;
        }

        private void OnDestroy()
        {
            if (NetworkLauncher.Instance != null)
                NetworkLauncher.Instance.OnRemotePlayerJoined -= HandleRemotePlayerJoined;

            StopBodyTrackingIfOwned();
            if (_bodyTrackingHudRoot != null)
                Destroy(_bodyTrackingHudRoot);
            CloseSittingDetectionLog();
        }

        private void Update()
        {
            TryAutoWireSources();
            _bodyTrackingHudPhase = ResolveBodyTrackingHudPhase();
            UpdateBodyTrackingHud();

            if (_coordinator == null) return;

            // ── Wait for calibration ───────────────────────────────────────────
            if (!_coordinator.IsCalibrated) return;

            // ── Initialize once after calibration ──────────────────────────────
            if (!_calibratedOnce)
            {
                _calibratedOnce = true;
                _roomInitSent   = false;
                Debug.Log("[Sender] Calibration detected — waiting for formal recording to start before sending.");

                // Retry binding the intent manager if it was unavailable at startup.
                if (_intentManager == null)
                    _intentManager = _coordinator.IntentPredictionManagerRef;
            }

            if (!_coordinator.IsRecording)
            {
                if (_recordingSessionActive)
                {
                    _recordingSessionActive = false;
                    _roomInitSent = false;
                    _latestMotionFrame = null;
                    _localMotionRelay?.ClearLatestLocalPayload();
                    ResetSittingDetectionState();
                    StopBodyTrackingIfOwned();
                    ClearBodyTrackingSnapshot("recording stopped");
                    CloseSittingDetectionLog();
                    Debug.Log("[Sender] Formal recording stopped — network sending paused until the next A-start.");
                }
                return;
            }

            if (!_recordingSessionActive)
            {
                _recordingSessionActive = true;
                _roomInitSent = false;
                ResetSittingDetectionState();
                OpenSittingDetectionLog();
                Debug.Log("[Sender] Formal recording started — enabling RoomInit and MotionFrame sending.");
            }

            // ── Send the room layout ───────────────────────────────────────────
            if (!_roomInitSent)
                TrySendRoomInit();

            SampleLatestMotionFrame();
            PushLatestMotionFrameToRelay();
            UpdateBodyTrackingHud(true);
        }

        // ── Room Init ─────────────────────────────────────────────────────────

        private void TrySendRoomInit()
        {
            var bridge = SyncDataBridge.Instance;
            if (bridge == null) return;   // Retry next frame when the bridge is ready.

            string filePath = Path.Combine(Application.persistentDataPath, "RoomSetting.json");
            if (!File.Exists(filePath)) return;   // The file is created after the first inspection.

            try
            {
                string          raw      = File.ReadAllText(filePath);
                RoomSettingFile roomData = JsonUtility.FromJson<RoomSettingFile>(raw);

                if (roomData?.markers == null || roomData.markers.Length == 0) return;

                var payload = new RoomInitPayload
                {
                    timestampMs = GetTimestampMs(),
                    markers     = new MarkerData[roomData.markers.Length],
                };

                for (int i = 0; i < roomData.markers.Length; i++)
                {
                    var m = roomData.markers[i];
                    payload.markers[i] = new MarkerData
                    {
                        markerId = m.markerId,
                        posX = m.relativePosition.x,
                        posY = m.relativePosition.y,
                        posZ = m.relativePosition.z,
                        rotX = m.relativeRotation.x,
                        rotY = m.relativeRotation.y,
                        rotZ = m.relativeRotation.z,
                        rotW = m.relativeRotation.w,
                    };
                }

                bridge.SendRoomInit(payload);
                _roomInitSent = true;
                Debug.Log($"[Sender] RoomInit sent — {payload.markers.Length} markers.");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Sender] Failed to read/send RoomSetting.json: {ex.Message}");
            }
        }

        // ── Motion Frame ──────────────────────────────────────────────────────

        private void SampleLatestMotionFrame()
        {
            if (Camera.main == null) return;

            // ── Head pose relative to the calibration origin ───────────────────
            Pose      origin = _coordinator.CalibrationOriginPose;
            Transform head   = Camera.main.transform;
            Quaternion invRot = Quaternion.Inverse(origin.rotation);

            Vector3    relPos = invRot * (head.position - origin.position);
            Quaternion relRot = invRot * head.rotation;

            // ── Velocities in the calibrated coordinate frame ──────────────────
            InputDevice headDevice = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            headDevice.TryGetFeatureValue(CommonUsages.deviceVelocity,        out Vector3 rawVel);
            headDevice.TryGetFeatureValue(CommonUsages.deviceAngularVelocity, out Vector3 rawAngVel);
            Vector3 relVel    = invRot * rawVel;
            Vector3 relAngVel = invRot * rawAngVel;

            // ── Intent prediction ──────────────────────────────────────────────
            IntentPredictionResult intent = _intentManager?.LatestResult;
            var markerIds = _coordinator.IntentTargetMarkerIds;

            var payload = new MotionFramePayload
            {
                timestampMs = GetTimestampMs(),

                headPosX = relPos.x, headPosY = relPos.y, headPosZ = relPos.z,
                headRotX = relRot.x, headRotY = relRot.y, headRotZ = relRot.z, headRotW = relRot.w,

                velX    = relVel.x,    velY    = relVel.y,    velZ    = relVel.z,
                angVelX = relAngVel.x, angVelY = relAngVel.y, angVelZ = relAngVel.z,
            };

            if (intent != null)
            {
                payload.idleProb      = intent.IdleProb;
                payload.confidence    = intent.Confidence;
                payload.directedness  = intent.Directedness;
                payload.walkGateOpen  = intent.WalkGateOpen;
                payload.targetEntropy = intent.TargetEntropy;
                payload.targetMarkerIds = markerIds.Count > 0
                    ? new int[markerIds.Count]
                    : Array.Empty<int>();

                for (int i = 0; i < markerIds.Count; i++)
                    payload.targetMarkerIds[i] = markerIds[i];

                int topIdx = intent.TopTargetIndex();
                payload.topTargetIndex    = topIdx;
                payload.topTargetMarkerId = (topIdx >= 0 && topIdx < markerIds.Count)
                    ? markerIds[topIdx] : -1;

                // Copy the probabilities so the packet has its own snapshot.
                payload.targetProbs = intent.TargetProbs != null
                    ? (float[])intent.TargetProbs.Clone()
                    : null;
            }
            else
            {
                // Inspection or weight loading may still be pending. Report idle until a result is available.
                payload.idleProb          = 1f;
                payload.walkGateOpen      = false;
                payload.topTargetIndex    = -1;
                payload.topTargetMarkerId = -1;
                payload.targetMarkerIds   = markerIds.Count > 0
                    ? new int[markerIds.Count]
                    : Array.Empty<int>();

                for (int i = 0; i < markerIds.Count; i++)
                    payload.targetMarkerIds[i] = markerIds[i];
            }

            UpdateSittingDetection(payload, relPos, rawVel, rawAngVel, head.position, intent);
            UpdateHeadLookPayload(payload, head.rotation, rawVel, rawAngVel);
            UpdateHandPayload(payload, head.position);
            UpdateBodyJointPayload(payload, head.position);
            _latestMotionFrame = payload;

            if (_verboseLogs)
                Debug.Log($"[Sender] sampled {_latestMotionFrame}");
        }

        private void UpdateSittingDetection(MotionFramePayload payload, Vector3 relHeadPos, Vector3 worldVelocity, Vector3 worldAngularVelocity, Vector3 worldHeadPos, IntentPredictionResult intent)
        {
            if (!_enableChairSittingDetection || _coordinator == null || payload == null)
            {
                ApplyInteractionPayload(payload, RemotePoseState.Standing, RemoteInteractionState.None, -1, 0f);
                return;
            }

            float dt = Mathf.Max(Time.deltaTime, 1e-6f);
            int chairMarkerId = ResolveChairMarkerForSitting(payload, relHeadPos);
            Pose seatPose = default;
            bool hasSeatAnchor = chairMarkerId >= 0 && TryGetChairSeatAnchorRelativePose(chairMarkerId, out seatPose);
            bool hasFloor = TryGetFloorWorldY(out float floorY);
            float topProb = GetTopTargetProbability(intent);
            bool chairTarget = chairMarkerId >= 0 && payload.topTargetMarkerId == chairMarkerId;
            float horizontalSpeed = HorizontalNorm(worldVelocity);
            float angularSpeed = worldAngularVelocity.magnitude;
            float headHeight = hasFloor ? worldHeadPos.y - floorY : relHeadPos.y;

            if (!_hasStandingBaseline)
            {
                _standingBaselineHeadHeight = headHeight;
                _hasStandingBaseline = true;
            }

            float centerDist = float.PositiveInfinity;
            float forwardDist = 0f;
            float sideDist = 0f;
            bool nearChair = false;
            if (hasSeatAnchor)
            {
                Vector3 chairForward = ProjectHorizontal(seatPose.rotation * Vector3.forward).normalized;
                if (chairForward.sqrMagnitude <= 1e-8f)
                    chairForward = Vector3.forward;
                Vector3 chairRight = ProjectHorizontal(seatPose.rotation * Vector3.right).normalized;
                if (chairRight.sqrMagnitude <= 1e-8f)
                    chairRight = Vector3.right;

                Vector3 toHead = ProjectHorizontal(relHeadPos - seatPose.position);
                centerDist = toHead.magnitude;
                forwardDist = Vector3.Dot(toHead, chairForward);
                sideDist = Vector3.Dot(toHead, chairRight);
                nearChair =
                    centerDist <= _chairCenterEnterRadius &&
                    forwardDist >= _chairForwardMin &&
                    forwardDist <= _chairForwardMax &&
                    Mathf.Abs(sideDist) <= _chairSideMax;
            }

            bool nearChairBaselineFreeze =
                hasSeatAnchor &&
                centerDist <= Mathf.Max(_chairCenterEnterRadius, _chairCenterExitRadius) + 0.25f;
            bool baselineFrozen = _interactionState != RemoteInteractionState.None || nearChairBaselineFreeze;
            float heightRiseFromSitting = headHeight - (_standingBaselineHeadHeight - _sitHeadDropThreshold);
            bool canUpdateBaseline = !baselineFrozen && horizontalSpeed < 0.45f && heightRiseFromSitting > 0f;
            if (canUpdateBaseline)
            {
                float alpha = AlphaFromTau(dt, _standingBaselineTauSeconds);
                _standingBaselineHeadHeight = Mathf.Lerp(_standingBaselineHeadHeight, Mathf.Max(_standingBaselineHeadHeight, headHeight), alpha);
            }

            bool lowSpeed = horizontalSpeed <= _chairLowSpeedThreshold;
            float headDrop = _standingBaselineHeadHeight - headHeight;
            bool lowHeight = headDrop >= _sitHeadDropThreshold;

            _chairNearHoldTime = UpdateHoldTime(_chairNearHoldTime, nearChair, dt);
            _chairLowSpeedHoldTime = UpdateHoldTime(_chairLowSpeedHoldTime, lowSpeed, dt);
            _chairLowHeightHoldTime = UpdateHoldTime(_chairLowHeightHoldTime, lowHeight, dt);

            bool nearReady = _chairNearHoldTime >= _chairNearHoldSeconds;
            bool speedReady = _chairLowSpeedHoldTime >= _chairLowSpeedHoldSeconds;
            bool heightReady = _chairLowHeightHoldTime >= _chairLowHeightHoldSeconds;
            bool sitCandidate = nearReady && speedReady && heightReady;

            _sitEnterHoldTime = UpdateHoldTime(_sitEnterHoldTime, sitCandidate, dt);

            bool exitSitting =
                centerDist > _chairCenterExitRadius ||
                headHeight >= _standingBaselineHeadHeight - _standHeadRiseThreshold;
            _sitExitHoldTime = UpdateHoldTime(_sitExitHoldTime, exitSitting, dt);

            if (_interactionState == RemoteInteractionState.Sitting)
            {
                if (_sitExitHoldTime >= _sitExitHoldSeconds)
                {
                    _interactionState = nearReady ? RemoteInteractionState.SitCandidate : RemoteInteractionState.None;
                    _sitEnterHoldTime = 0f;
                    _sitExitHoldTime = 0f;
                }
            }
            else if (_sitEnterHoldTime >= _sitEnterHoldSeconds)
            {
                _interactionState = RemoteInteractionState.Sitting;
                _sitExitHoldTime = 0f;
            }
            else if (nearReady && (speedReady || heightReady))
            {
                _interactionState = RemoteInteractionState.SitCandidate;
            }
            else if (nearReady)
            {
                _interactionState = RemoteInteractionState.ChairApproach;
            }
            else
            {
                _interactionState = RemoteInteractionState.None;
            }

            bool turnInPlaceSuppressed;
            RemotePoseState poseState = UpdatePoseState(
                _interactionState,
                horizontalSpeed,
                angularSpeed,
                intent,
                dt,
                out turnInPlaceSuppressed);
            float confidence = ComputeInteractionConfidence(nearReady, speedReady, heightReady);
            int semanticTargetId = _interactionState == RemoteInteractionState.None ? -1 : chairMarkerId;
            if (_interactionState == RemoteInteractionState.None)
                _activeChairMarkerId = -1;
            else
                _activeChairMarkerId = semanticTargetId;
            ApplyInteractionPayload(payload, poseState, _interactionState, semanticTargetId, confidence);

            WriteSittingDetectionLog(
                payload,
                hasSeatAnchor,
                hasFloor,
                chairTarget,
                nearChair,
                lowSpeed,
                lowHeight,
                headHeight,
                _standingBaselineHeadHeight,
                headDrop,
                horizontalSpeed,
                angularSpeed,
                centerDist,
                forwardDist,
                sideDist,
                topProb,
                nearReady,
                speedReady,
                heightReady,
                sitCandidate,
                turnInPlaceSuppressed,
                baselineFrozen,
                canUpdateBaseline);
        }

        private void ApplyInteractionPayload(
            MotionFramePayload payload,
            RemotePoseState poseState,
            RemoteInteractionState interactionState,
            int semanticTargetId,
            float confidence)
        {
            if (payload == null)
                return;

            payload.semanticTargetMarkerId = semanticTargetId;
            payload.remoteInteractionState = (int)interactionState;
            payload.remotePoseState = (int)poseState;
            payload.interactionConfidence = Mathf.Clamp01(confidence);
        }

        private int ResolveChairMarkerForSitting(MotionFramePayload payload, Vector3 relHeadPos)
        {
            if (_coordinator == null)
                return _chairMarkerId;

            if (TryFindBestNearbyChairMarker(relHeadPos, out int nearbyChairMarkerId))
                return nearbyChairMarkerId;

            int topTargetId = payload != null ? payload.topTargetMarkerId : -1;
            if (topTargetId >= 0 &&
                _coordinator.IsChairMarker(topTargetId) &&
                _coordinator.TryGetChairSeatAnchorWorldPose(topTargetId, out _))
            {
                return topTargetId;
            }

            if (_activeChairMarkerId >= 0 &&
                _coordinator.IsChairMarker(_activeChairMarkerId) &&
                _coordinator.TryGetChairSeatAnchorWorldPose(_activeChairMarkerId, out _))
            {
                return _activeChairMarkerId;
            }

            if (_coordinator.IsChairMarker(_chairMarkerId) &&
                _coordinator.TryGetChairSeatAnchorWorldPose(_chairMarkerId, out _))
            {
                return _chairMarkerId;
            }

            return -1;
        }

        private bool TryFindBestNearbyChairMarker(Vector3 relHeadPos, out int chairMarkerId)
        {
            chairMarkerId = -1;
            float bestScore = float.PositiveInfinity;
            bool hasActiveChairCandidate = false;

            IReadOnlyList<int> markerIds = _coordinator.IntentTargetMarkerIds;
            for (int i = 0; i < markerIds.Count; i++)
            {
                int markerId = markerIds[i];
                if (!_coordinator.IsChairMarker(markerId) ||
                    !TryGetChairSeatAnchorRelativePose(markerId, out Pose seatPose))
                {
                    continue;
                }

                Vector3 chairForward = ProjectHorizontal(seatPose.rotation * Vector3.forward).normalized;
                if (chairForward.sqrMagnitude <= 1e-8f)
                    chairForward = Vector3.forward;
                Vector3 chairRight = ProjectHorizontal(seatPose.rotation * Vector3.right).normalized;
                if (chairRight.sqrMagnitude <= 1e-8f)
                    chairRight = Vector3.right;

                Vector3 toHead = ProjectHorizontal(relHeadPos - seatPose.position);
                float centerDist = toHead.magnitude;
                float forwardDist = Vector3.Dot(toHead, chairForward);
                float sideDist = Vector3.Dot(toHead, chairRight);

                float candidateRadius = Mathf.Max(_chairCenterEnterRadius, _chairCenterExitRadius) + 0.25f;
                bool inCandidateZone =
                    centerDist <= candidateRadius &&
                    forwardDist >= _chairForwardMin - 0.25f &&
                    forwardDist <= _chairForwardMax + 0.25f &&
                    Mathf.Abs(sideDist) <= _chairSideMax + 0.25f;
                if (!inCandidateZone)
                    continue;

                if (_interactionState != RemoteInteractionState.None && markerId == _activeChairMarkerId)
                    hasActiveChairCandidate = true;

                float forwardPenalty =
                    Mathf.Max(0f, _chairForwardMin - forwardDist) +
                    Mathf.Max(0f, forwardDist - _chairForwardMax);
                float sidePenalty = Mathf.Max(0f, Mathf.Abs(sideDist) - _chairSideMax);
                float score = centerDist + forwardPenalty * 1.5f + sidePenalty * 1.5f;
                if (_interactionState != RemoteInteractionState.None && markerId == _activeChairMarkerId)
                    score -= 0.20f;

                if (score < bestScore)
                {
                    bestScore = score;
                    chairMarkerId = markerId;
                }
            }

            if (hasActiveChairCandidate)
                chairMarkerId = _activeChairMarkerId;

            return chairMarkerId >= 0;
        }

        private RemotePoseState UpdatePoseState(
            RemoteInteractionState interactionState,
            float horizontalSpeed,
            float angularSpeed,
            IntentPredictionResult intent,
            float dt,
            out bool turnInPlaceSuppressed)
        {
            turnInPlaceSuppressed = false;

            // Pose-state priority:
            // 1. Sitting wins whenever the semantic chair detector is in Sitting.
            // 2. Otherwise Walking uses hysteresis: a higher enter speed, lower exit speed, and short hold times.
            // 3. Everything non-sitting and non-walking is Standing, including standing idle and chair approach.
            if (interactionState == RemoteInteractionState.Sitting)
            {
                _poseState = RemotePoseState.Sitting;
                _walkEnterHoldTime = 0f;
                _walkExitHoldTime = 0f;
                ResetTurnInPlaceState();
                return _poseState;
            }

            // Freeze pose during chair approach to avoid Walking->Standing->Sitting flash.
            // Exception: if we're already in Sitting pose, the user is getting UP — exit to
            // Standing immediately so the remote avatar doesn't hover in an elevated sitting pose.
            if (interactionState == RemoteInteractionState.ChairApproach ||
                interactionState == RemoteInteractionState.SitCandidate)
            {
                _walkEnterHoldTime = 0f;
                _walkExitHoldTime = 0f;
                ResetTurnInPlaceState();
                if (_poseState == RemotePoseState.Sitting || _poseState == RemotePoseState.Turning)
                    _poseState = RemotePoseState.Standing;
                return _poseState;
            }

            bool turnInPlaceCandidate =
                angularSpeed >= _turnInPlaceAngularSpeedThreshold &&
                horizontalSpeed <= _turnInPlaceMaxLinearSpeed &&
                (intent == null ||
                 intent.IdleProb >= _turnInPlaceIdleProbThreshold ||
                 !intent.WalkGateOpen ||
                 intent.Directedness <= _turnInPlaceDirectednessThreshold);
            bool walkingSignal = horizontalSpeed >= _walkEnterSpeedThreshold && !turnInPlaceCandidate;
            bool standingSignal = horizontalSpeed <= _walkExitSpeedThreshold;
            turnInPlaceSuppressed = turnInPlaceCandidate && horizontalSpeed >= _walkEnterSpeedThreshold;
            _walkEnterHoldTime = UpdateHoldTime(_walkEnterHoldTime, walkingSignal, dt);
            _walkExitHoldTime = UpdateHoldTime(_walkExitHoldTime, standingSignal, dt);

            if (_poseState == RemotePoseState.Walking)
            {
                if (_walkExitHoldTime >= _walkExitHoldSeconds)
                    _poseState = RemotePoseState.Standing;
            }
            else
            {
                if (_walkEnterHoldTime >= _walkEnterHoldSeconds)
                    _poseState = RemotePoseState.Walking;
                else
                    _poseState = RemotePoseState.Standing;
            }

            if (_poseState == RemotePoseState.Walking)
                ResetTurnInPlaceState();

            return _poseState;
        }

        private void UpdateHeadLookPayload(
            MotionFramePayload payload,
            Quaternion headWorldRotation,
            Vector3 worldVelocity,
            Vector3 worldAngularVelocity)
        {
            if (payload == null)
                return;

            Vector3 headForward = headWorldRotation * Vector3.forward;
            Vector3 headForwardHorizontal = ProjectHorizontal(headForward);
            if (headForwardHorizontal.sqrMagnitude <= 1e-8f)
            {
                Vector3 bodyForwardFallback = _hasHeadLookBodyForwardWorld ? _lastHeadLookBodyForwardWorld : Vector3.forward;
                payload.bodyFacingYawDeg = BodyFacingYawDegFromWorldForward(bodyForwardFallback);
                payload.headLookConfidence = 0f;
                payload.turnInPlaceConfidence = 0f;
                return;
            }

            headForwardHorizontal.Normalize();
            Vector3 bodyForward = ResolveHeadLookBodyForwardWorld(headForwardHorizontal, worldVelocity);
            float headYawBeforeBodyFollow = Mathf.DeltaAngle(
                0f,
                Vector3.SignedAngle(bodyForward, headForwardHorizontal, Vector3.up));

            UpdateTurnInPlaceDetection(
                payload,
                ref bodyForward,
                headYawBeforeBodyFollow,
                worldVelocity,
                worldAngularVelocity);

            payload.headLookYawDeg = Mathf.DeltaAngle(
                0f,
                Vector3.SignedAngle(bodyForward, headForwardHorizontal, Vector3.up));
            payload.headLookPitchDeg = Mathf.Asin(Mathf.Clamp(headForward.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
            payload.bodyFacingYawDeg = BodyFacingYawDegFromWorldForward(bodyForward);
            payload.headLookConfidence = 1f;
        }

        private void UpdateTurnInPlaceDetection(
            MotionFramePayload payload,
            ref Vector3 bodyForward,
            float headYawDeg,
            Vector3 worldVelocity,
            Vector3 worldAngularVelocity)
        {
            float dt = Mathf.Max(Time.deltaTime, 1e-6f);
            float horizontalSpeed = HorizontalNorm(worldVelocity);
            float yawSpeed = Mathf.Abs(worldAngularVelocity.y);
            float absHeadYaw = Mathf.Abs(headYawDeg);
            bool semanticBusy = _interactionState != RemoteInteractionState.None;
            bool walking = payload.remotePoseState == (int)RemotePoseState.Walking;
            bool intentLooksIdle =
                payload.idleProb >= _turnInPlaceIdleProbThreshold ||
                !payload.walkGateOpen ||
                payload.directedness <= _turnInPlaceDirectednessThreshold;

            if (semanticBusy || walking)
            {
                ResetTurnInPlaceState();
                payload.turnInPlaceConfidence = 0f;
                return;
            }

            bool enterSignal =
                horizontalSpeed <= _turnInPlaceMaxHorizontalSpeed &&
                absHeadYaw >= _turnInPlaceEnterHeadYawDegrees &&
                yawSpeed >= _turnInPlaceEnterYawSpeedRadians &&
                intentLooksIdle;

            bool exitSignal =
                semanticBusy ||
                walking ||
                horizontalSpeed > _turnInPlaceMaxHorizontalSpeed * 1.35f ||
                (absHeadYaw <= _turnInPlaceExitHeadYawDegrees &&
                 yawSpeed <= _turnInPlaceExitYawSpeedRadians);

            _turnEnterHoldTime = UpdateHoldTime(_turnEnterHoldTime, enterSignal, dt);
            _turnExitHoldTime = UpdateHoldTime(_turnExitHoldTime, exitSignal, dt);

            if (_turnInPlaceActive)
            {
                if (_turnExitHoldTime >= _turnInPlaceExitHoldSeconds)
                {
                    _turnInPlaceActive = false;
                    _turnEnterHoldTime = 0f;
                    _turnExitHoldTime = 0f;
                }
            }
            else if (_turnEnterHoldTime >= _turnInPlaceEnterHoldSeconds)
            {
                _turnInPlaceActive = true;
                _turnExitHoldTime = 0f;
            }

            if (!_turnInPlaceActive)
            {
                payload.turnInPlaceConfidence = 0f;
                return;
            }

            float followAlpha = AlphaFromTau(dt, _turnInPlaceBodyFollowSeconds);
            float desiredStep = Mathf.DeltaAngle(0f, headYawDeg) * followAlpha;
            float maxStep = Mathf.Max(_turnInPlaceMaxBodyYawSpeedDegrees, 1f) * dt;
            float bodyYawStep = Mathf.Clamp(desiredStep, -maxStep, maxStep);

            if (Mathf.Abs(bodyYawStep) > 0.001f)
            {
                bodyForward = Quaternion.AngleAxis(bodyYawStep, Vector3.up) * bodyForward;
                bodyForward = RememberHeadLookBodyForward(bodyForward);
            }

            payload.remotePoseState = (int)RemotePoseState.Turning;
            _poseState = RemotePoseState.Turning;
            payload.turnInPlaceConfidence = Mathf.Clamp01(
                Mathf.InverseLerp(_turnInPlaceEnterHeadYawDegrees, 90f, absHeadYaw) *
                Mathf.InverseLerp(_turnInPlaceEnterYawSpeedRadians, _turnInPlaceEnterYawSpeedRadians * 2f, yawSpeed));
        }

        private Vector3 ResolveHeadLookBodyForwardWorld(Vector3 fallbackHeadForward, Vector3 worldVelocity)
        {
            if ((_interactionState == RemoteInteractionState.Sitting ||
                 _interactionState == RemoteInteractionState.SitCandidate ||
                 _interactionState == RemoteInteractionState.ChairApproach) &&
                _coordinator != null &&
                _coordinator.TryGetChairSeatAnchorWorldPose(GetHeadLookChairMarkerId(), out Pose seatPose))
            {
                Vector3 chairForward = ProjectHorizontal(seatPose.rotation * Vector3.forward);
                if (chairForward.sqrMagnitude > 1e-8f)
                    return RememberHeadLookBodyForward(chairForward.normalized);
            }

            Vector3 walkingForward = ProjectHorizontal(worldVelocity);
            if (_poseState == RemotePoseState.Walking && walkingForward.sqrMagnitude > 1e-6f)
                return RememberHeadLookBodyForward(walkingForward.normalized);

            if (_hasHeadLookBodyForwardWorld)
                return _lastHeadLookBodyForwardWorld;

            return RememberHeadLookBodyForward(fallbackHeadForward);
        }

        private Vector3 RememberHeadLookBodyForward(Vector3 forward)
        {
            Vector3 horizontal = ProjectHorizontal(forward);
            if (horizontal.sqrMagnitude <= 1e-8f)
                return _hasHeadLookBodyForwardWorld ? _lastHeadLookBodyForwardWorld : Vector3.forward;

            _lastHeadLookBodyForwardWorld = horizontal.normalized;
            _hasHeadLookBodyForwardWorld = true;
            return _lastHeadLookBodyForwardWorld;
        }

        private float BodyFacingYawDegFromWorldForward(Vector3 bodyForwardWorld)
        {
            Pose origin = _coordinator != null ? _coordinator.CalibrationOriginPose : new Pose(Vector3.zero, Quaternion.identity);
            Vector3 relativeForward = Quaternion.Inverse(origin.rotation) * bodyForwardWorld;
            relativeForward = ProjectHorizontal(relativeForward);
            if (relativeForward.sqrMagnitude <= 1e-8f)
                return 0f;

            relativeForward.Normalize();
            return Mathf.Atan2(relativeForward.x, relativeForward.z) * Mathf.Rad2Deg;
        }

        private void UpdateHandPayload(MotionFramePayload payload, Vector3 headWorldPosition)
        {
            Quaternion bodyWorldRotation = ResolveBodyWorldRotationForHands();

            if (TryGetWorldHandPose(XRNode.LeftHand, _leftHandPoseSource, out Pose leftWorldPose))
                ApplyHandPayload(payload, true, leftWorldPose, headWorldPosition, bodyWorldRotation);
            else
                ClearHandPayload(payload, true);

            if (TryGetWorldHandPose(XRNode.RightHand, _rightHandPoseSource, out Pose rightWorldPose))
                ApplyHandPayload(payload, false, rightWorldPose, headWorldPosition, bodyWorldRotation);
            else
                ClearHandPayload(payload, false);

            UpdateFingerPayload(payload);
        }

        private bool TryGetWorldHandPose(XRNode node, Transform source, out Pose worldPose)
        {
            if (_preferXrNodeHandPose && TryGetXrNodeWorldPose(node, out worldPose))
                return true;

            if (source != null && source.gameObject.activeInHierarchy)
            {
                worldPose = new Pose(source.position, source.rotation);
                return true;
            }

            return TryGetXrNodeWorldPose(node, out worldPose);
        }

        private Quaternion ResolveBodyWorldRotationForHands()
        {
            Vector3 bodyForward = _hasHeadLookBodyForwardWorld
                ? _lastHeadLookBodyForwardWorld
                : Vector3.forward;
            bodyForward = ProjectHorizontal(bodyForward);
            if (bodyForward.sqrMagnitude <= 1e-8f)
                bodyForward = Vector3.forward;

            return Quaternion.LookRotation(bodyForward.normalized, Vector3.up);
        }

        private static bool TryGetXrNodeWorldPose(XRNode node, out Pose worldPose)
        {
            worldPose = default;
            InputDevice handDevice = InputDevices.GetDeviceAtXRNode(node);
            if (!handDevice.isValid)
                return false;

            if (handDevice.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && !tracked)
                return false;

            if (!handDevice.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 handLocalPos) ||
                !handDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion handLocalRot))
            {
                return false;
            }

            if (!TryGetTrackingToWorld(out Vector3 trackingToWorldPos, out Quaternion trackingToWorldRot))
                return false;

            worldPose = new Pose(
                trackingToWorldPos + trackingToWorldRot * handLocalPos,
                trackingToWorldRot * handLocalRot);
            return true;
        }

        private static bool TryGetTrackingToWorld(out Vector3 trackingToWorldPos, out Quaternion trackingToWorldRot)
        {
            trackingToWorldPos = Vector3.zero;
            trackingToWorldRot = Quaternion.identity;

            Transform headTransform = Camera.main != null ? Camera.main.transform : null;
            if (headTransform == null)
                return false;

            InputDevice headDevice = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (!headDevice.isValid ||
                !headDevice.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 headLocalPos) ||
                !headDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion headLocalRot))
            {
                return false;
            }

            trackingToWorldRot = headTransform.rotation * Quaternion.Inverse(headLocalRot);
            trackingToWorldPos = headTransform.position - trackingToWorldRot * headLocalPos;
            return true;
        }

        private static void ApplyHandPayload(
            MotionFramePayload payload,
            bool left,
            Pose worldPose,
            Vector3 headWorldPosition,
            Quaternion bodyWorldRotation)
        {
            // Store hand targets in sender body-local space, not ChArUco marker space.
            // Marker calibration can include roll/pitch or axis flips, which would invert
            // the vertical/left-right hand offsets when retargeted onto the humanoid.
            Vector3 bodyLocalOffset = Quaternion.Inverse(bodyWorldRotation) * (worldPose.position - headWorldPosition);
            Quaternion bodyLocalRotation = Quaternion.Inverse(bodyWorldRotation) * worldPose.rotation;

            if (left)
            {
                payload.leftHandTracked = true;
                payload.leftHandPosX = bodyLocalOffset.x;
                payload.leftHandPosY = bodyLocalOffset.y;
                payload.leftHandPosZ = bodyLocalOffset.z;
                payload.leftHandRotX = bodyLocalRotation.x;
                payload.leftHandRotY = bodyLocalRotation.y;
                payload.leftHandRotZ = bodyLocalRotation.z;
                payload.leftHandRotW = bodyLocalRotation.w;
            }
            else
            {
                payload.rightHandTracked = true;
                payload.rightHandPosX = bodyLocalOffset.x;
                payload.rightHandPosY = bodyLocalOffset.y;
                payload.rightHandPosZ = bodyLocalOffset.z;
                payload.rightHandRotX = bodyLocalRotation.x;
                payload.rightHandRotY = bodyLocalRotation.y;
                payload.rightHandRotZ = bodyLocalRotation.z;
                payload.rightHandRotW = bodyLocalRotation.w;
            }
        }

        private static void ClearHandPayload(MotionFramePayload payload, bool left)
        {
            if (left)
            {
                payload.leftHandTracked = false;
                payload.leftHandRotW = 1f;
                ClearFingerPayload(payload, true);
            }
            else
            {
                payload.rightHandTracked = false;
                payload.rightHandRotW = 1f;
                ClearFingerPayload(payload, false);
            }
        }

        private void UpdateFingerPayload(MotionFramePayload payload)
        {
            if (payload == null)
                return;

            if (_enableFingerTracking &&
                payload.leftHandTracked &&
                TrySampleFingerCurls(
                    true,
                    out float leftThumb,
                    out float leftIndex,
                    out float leftMiddle,
                    out float leftRing,
                    out float leftPinky))
            {
                ApplyFingerPayload(payload, true, leftThumb, leftIndex, leftMiddle, leftRing, leftPinky);
            }
            else
            {
                ClearFingerPayload(payload, true);
            }

            if (_enableFingerTracking &&
                payload.rightHandTracked &&
                TrySampleFingerCurls(
                    false,
                    out float rightThumb,
                    out float rightIndex,
                    out float rightMiddle,
                    out float rightRing,
                    out float rightPinky))
            {
                ApplyFingerPayload(payload, false, rightThumb, rightIndex, rightMiddle, rightRing, rightPinky);
            }
            else
            {
                ClearFingerPayload(payload, false);
            }

            _lastLeftFingersTracked = payload.leftFingersTracked;
            _lastRightFingersTracked = payload.rightFingersTracked;
        }

        private bool TrySampleFingerCurls(
            bool left,
            out float thumbCurl,
            out float indexCurl,
            out float middleCurl,
            out float ringCurl,
            out float pinkyCurl)
        {
            thumbCurl = indexCurl = middleCurl = ringCurl = pinkyCurl = 0f;
            OVRPlugin.Hand hand = left ? OVRPlugin.Hand.HandLeft : OVRPlugin.Hand.HandRight;
            OVRPlugin.HandState state = left ? _leftOvrHandState : _rightOvrHandState;
            if (!OVRPlugin.GetHandState(OVRPlugin.Step.Render, hand, ref state))
                return false;

            if (left)
                _leftOvrHandState = state;
            else
                _rightOvrHandState = state;

            bool handTracked = (state.Status & OVRPlugin.HandStatus.HandTracked) != 0;
            if (!handTracked)
                return false;

            if (_requireHighConfidenceFingers &&
                state.HandConfidence != OVRPlugin.TrackingConfidence.High)
            {
                return false;
            }

            if (TryComputeFingerCurlsFromJointPositions(
                    state,
                    out thumbCurl,
                    out indexCurl,
                    out middleCurl,
                    out ringCurl,
                    out pinkyCurl))
            {
                return true;
            }

            bool inputValid = (state.Status & OVRPlugin.HandStatus.InputStateValid) != 0;
            return inputValid &&
                   TryComputeFingerCurlsFromPinch(
                       state,
                       out thumbCurl,
                       out indexCurl,
                       out middleCurl,
                       out ringCurl,
                       out pinkyCurl);
        }

        private bool TryComputeFingerCurlsFromJointPositions(
            OVRPlugin.HandState state,
            out float thumbCurl,
            out float indexCurl,
            out float middleCurl,
            out float ringCurl,
            out float pinkyCurl)
        {
            thumbCurl = indexCurl = middleCurl = ringCurl = pinkyCurl = 0f;
            if (state.BonePositions == null ||
                state.BonePositions.Length <= (int)OVRPlugin.BoneId.XRHand_LittleTip)
            {
                return false;
            }

            bool thumbOk = TryComputeThumbCurl(state, out thumbCurl);
            bool indexOk = TryComputeFingerCurl(
                state,
                OVRPlugin.BoneId.XRHand_IndexProximal,
                OVRPlugin.BoneId.XRHand_IndexIntermediate,
                OVRPlugin.BoneId.XRHand_IndexDistal,
                OVRPlugin.BoneId.XRHand_IndexTip,
                out indexCurl);
            bool middleOk = TryComputeFingerCurl(
                state,
                OVRPlugin.BoneId.XRHand_MiddleProximal,
                OVRPlugin.BoneId.XRHand_MiddleIntermediate,
                OVRPlugin.BoneId.XRHand_MiddleDistal,
                OVRPlugin.BoneId.XRHand_MiddleTip,
                out middleCurl);
            bool ringOk = TryComputeFingerCurl(
                state,
                OVRPlugin.BoneId.XRHand_RingProximal,
                OVRPlugin.BoneId.XRHand_RingIntermediate,
                OVRPlugin.BoneId.XRHand_RingDistal,
                OVRPlugin.BoneId.XRHand_RingTip,
                out ringCurl);
            bool pinkyOk = TryComputeFingerCurl(
                state,
                OVRPlugin.BoneId.XRHand_LittleProximal,
                OVRPlugin.BoneId.XRHand_LittleIntermediate,
                OVRPlugin.BoneId.XRHand_LittleDistal,
                OVRPlugin.BoneId.XRHand_LittleTip,
                out pinkyCurl);

            bool anyJointCurl = thumbOk || indexOk || middleOk || ringOk || pinkyOk;
            if (!anyJointCurl)
                return false;

            if (!thumbOk)
                thumbCurl = GetPinchCurl(state, OVRPlugin.HandFinger.Thumb);
            if (!indexOk)
                indexCurl = GetPinchCurl(state, OVRPlugin.HandFinger.Index);
            if (!middleOk)
                middleCurl = GetPinchCurl(state, OVRPlugin.HandFinger.Middle);
            if (!ringOk)
                ringCurl = GetPinchCurl(state, OVRPlugin.HandFinger.Ring);
            if (!pinkyOk)
                pinkyCurl = GetPinchCurl(state, OVRPlugin.HandFinger.Pinky);

            return true;
        }

        private bool TryComputeThumbCurl(OVRPlugin.HandState state, out float curl)
        {
            curl = 0f;

            // Primary: use thumb's own joint angles to detect extended thumb (e.g. thumbs-up).
            // This avoids false curl when other fingers are curled but the thumb is straight.
            bool angleOk = TryComputeFingerCurl(
                state,
                OVRPlugin.BoneId.XRHand_ThumbMetacarpal,
                OVRPlugin.BoneId.XRHand_ThumbProximal,
                OVRPlugin.BoneId.XRHand_ThumbDistal,
                OVRPlugin.BoneId.XRHand_ThumbTip,
                out float angleCurl);

            // Fallback: distance-based metric (thumb tip proximity to index/middle tips).
            bool distOk = TryComputeThumbCurlFromDistance(state, out float distCurl);

            if (angleOk && distOk)
                curl = Mathf.Min(angleCurl, distCurl);
            else if (angleOk)
                curl = angleCurl;
            else if (distOk)
                curl = distCurl;
            else
                return false;

            return true;
        }

        private bool TryComputeThumbCurlFromDistance(OVRPlugin.HandState state, out float curl)
        {
            curl = 0f;
            if (!TryGetBonePosition(state, OVRPlugin.BoneId.XRHand_ThumbTip, out Vector3 thumbTip) ||
                !TryGetBonePosition(state, OVRPlugin.BoneId.XRHand_IndexDistal, out Vector3 indexDistal) ||
                !TryGetBonePosition(state, OVRPlugin.BoneId.XRHand_IndexTip, out Vector3 indexTip) ||
                !TryGetBonePosition(state, OVRPlugin.BoneId.XRHand_MiddleDistal, out Vector3 middleDistal) ||
                !TryGetBonePosition(state, OVRPlugin.BoneId.XRHand_MiddleTip, out Vector3 middleTip))
            {
                return false;
            }

            float indexLength = EstimateFingerLength(
                state,
                OVRPlugin.BoneId.XRHand_IndexProximal,
                OVRPlugin.BoneId.XRHand_IndexIntermediate,
                OVRPlugin.BoneId.XRHand_IndexDistal,
                OVRPlugin.BoneId.XRHand_IndexTip);
            if (indexLength <= 1e-5f)
                return false;

            float nearestFingerTipDistance = Mathf.Min(
                Vector3.Distance(thumbTip, indexTip),
                Vector3.Distance(thumbTip, middleTip),
                Vector3.Distance(thumbTip, indexDistal),
                Vector3.Distance(thumbTip, middleDistal));

            float openDistance = indexLength * ThumbCurlOpenTipDistanceScale;
            float closedDistance = indexLength * ThumbCurlClosedTipDistanceScale;
            curl = Mathf.Clamp01(Mathf.InverseLerp(openDistance, closedDistance, nearestFingerTipDistance));
            return true;
        }

        private bool TryComputeFingerCurl(
            OVRPlugin.HandState state,
            OVRPlugin.BoneId baseJoint,
            OVRPlugin.BoneId proximalJoint,
            OVRPlugin.BoneId distalJoint,
            OVRPlugin.BoneId tipJoint,
            out float curl)
        {
            curl = 0f;
            Vector3 basePos = ToVector3(state.BonePositions[(int)baseJoint]);
            Vector3 proximalPos = ToVector3(state.BonePositions[(int)proximalJoint]);
            Vector3 distalPos = ToVector3(state.BonePositions[(int)distalJoint]);
            Vector3 tipPos = ToVector3(state.BonePositions[(int)tipJoint]);

            Vector3 first = proximalPos - basePos;
            Vector3 second = distalPos - proximalPos;
            Vector3 third = tipPos - distalPos;
            if (first.sqrMagnitude <= 1e-8f ||
                second.sqrMagnitude <= 1e-8f ||
                third.sqrMagnitude <= 1e-8f)
            {
                return false;
            }

            float bendAngle = Vector3.Angle(first, second) + Vector3.Angle(second, third);
            float closedAngle = Mathf.Min(_fingerCurlClosedAngle, MaxFingerCurlClosedAngle);
            closedAngle = Mathf.Max(closedAngle, _fingerCurlOpenAngle + 1f);
            curl = Mathf.Clamp01(Mathf.InverseLerp(_fingerCurlOpenAngle, closedAngle, bendAngle));
            return true;
        }

        private static bool TryGetBonePosition(
            OVRPlugin.HandState state,
            OVRPlugin.BoneId bone,
            out Vector3 position)
        {
            position = Vector3.zero;
            if (state.BonePositions == null ||
                state.BonePositions.Length <= (int)bone)
            {
                return false;
            }

            position = ToVector3(state.BonePositions[(int)bone]);
            return true;
        }

        private static float EstimateFingerLength(
            OVRPlugin.HandState state,
            OVRPlugin.BoneId proximalJoint,
            OVRPlugin.BoneId intermediateJoint,
            OVRPlugin.BoneId distalJoint,
            OVRPlugin.BoneId tipJoint)
        {
            if (!TryGetBonePosition(state, proximalJoint, out Vector3 proximal) ||
                !TryGetBonePosition(state, intermediateJoint, out Vector3 intermediate) ||
                !TryGetBonePosition(state, distalJoint, out Vector3 distal) ||
                !TryGetBonePosition(state, tipJoint, out Vector3 tip))
            {
                return 0f;
            }

            return Vector3.Distance(proximal, intermediate) +
                   Vector3.Distance(intermediate, distal) +
                   Vector3.Distance(distal, tip);
        }

        private static bool TryComputeFingerCurlsFromPinch(
            OVRPlugin.HandState state,
            out float thumbCurl,
            out float indexCurl,
            out float middleCurl,
            out float ringCurl,
            out float pinkyCurl)
        {
            indexCurl = GetPinchCurl(state, OVRPlugin.HandFinger.Index);
            middleCurl = GetPinchCurl(state, OVRPlugin.HandFinger.Middle);
            ringCurl = GetPinchCurl(state, OVRPlugin.HandFinger.Ring);
            pinkyCurl = GetPinchCurl(state, OVRPlugin.HandFinger.Pinky);
            thumbCurl = Mathf.Max(indexCurl, middleCurl, ringCurl, pinkyCurl);
            return state.PinchStrength != null &&
                   state.PinchStrength.Length == (int)OVRPlugin.HandFinger.Max;
        }

        private static void ApplyFingerPayload(
            MotionFramePayload payload,
            bool left,
            float thumbCurl,
            float indexCurl,
            float middleCurl,
            float ringCurl,
            float pinkyCurl)
        {
            if (left)
            {
                payload.leftFingersTracked = true;
                payload.leftThumbCurl = Mathf.Clamp01(thumbCurl);
                payload.leftIndexCurl = Mathf.Clamp01(indexCurl);
                payload.leftMiddleCurl = Mathf.Clamp01(middleCurl);
                payload.leftRingCurl = Mathf.Clamp01(ringCurl);
                payload.leftPinkyCurl = Mathf.Clamp01(pinkyCurl);
            }
            else
            {
                payload.rightFingersTracked = true;
                payload.rightThumbCurl = Mathf.Clamp01(thumbCurl);
                payload.rightIndexCurl = Mathf.Clamp01(indexCurl);
                payload.rightMiddleCurl = Mathf.Clamp01(middleCurl);
                payload.rightRingCurl = Mathf.Clamp01(ringCurl);
                payload.rightPinkyCurl = Mathf.Clamp01(pinkyCurl);
            }
        }

        private static void ClearFingerPayload(MotionFramePayload payload, bool left)
        {
            if (payload == null)
                return;

            if (left)
            {
                payload.leftFingersTracked = false;
                payload.leftThumbCurl = 0f;
                payload.leftIndexCurl = 0f;
                payload.leftMiddleCurl = 0f;
                payload.leftRingCurl = 0f;
                payload.leftPinkyCurl = 0f;
            }
            else
            {
                payload.rightFingersTracked = false;
                payload.rightThumbCurl = 0f;
                payload.rightIndexCurl = 0f;
                payload.rightMiddleCurl = 0f;
                payload.rightRingCurl = 0f;
                payload.rightPinkyCurl = 0f;
            }
        }

        private void UpdateBodyJointPayload(MotionFramePayload payload, Vector3 headWorldPosition)
        {
            if (payload == null)
                return;

            _lastLeftHandTracked = payload.leftHandTracked;
            _lastRightHandTracked = payload.rightHandTracked;
            ClearBodyJointTrackingFlags(payload);
            if (!_enableBodyJointTracking)
            {
                ClearBodyTrackingSnapshot("body tracking disabled");
                return;
            }

            Quaternion fallbackBodyWorldRotation = ResolveBodyWorldRotationForHands();

            if (!TryGetBodyStateForPayload())
            {
                _lastArmsOk = false;
                _lastSpineOk = false;
                _lastLegsOk = false;
                return;
            }

            // Use the upper-arm root as the transmitted shoulder anchor. Meta's
            // Body_*Shoulder joints are clavicle/shoulder-chain joints near the
            // chest, so their left/right separation is too small for humanoid IK.
            bool leftShoulderOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.Body_LeftArmUpper,
                out Vector3 leftShoulderWorld);
            bool rightShoulderOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.Body_RightArmUpper,
                out Vector3 rightShoulderWorld);
            bool leftElbowOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.Body_LeftArmLower,
                out Vector3 leftElbowWorld);
            bool rightElbowOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.Body_RightArmLower,
                out Vector3 rightElbowWorld);
            bool leftWristOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.Body_LeftHandWrist,
                out Vector3 leftWristWorld);
            bool rightWristOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.Body_RightHandWrist,
                out Vector3 rightWristWorld);

            // Spine joints
            bool hipsOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.Body_Hips,
                out Vector3 hipsWorld);
            bool spineLowerOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.Body_SpineLower,
                out Vector3 spineLowerWorld);
            bool spineMiddleOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.Body_SpineMiddle,
                out Vector3 spineMiddleWorld);
            bool spineUpperOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.Body_SpineUpper,
                out Vector3 spineUpperWorld);
            bool neckOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.Body_Neck,
                out Vector3 neckWorld);

            // Leg joints (FullBody mode)
            bool leftUpperLegOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.FullBody_LeftUpperLeg,
                out Vector3 leftUpperLegWorld);
            bool leftLowerLegOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.FullBody_LeftLowerLeg,
                out Vector3 leftLowerLegWorld);
            bool leftFootOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.FullBody_LeftFootAnkle,
                out Vector3 leftFootWorld);
            bool rightUpperLegOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.FullBody_RightUpperLeg,
                out Vector3 rightUpperLegWorld);
            bool rightLowerLegOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.FullBody_RightLowerLeg,
                out Vector3 rightLowerLegWorld);
            bool rightFootOk = TryReadBodyJointWorld(_cachedBodyState, OVRPlugin.BoneId.FullBody_RightFootAnkle,
                out Vector3 rightFootWorld);

            if (!leftWristOk && payload.leftHandTracked)
            {
                leftWristWorld = headWorldPosition + fallbackBodyWorldRotation * payload.LeftHandPosition;
                leftWristOk = true;
            }
            if (!rightWristOk && payload.rightHandTracked)
            {
                rightWristWorld = headWorldPosition + fallbackBodyWorldRotation * payload.RightHandPosition;
                rightWristOk = true;
            }

            Quaternion bodyWorldRotation = fallbackBodyWorldRotation;
            if (TryBuildAnatomicalBodyWorldRotation(
                    leftShoulderOk,
                    leftShoulderWorld,
                    rightShoulderOk,
                    rightShoulderWorld,
                    out Quaternion anatomicalBodyWorldRotation))
            {
                bodyWorldRotation = anatomicalBodyWorldRotation;
                payload.bodyFacingYawDeg =
                    BodyFacingYawDegFromWorldForward(bodyWorldRotation * Vector3.forward);

                RebaseHandPayloadToBodyFrame(
                    payload,
                    headWorldPosition,
                    fallbackBodyWorldRotation,
                    bodyWorldRotation);
            }

            bool armsOk = leftShoulderOk && rightShoulderOk &&
                          leftElbowOk && rightElbowOk &&
                          leftWristOk && rightWristOk;
            bool spineOk = hipsOk && spineLowerOk && spineMiddleOk && spineUpperOk && neckOk;
            bool legsOk = leftUpperLegOk && leftLowerLegOk && leftFootOk &&
                          rightUpperLegOk && rightLowerLegOk && rightFootOk;

            payload.armsTracked = armsOk;
            payload.spineTracked = spineOk;
            payload.legsTracked = legsOk;
            payload.bodyJointsTracked = armsOk && spineOk;

            _lastBodyStateActive = true;
            _lastBodyTrackingSampleTime = Time.unscaledTime;
            _lastArmsOk = armsOk;
            _lastSpineOk = spineOk;
            _lastLegsOk = legsOk;
            _lastLeftShoulderOk = leftShoulderOk;
            _lastRightShoulderOk = rightShoulderOk;
            _lastLeftElbowOk = leftElbowOk;
            _lastRightElbowOk = rightElbowOk;
            _lastLeftWristOk = leftWristOk;
            _lastRightWristOk = rightWristOk;
            _lastBodyTrackingStatus = armsOk
                ? (spineOk ? "body joints OK" : "arms OK, spine incomplete")
                : "arm joints incomplete";

            if (!armsOk)
            {
                LogBodyTrackingDiagnostic(
                    "arm joints incomplete " +
                    $"LU={BoolToInt(leftShoulderOk)} RU={BoolToInt(rightShoulderOk)} " +
                    $"LE={BoolToInt(leftElbowOk)} RE={BoolToInt(rightElbowOk)} " +
                    $"LW={BoolToInt(leftWristOk)} RW={BoolToInt(rightWristOk)}");
            }

            if (leftShoulderOk)
            {
                Vector3 leftShoulderLocal = ToBodyLocalOffset(leftShoulderWorld, headWorldPosition, bodyWorldRotation);
                payload.leftShoulderPosX = leftShoulderLocal.x;
                payload.leftShoulderPosY = leftShoulderLocal.y;
                payload.leftShoulderPosZ = leftShoulderLocal.z;
            }
            if (rightShoulderOk)
            {
                Vector3 rightShoulderLocal = ToBodyLocalOffset(rightShoulderWorld, headWorldPosition, bodyWorldRotation);
                payload.rightShoulderPosX = rightShoulderLocal.x;
                payload.rightShoulderPosY = rightShoulderLocal.y;
                payload.rightShoulderPosZ = rightShoulderLocal.z;
            }
            if (leftElbowOk)
            {
                Vector3 leftElbowLocal = ToBodyLocalOffset(leftElbowWorld, headWorldPosition, bodyWorldRotation);
                payload.leftElbowPosX = leftElbowLocal.x;
                payload.leftElbowPosY = leftElbowLocal.y;
                payload.leftElbowPosZ = leftElbowLocal.z;
            }
            if (rightElbowOk)
            {
                Vector3 rightElbowLocal = ToBodyLocalOffset(rightElbowWorld, headWorldPosition, bodyWorldRotation);
                payload.rightElbowPosX = rightElbowLocal.x;
                payload.rightElbowPosY = rightElbowLocal.y;
                payload.rightElbowPosZ = rightElbowLocal.z;
            }
            if (leftWristOk)
            {
                Vector3 leftWristLocal = ToBodyLocalOffset(leftWristWorld, headWorldPosition, bodyWorldRotation);
                payload.leftWristPosX = leftWristLocal.x;
                payload.leftWristPosY = leftWristLocal.y;
                payload.leftWristPosZ = leftWristLocal.z;
            }
            if (rightWristOk)
            {
                Vector3 rightWristLocal = ToBodyLocalOffset(rightWristWorld, headWorldPosition, bodyWorldRotation);
                payload.rightWristPosX = rightWristLocal.x;
                payload.rightWristPosY = rightWristLocal.y;
                payload.rightWristPosZ = rightWristLocal.z;
            }

            // Spine joints
            if (hipsOk)
            {
                Vector3 hipsLocal = ToBodyLocalOffset(hipsWorld, headWorldPosition, bodyWorldRotation);
                payload.hipsPosX = hipsLocal.x;
                payload.hipsPosY = hipsLocal.y;
                payload.hipsPosZ = hipsLocal.z;
            }
            if (spineLowerOk)
            {
                Vector3 spineLowerLocal = ToBodyLocalOffset(spineLowerWorld, headWorldPosition, bodyWorldRotation);
                payload.spineLowerPosX = spineLowerLocal.x;
                payload.spineLowerPosY = spineLowerLocal.y;
                payload.spineLowerPosZ = spineLowerLocal.z;
            }
            if (spineMiddleOk)
            {
                Vector3 spineMiddleLocal = ToBodyLocalOffset(spineMiddleWorld, headWorldPosition, bodyWorldRotation);
                payload.spineMiddlePosX = spineMiddleLocal.x;
                payload.spineMiddlePosY = spineMiddleLocal.y;
                payload.spineMiddlePosZ = spineMiddleLocal.z;
            }
            if (spineUpperOk)
            {
                Vector3 spineUpperLocal = ToBodyLocalOffset(spineUpperWorld, headWorldPosition, bodyWorldRotation);
                payload.spineUpperPosX = spineUpperLocal.x;
                payload.spineUpperPosY = spineUpperLocal.y;
                payload.spineUpperPosZ = spineUpperLocal.z;
            }
            if (neckOk)
            {
                Vector3 neckLocal = ToBodyLocalOffset(neckWorld, headWorldPosition, bodyWorldRotation);
                payload.neckPosX = neckLocal.x;
                payload.neckPosY = neckLocal.y;
                payload.neckPosZ = neckLocal.z;
            }

            // Leg joints (FullBody mode)
            if (leftUpperLegOk)
            {
                Vector3 leftUpperLegLocal = ToBodyLocalOffset(leftUpperLegWorld, headWorldPosition, bodyWorldRotation);
                payload.leftUpperLegPosX = leftUpperLegLocal.x;
                payload.leftUpperLegPosY = leftUpperLegLocal.y;
                payload.leftUpperLegPosZ = leftUpperLegLocal.z;
            }
            if (leftLowerLegOk)
            {
                Vector3 leftLowerLegLocal = ToBodyLocalOffset(leftLowerLegWorld, headWorldPosition, bodyWorldRotation);
                payload.leftLowerLegPosX = leftLowerLegLocal.x;
                payload.leftLowerLegPosY = leftLowerLegLocal.y;
                payload.leftLowerLegPosZ = leftLowerLegLocal.z;
            }
            if (leftFootOk)
            {
                Vector3 leftFootLocal = ToBodyLocalOffset(leftFootWorld, headWorldPosition, bodyWorldRotation);
                payload.leftFootPosX = leftFootLocal.x;
                payload.leftFootPosY = leftFootLocal.y;
                payload.leftFootPosZ = leftFootLocal.z;
            }
            if (rightUpperLegOk)
            {
                Vector3 rightUpperLegLocal = ToBodyLocalOffset(rightUpperLegWorld, headWorldPosition, bodyWorldRotation);
                payload.rightUpperLegPosX = rightUpperLegLocal.x;
                payload.rightUpperLegPosY = rightUpperLegLocal.y;
                payload.rightUpperLegPosZ = rightUpperLegLocal.z;
            }
            if (rightLowerLegOk)
            {
                Vector3 rightLowerLegLocal = ToBodyLocalOffset(rightLowerLegWorld, headWorldPosition, bodyWorldRotation);
                payload.rightLowerLegPosX = rightLowerLegLocal.x;
                payload.rightLowerLegPosY = rightLowerLegLocal.y;
                payload.rightLowerLegPosZ = rightLowerLegLocal.z;
            }
            if (rightFootOk)
            {
                Vector3 rightFootLocal = ToBodyLocalOffset(rightFootWorld, headWorldPosition, bodyWorldRotation);
                payload.rightFootPosX = rightFootLocal.x;
                payload.rightFootPosY = rightFootLocal.y;
                payload.rightFootPosZ = rightFootLocal.z;
            }
        }

        private static void ClearBodyJointTrackingFlags(MotionFramePayload payload)
        {
            payload.bodyJointsTracked = false;
            payload.armsTracked = false;
            payload.spineTracked = false;
            payload.legsTracked = false;
        }

        private void ClearBodyTrackingSnapshot(string status)
        {
            _lastBodyStateActive = false;
            _lastArmsOk = false;
            _lastSpineOk = false;
            _lastLegsOk = false;
            _lastLeftShoulderOk = false;
            _lastRightShoulderOk = false;
            _lastLeftElbowOk = false;
            _lastRightElbowOk = false;
            _lastLeftWristOk = false;
            _lastRightWristOk = false;
            _lastBodyTrackingStatus = status;
        }

        private bool TryGetBodyStateForPayload()
        {
            if (!EnsureBodyTrackingStarted())
                return false;

            try
            {
                if (OVRPlugin.GetBodyState4(OVRPlugin.Step.Render, _activeBodyJointSet, ref _cachedBodyState))
                {
                    _cachedBodyState.JointSet = _activeBodyJointSet;
                    _lastBodyStateActive = true;
                    _lastBodyTrackingSampleTime = Time.unscaledTime;
                    _lastBodyTrackingStatus = "body state active";
                    return true;
                }
            }
            catch (Exception ex)
            {
                ClearBodyTrackingSnapshot("GetBodyState4 exception");
                Debug.LogWarning($"[Sender] GetBodyState4({_activeBodyJointSet}) threw: {ex.Message}. Body joints disabled for this frame.");
                return false;
            }

            if (_activeBodyJointSet == OVRPlugin.BodyJointSet.FullBody && !_bodyTrackingFallbackAttempted)
            {
                _bodyTrackingFallbackAttempted = true;
                Debug.LogWarning("[Sender] FullBody body tracking is inactive; falling back to UpperBody for shoulder/elbow/wrist.");
                StopBodyTrackingIfOwned();
                if (StartBodyTracking(OVRPlugin.BodyJointSet.UpperBody))
                {
                    try
                    {
                        if (OVRPlugin.GetBodyState4(OVRPlugin.Step.Render, _activeBodyJointSet, ref _cachedBodyState))
                        {
                            _cachedBodyState.JointSet = _activeBodyJointSet;
                            _lastBodyStateActive = true;
                            _lastBodyTrackingSampleTime = Time.unscaledTime;
                            _lastBodyTrackingStatus = "body state active after UpperBody fallback";
                            return true;
                        }
                    }
                    catch (Exception ex)
                    {
                        ClearBodyTrackingSnapshot("GetBodyState4 fallback exception");
                        Debug.LogWarning($"[Sender] GetBodyState4({_activeBodyJointSet}) after fallback threw: {ex.Message}.");
                    }
                }
            }

            ClearBodyTrackingSnapshot("body state inactive");
            LogBodyTrackingDiagnostic("body state inactive");
            return false;
        }

        private bool EnsureBodyTrackingStarted()
        {
            if (_activeBodyJointSet != OVRPlugin.BodyJointSet.None)
                return true;

            if (Time.unscaledTime < _nextBodyTrackingStartAttemptTime)
                return false;

            _nextBodyTrackingStartAttemptTime =
                Time.unscaledTime + Mathf.Max(_bodyTrackingStartRetrySeconds, 0.1f);

            OVRPlugin.BodyJointSet requestedJointSet = _bodyJointSet == OVRPlugin.BodyJointSet.None
                ? OVRPlugin.BodyJointSet.UpperBody
                : _bodyJointSet;

            if (StartBodyTracking(requestedJointSet))
                return true;

            if (requestedJointSet == OVRPlugin.BodyJointSet.FullBody &&
                StartBodyTracking(OVRPlugin.BodyJointSet.UpperBody))
            {
                _bodyTrackingFallbackAttempted = true;
                Debug.LogWarning("[Sender] Could not start FullBody body tracking; using UpperBody instead.");
                return true;
            }

            ClearBodyTrackingSnapshot($"failed to start {requestedJointSet}");
            LogBodyTrackingDiagnostic($"failed to start {requestedJointSet}");
            return false;
        }

        private bool StartBodyTracking(OVRPlugin.BodyJointSet jointSet)
        {
            try
            {
                if (!OVRPlugin.StartBodyTracking2(jointSet))
                {
                    ClearBodyTrackingSnapshot($"StartBodyTracking2({jointSet}) failed");
                    return false;
                }

                _activeBodyJointSet = jointSet;
                _bodyTrackingStartedBySender = true;
                _bodyTrackingFallbackAttempted = false;

                bool fidelityApplied = OVRPlugin.RequestBodyTrackingFidelity(_bodyTrackingFidelity);
                _lastBodyTrackingFidelityApplied = fidelityApplied;
                _lastBodyTrackingStatus = $"started {jointSet}";
                Debug.Log(
                    $"[Sender] Body tracking started jointSet={jointSet} " +
                    $"fidelity={_bodyTrackingFidelity} fidelityApplied={(fidelityApplied ? 1 : 0)}.");
                return true;
            }
            catch (Exception ex)
            {
                ClearBodyTrackingSnapshot($"StartBodyTracking2({jointSet}) exception");
                Debug.LogWarning($"[Sender] StartBodyTracking2({jointSet}) threw: {ex.Message}.");
                return false;
            }
        }

        private void StopBodyTrackingIfOwned()
        {
            if (!_bodyTrackingStartedBySender)
                return;

            try
            {
                OVRPlugin.StopBodyTracking();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Sender] StopBodyTracking threw: {ex.Message}.");
            }

            _bodyTrackingStartedBySender = false;
            _activeBodyJointSet = OVRPlugin.BodyJointSet.None;
            ClearBodyTrackingSnapshot("body tracking stopped");
        }

        private void LogBodyTrackingDiagnostic(string reason)
        {
            if (!string.IsNullOrEmpty(reason))
                _lastBodyTrackingStatus = reason;

            if (Time.unscaledTime < _nextBodyTrackingDiagnosticLogTime)
                return;

            _nextBodyTrackingDiagnosticLogTime =
                Time.unscaledTime + Mathf.Max(_bodyTrackingDiagnosticLogSeconds, 0.25f);

            Debug.LogWarning(
                $"[Sender] Body tracking unavailable: {reason}. " +
                $"activeJointSet={_activeBodyJointSet} requestedJointSet={_bodyJointSet} " +
                $"confidence={_cachedBodyState.Confidence:F2} calibration={_cachedBodyState.CalibrationStatus} " +
                $"fidelity={_cachedBodyState.Fidelity} joints={(_cachedBodyState.JointLocations?.Length ?? 0)} " +
                $"nativeXrApi={OVRPlugin.nativeXrApi} ovrpVersion={OVRPlugin.version}. " +
                "Hand/controller tracking can still work while body joints are inactive.");
        }

        private string ResolveBodyTrackingHudPhase()
        {
            if (_coordinator == null)
                return "No coordinator";
            if (!_coordinator.IsCalibrated)
                return "Waiting calibration";
            return _coordinator.IsRecording ? "Recording ON" : "Recording OFF";
        }

        private void UpdateBodyTrackingHud(bool forceRefresh = false)
        {
            if (!_showBodyTrackingHud)
            {
                if (_bodyTrackingHudRoot != null)
                    _bodyTrackingHudRoot.SetActive(false);
                return;
            }

            EnsureBodyTrackingHud();
            AttachBodyTrackingHudToCamera();

            if (_bodyTrackingHudRoot != null && !_bodyTrackingHudRoot.activeSelf)
                _bodyTrackingHudRoot.SetActive(true);

            if (!forceRefresh && Time.unscaledTime < _nextBodyTrackingHudRefreshTime)
                return;

            _nextBodyTrackingHudRefreshTime =
                Time.unscaledTime + Mathf.Max(_bodyTrackingHudRefreshIntervalSeconds, 0.03f);

            if (_bodyTrackingHudText != null)
                _bodyTrackingHudText.text = BuildBodyTrackingHudText();

            if (_bodyTrackingHudPanel != null)
                _bodyTrackingHudPanel.color = ResolveBodyTrackingHudColor();
        }

        private void EnsureBodyTrackingHud()
        {
            if (_bodyTrackingHudRoot != null)
                return;

            _bodyTrackingHudRoot = new GameObject("BodyTrackingStatusHud");

            Canvas canvas = _bodyTrackingHudRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 720;
            _bodyTrackingHudRoot.AddComponent<CanvasScaler>();

            RectTransform canvasRect = canvas.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(430f, 215f);
            canvasRect.localScale = Vector3.one * 0.001f;

            GameObject panelObject = new GameObject("Panel");
            panelObject.transform.SetParent(_bodyTrackingHudRoot.transform, false);
            _bodyTrackingHudPanel = panelObject.AddComponent<Image>();
            _bodyTrackingHudPanel.raycastTarget = false;

            RectTransform panelRect = panelObject.GetComponent<RectTransform>();
            panelRect.anchorMin = Vector2.zero;
            panelRect.anchorMax = Vector2.one;
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;

            GameObject textObject = new GameObject("Text");
            textObject.transform.SetParent(panelObject.transform, false);
            _bodyTrackingHudText = textObject.AddComponent<Text>();
            _bodyTrackingHudText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _bodyTrackingHudText.fontSize = 18;
            _bodyTrackingHudText.alignment = TextAnchor.UpperLeft;
            _bodyTrackingHudText.color = new Color(0.94f, 0.98f, 1f, 1f);
            _bodyTrackingHudText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _bodyTrackingHudText.verticalOverflow = VerticalWrapMode.Overflow;
            _bodyTrackingHudText.supportRichText = false;
            _bodyTrackingHudText.raycastTarget = false;

            RectTransform textRect = textObject.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(14f, 10f);
            textRect.offsetMax = new Vector2(-14f, -10f);
        }

        private void AttachBodyTrackingHudToCamera()
        {
            if (_bodyTrackingHudRoot == null || Camera.main == null)
                return;

            Transform hudTransform = _bodyTrackingHudRoot.transform;
            hudTransform.SetParent(Camera.main.transform, false);
            hudTransform.localPosition = new Vector3(
                _bodyTrackingHudHorizontalOffset,
                _bodyTrackingHudVerticalOffset,
                _bodyTrackingHudDistance);
            hudTransform.localRotation = Quaternion.identity;
        }

        private string BuildBodyTrackingHudText()
        {
            var builder = new StringBuilder(384);
            builder.AppendLine("Body Tracking");
            builder.Append("Mode: ").Append(_bodyTrackingHudPhase).AppendLine();
            builder.Append("State: ").Append(_lastBodyTrackingStatus).AppendLine();
            builder.Append("API: ").Append(OVRPlugin.nativeXrApi)
                .Append("  JointSet: ").Append(_activeBodyJointSet)
                .Append(" / req ").Append(_bodyJointSet).AppendLine();
            builder.Append("Conf: ").Append(_cachedBodyState.Confidence.ToString("F2"))
                .Append("  Cal: ").Append(_cachedBodyState.CalibrationStatus)
                .Append("  Fid: ").Append(_cachedBodyState.Fidelity)
                .Append(_lastBodyTrackingFidelityApplied ? " ok" : " ?").AppendLine();
            builder.Append("Hands L/R: ")
                .Append(BoolToInt(_lastLeftHandTracked)).Append('/')
                .Append(BoolToInt(_lastRightHandTracked))
                .Append("  Fingers L/R: ")
                .Append(BoolToInt(_lastLeftFingersTracked)).Append('/')
                .Append(BoolToInt(_lastRightFingersTracked)).AppendLine();
            builder.Append("Arms/Spine/Legs: ")
                .Append(BoolToInt(_lastArmsOk)).Append('/')
                .Append(BoolToInt(_lastSpineOk)).Append('/')
                .Append(BoolToInt(_lastLegsOk)).AppendLine();
            builder.Append("Arm LU RU LE RE LW RW: ")
                .Append(BoolToInt(_lastLeftShoulderOk)).Append(' ')
                .Append(BoolToInt(_lastRightShoulderOk)).Append(' ')
                .Append(BoolToInt(_lastLeftElbowOk)).Append(' ')
                .Append(BoolToInt(_lastRightElbowOk)).Append(' ')
                .Append(BoolToInt(_lastLeftWristOk)).Append(' ')
                .Append(BoolToInt(_lastRightWristOk)).AppendLine();
            builder.Append("Age: ").Append(FormatBodyTrackingAge()).Append("  Joints: ")
                .Append(_cachedBodyState.JointLocations?.Length ?? 0).AppendLine();

            if (_bodyTrackingHudPhase == "Recording OFF")
                builder.Append("Press A to start sending body joints.");
            else if (OVRPlugin.nativeXrApi != OVRPlugin.XrApi.OpenXR)
                builder.Append("Body tracking requires OpenXR.");
            else if (!_lastBodyStateActive && (_lastLeftHandTracked || _lastRightHandTracked))
                builder.Append("Hands can track while body joints are off.");
            else
                builder.Append("CSV should show ArmsTracked=1 when arms OK.");

            return builder.ToString();
        }

        private Color ResolveBodyTrackingHudColor()
        {
            if (!_enableBodyJointTracking)
                return new Color(0.12f, 0.12f, 0.14f, 0.78f);
            if (_bodyTrackingHudPhase != "Recording ON")
                return new Color(0.04f, 0.08f, 0.14f, 0.72f);
            if (_lastArmsOk)
                return new Color(0.03f, 0.18f, 0.12f, 0.78f);
            if (_lastBodyStateActive)
                return new Color(0.24f, 0.16f, 0.03f, 0.82f);
            return new Color(0.28f, 0.05f, 0.05f, 0.84f);
        }

        private string FormatBodyTrackingAge()
        {
            if (float.IsNegativeInfinity(_lastBodyTrackingSampleTime))
                return "none";

            return Mathf.Max(0f, Time.unscaledTime - _lastBodyTrackingSampleTime).ToString("F2") + "s";
        }

        private static bool TryReadBodyJointWorld(
            OVRPlugin.BodyState bodyState,
            OVRPlugin.BoneId joint,
            out Vector3 worldPos)
        {
            worldPos = Vector3.zero;

            int jointIndex = (int)joint;
            if (bodyState.JointLocations == null || jointIndex >= bodyState.JointLocations.Length)
                return false;

            OVRPlugin.BodyJointLocation location = bodyState.JointLocations[jointIndex];
            if (!location.PositionValid)
                return false;

            if (!TryGetTrackingToWorld(out Vector3 trackingToWorldPos, out Quaternion trackingToWorldRot))
                return false;

            // OVR body joint positions are in tracking space. Convert them to Unity
            // tracking coordinates, then into scene world coordinates using the
            // current HMD pose, matching the XR hand pose path.
            OVRPlugin.Vector3f ovrPos = location.Pose.Position;
            Vector3 trackingPos = new Vector3(ovrPos.x, ovrPos.y, -ovrPos.z);
            worldPos = trackingToWorldPos + trackingToWorldRot * trackingPos;
            return true;
        }

        private static bool TryBuildAnatomicalBodyWorldRotation(
            bool leftShoulderOk,
            Vector3 leftShoulderWorld,
            bool rightShoulderOk,
            Vector3 rightShoulderWorld,
            out Quaternion bodyWorldRotation)
        {
            bodyWorldRotation = Quaternion.identity;
            if (!leftShoulderOk || !rightShoulderOk)
                return false;

            Vector3 bodyRight = rightShoulderWorld - leftShoulderWorld;
            bodyRight.y = 0f;
            float shoulderWidth = bodyRight.magnitude;
            if (shoulderWidth < 0.12f || shoulderWidth > 0.85f)
                return false;

            bodyRight /= shoulderWidth;
            Vector3 bodyForward = Vector3.Cross(bodyRight, Vector3.up);
            if (bodyForward.sqrMagnitude <= 1e-8f)
                return false;

            bodyWorldRotation = Quaternion.LookRotation(bodyForward.normalized, Vector3.up);
            return true;
        }

        private static void RebaseHandPayloadToBodyFrame(
            MotionFramePayload payload,
            Vector3 headWorldPosition,
            Quaternion previousBodyWorldRotation,
            Quaternion bodyWorldRotation)
        {
            if (payload == null)
                return;

            if (payload.leftHandTracked)
                RebaseHandPayloadToBodyFrame(payload, true, headWorldPosition, previousBodyWorldRotation, bodyWorldRotation);

            if (payload.rightHandTracked)
                RebaseHandPayloadToBodyFrame(payload, false, headWorldPosition, previousBodyWorldRotation, bodyWorldRotation);
        }

        private static void RebaseHandPayloadToBodyFrame(
            MotionFramePayload payload,
            bool left,
            Vector3 headWorldPosition,
            Quaternion previousBodyWorldRotation,
            Quaternion bodyWorldRotation)
        {
            Vector3 previousLocalPosition = left ? payload.LeftHandPosition : payload.RightHandPosition;
            Quaternion previousLocalRotation = left ? payload.LeftHandRotation : payload.RightHandRotation;
            Vector3 worldPosition = headWorldPosition + previousBodyWorldRotation * previousLocalPosition;
            Quaternion worldRotation = previousBodyWorldRotation * previousLocalRotation;
            Vector3 bodyLocalPosition = ToBodyLocalOffset(worldPosition, headWorldPosition, bodyWorldRotation);
            Quaternion bodyLocalRotation = Quaternion.Inverse(bodyWorldRotation) * worldRotation;

            if (left)
            {
                payload.leftHandPosX = bodyLocalPosition.x;
                payload.leftHandPosY = bodyLocalPosition.y;
                payload.leftHandPosZ = bodyLocalPosition.z;
                payload.leftHandRotX = bodyLocalRotation.x;
                payload.leftHandRotY = bodyLocalRotation.y;
                payload.leftHandRotZ = bodyLocalRotation.z;
                payload.leftHandRotW = bodyLocalRotation.w;
            }
            else
            {
                payload.rightHandPosX = bodyLocalPosition.x;
                payload.rightHandPosY = bodyLocalPosition.y;
                payload.rightHandPosZ = bodyLocalPosition.z;
                payload.rightHandRotX = bodyLocalRotation.x;
                payload.rightHandRotY = bodyLocalRotation.y;
                payload.rightHandRotZ = bodyLocalRotation.z;
                payload.rightHandRotW = bodyLocalRotation.w;
            }
        }

        private static Vector3 ToBodyLocalOffset(
            Vector3 worldPosition,
            Vector3 headWorldPosition,
            Quaternion bodyWorldRotation)
        {
            return Quaternion.Inverse(bodyWorldRotation) * (worldPosition - headWorldPosition);
        }

        private static float GetPinchCurl(OVRPlugin.HandState state, OVRPlugin.HandFinger finger)
        {
            if (state.PinchStrength == null ||
                state.PinchStrength.Length != (int)OVRPlugin.HandFinger.Max)
            {
                return 0f;
            }

            return Mathf.Clamp01(state.PinchStrength[(int)finger]);
        }

        private static Vector3 ToVector3(OVRPlugin.Vector3f value)
        {
            return new Vector3(value.x, value.y, value.z);
        }

        private int GetHeadLookChairMarkerId()
        {
            return _activeChairMarkerId >= 0 ? _activeChairMarkerId : _chairMarkerId;
        }

        private bool TryGetChairSeatAnchorRelativePose(int markerId, out Pose relativePose)
        {
            relativePose = default;
            if (_coordinator == null ||
                !_coordinator.TryGetChairSeatAnchorWorldPose(markerId, out Pose worldPose))
            {
                return false;
            }

            Pose origin = _coordinator.CalibrationOriginPose;
            Quaternion invRot = Quaternion.Inverse(origin.rotation);
            relativePose = new Pose(
                invRot * (worldPose.position - origin.position),
                invRot * worldPose.rotation);
            return true;
        }

        private bool TryGetFloorWorldY(out float floorY)
        {
            floorY = 0f;
            if (_coordinator == null || !_coordinator.TryGetFloorReferenceWorldPose(out Pose floorPose))
                return false;

            floorY = floorPose.position.y;
            return true;
        }

        private void ResetSittingDetectionState()
        {
            _poseState = RemotePoseState.Standing;
            _interactionState = RemoteInteractionState.None;
            _chairNearHoldTime = 0f;
            _chairLowSpeedHoldTime = 0f;
            _chairLowHeightHoldTime = 0f;
            _sitEnterHoldTime = 0f;
            _sitExitHoldTime = 0f;
            _walkEnterHoldTime = 0f;
            _walkExitHoldTime = 0f;
            _turnEnterHoldTime = 0f;
            _turnExitHoldTime = 0f;
            _turnInPlaceActive = false;
            _activeChairMarkerId = -1;
            _standingBaselineHeadHeight = 0f;
            _hasStandingBaseline = false;
            _lastHeadLookBodyForwardWorld = Vector3.forward;
            _hasHeadLookBodyForwardWorld = false;
        }

        private void ResetTurnInPlaceState()
        {
            _turnEnterHoldTime = 0f;
            _turnExitHoldTime = 0f;
            _turnInPlaceActive = false;
        }

        private void OpenSittingDetectionLog()
        {
            if (!_writeSittingDetectionLog || _sittingLogWriter != null)
                return;

            try
            {
                string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string deviceName = SystemInfo.deviceName.Replace(' ', '_');
                string suffix = Guid.NewGuid().ToString("N").Substring(0, 6);
                _sittingLogPath = Path.Combine(Application.persistentDataPath, $"SittingDetection_{timestamp}_{deviceName}_{suffix}.csv");
                _sittingLogWriter = new StreamWriter(_sittingLogPath, false);
                _sittingLogWriter.WriteLine(
                    "TimestampMs,TopTargetMarkerId,TopProb,SemanticTargetMarkerId,RemotePoseState,RemoteInteractionState,InteractionConfidence," +
                    "HasSeatAnchor,HasFloor,ChairTarget,NearChair,LowSpeed,LowHeight,SitCandidate," +
                    "HeadHeight,StandingBaseline,HeadDrop,HorizontalSpeed,AngularSpeed,CenterDist,ForwardDist,SideDist," +
                    "NearHold,LowSpeedHold,LowHeightHold,SitEnterHold,SitExitHold,WalkEnterHold,WalkExitHold," +
                    "NearReady,SpeedReady,HeightReady,TurnInPlaceSuppressed,BaselineFrozen,BaselineUpdateAllowed");
                _sittingLogWriter.Flush();
                Debug.Log($"[Sender] Sitting detection CSV logging to: {_sittingLogPath}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Sender] Failed to open sitting detection CSV: {ex.Message}");
                _sittingLogWriter = null;
            }
        }

        private void CloseSittingDetectionLog()
        {
            if (_sittingLogWriter == null)
                return;

            try
            {
                _sittingLogWriter.Flush();
                _sittingLogWriter.Dispose();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Sender] Failed to close sitting detection CSV cleanly: {ex.Message}");
            }
            finally
            {
                _sittingLogWriter = null;
                _sittingLogLinesSinceFlush = 0;
            }
        }

        private void WriteSittingDetectionLog(
            MotionFramePayload payload,
            bool hasSeatAnchor,
            bool hasFloor,
            bool chairTarget,
            bool nearChair,
            bool lowSpeed,
            bool lowHeight,
            float headHeight,
            float standingBaseline,
            float headDrop,
            float horizontalSpeed,
            float angularSpeed,
            float centerDist,
            float forwardDist,
            float sideDist,
            float topProb,
            bool nearReady,
            bool speedReady,
            bool heightReady,
            bool sitCandidate,
            bool turnInPlaceSuppressed,
            bool baselineFrozen,
            bool baselineUpdateAllowed)
        {
            if (_sittingLogWriter == null || payload == null)
                return;

            try
            {
                _sittingLogWriter.WriteLine(string.Join(",",
                    payload.timestampMs,
                    payload.topTargetMarkerId,
                    FormatFloat(topProb),
                    payload.semanticTargetMarkerId,
                    payload.remotePoseState,
                    payload.remoteInteractionState,
                    FormatFloat(payload.interactionConfidence),
                    BoolToInt(hasSeatAnchor),
                    BoolToInt(hasFloor),
                    BoolToInt(chairTarget),
                    BoolToInt(nearChair),
                    BoolToInt(lowSpeed),
                    BoolToInt(lowHeight),
                    BoolToInt(sitCandidate),
                    FormatFloat(headHeight),
                    FormatFloat(standingBaseline),
                    FormatFloat(headDrop),
                    FormatFloat(horizontalSpeed),
                    FormatFloat(angularSpeed),
                    FormatFloat(centerDist),
                    FormatFloat(forwardDist),
                    FormatFloat(sideDist),
                    FormatFloat(_chairNearHoldTime),
                    FormatFloat(_chairLowSpeedHoldTime),
                    FormatFloat(_chairLowHeightHoldTime),
                    FormatFloat(_sitEnterHoldTime),
                    FormatFloat(_sitExitHoldTime),
                    FormatFloat(_walkEnterHoldTime),
                    FormatFloat(_walkExitHoldTime),
                    BoolToInt(nearReady),
                    BoolToInt(speedReady),
                    BoolToInt(heightReady),
                    BoolToInt(turnInPlaceSuppressed),
                    BoolToInt(baselineFrozen),
                    BoolToInt(baselineUpdateAllowed)));

                _sittingLogLinesSinceFlush++;
                if (_sittingLogLinesSinceFlush >= SittingLogFlushInterval)
                {
                    _sittingLogWriter.Flush();
                    _sittingLogLinesSinceFlush = 0;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Sender] Failed to write sitting detection CSV row: {ex.Message}");
            }
        }

        private static float ComputeInteractionConfidence(bool nearReady, bool speedReady, bool heightReady)
        {
            float score = 0f;
            if (nearReady) score += 0.40f;
            if (speedReady) score += 0.25f;
            if (heightReady) score += 0.35f;
            return score;
        }

        private static float GetTopTargetProbability(IntentPredictionResult intent)
        {
            if (intent?.TargetProbs == null || intent.TargetProbs.Length == 0)
                return 0f;

            int topIdx = intent.TopTargetIndex();
            if (topIdx < 0 || topIdx >= intent.TargetProbs.Length)
                return 0f;

            return Mathf.Clamp01(intent.TargetProbs[topIdx]);
        }

        private static float UpdateHoldTime(float current, bool condition, float dt)
        {
            return condition ? current + dt : 0f;
        }

        private static float AlphaFromTau(float dt, float tauSeconds)
        {
            return 1f - Mathf.Exp(-dt / Mathf.Max(tauSeconds, 1e-6f));
        }

        private static float HorizontalNorm(Vector3 value)
        {
            value.y = 0f;
            return value.magnitude;
        }

        private static Vector3 ProjectHorizontal(Vector3 value)
        {
            value.y = 0f;
            return value;
        }

        private static string FormatFloat(float value)
        {
            if (float.IsInfinity(value) || float.IsNaN(value))
                return string.Empty;
            return value.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static int BoolToInt(bool value) => value ? 1 : 0;

        // ── Helpers ────────────────────────────────────────────────────────────

        public void Configure(ChArUcoTrackingAppCoordinator coordinator, IntentPredictionManager intentManager = null)
        {
            _coordinator   = coordinator;
            _intentManager = intentManager != null ? intentManager : coordinator?.IntentPredictionManagerRef;
        }

        private void HandleRemotePlayerJoined(Fusion.PlayerRef player)
        {
            if (!_recordingSessionActive || !_roomInitSent)
                return;

            SyncDataBridge.Instance?.ResendLatestRoomInitTo(player);
        }

        private void TryAutoWireSources(bool forceLog = false)
        {
            float now = Time.unscaledTime;
            if (!forceLog && now - _lastAutoWireAttemptTime < 2f)
                return;

            _lastAutoWireAttemptTime = now;

            if (_coordinator == null)
                _coordinator = FindFirstObjectByType<ChArUcoTrackingAppCoordinator>();

            if (_intentManager == null && _coordinator != null)
                _intentManager = _coordinator.IntentPredictionManagerRef;

            if (_leftHandPoseSource == null)
                _leftHandPoseSource = FindFirstExistingTransform(
                    "LeftHandAnchor",
                    "LeftHandAnchorDetached",
                    "LeftHandOnControllerAnchor",
                    "HandLeft PointerPose",
                    "LeftControllerInHandAnchor");

            if (_rightHandPoseSource == null)
                _rightHandPoseSource = FindFirstExistingTransform(
                    "RightHandAnchor",
                    "RightHandAnchorDetached",
                    "RightHandOnControllerAnchor",
                    "HandRight PointerPose",
                    "RightControllerInHandAnchor");

            if (forceLog || _coordinator == null)
                Debug.Log(_coordinator != null
                    ? "[Sender] Auto-wired coordinator."
                    : "[Sender] Waiting for ChArUcoTrackingAppCoordinator to appear.");
        }

        private static Transform FindFirstExistingTransform(params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                GameObject obj = GameObject.Find(names[i]);
                if (obj != null)
                    return obj.transform;
            }

            return null;
        }

        private void PushLatestMotionFrameToRelay()
        {
            if (_latestMotionFrame == null)
                return;

            if (_localMotionRelay == null || !_localMotionRelay.HasLocalStateAuthority)
                FusionMotionFrameRelay.TryGetLocalAuthority(out _localMotionRelay);

            if (_localMotionRelay == null)
                return;

            _localMotionRelay.SetLatestLocalPayload(_latestMotionFrame);
        }

        private static long GetTimestampMs() =>
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
}
#endif

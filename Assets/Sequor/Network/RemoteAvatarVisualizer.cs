#if SEQUOR_SDK
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Fusion;
using TryAR.MarkerTracking;
using UnityEngine;

namespace TryAR.Network
{
    /// <summary>
    /// Reconstructs a remote avatar in the local room using low-rate intent packets.
    /// The motion logic mirrors the Python visualizer's low-rate receiver:
    /// smooth received intent, hold through packet gaps, commit to stable goals,
    /// then drive a local avatar through the local target layout.
    /// </summary>
    public sealed class RemoteAvatarVisualizer : MonoBehaviour
    {
        [Header("Avatar")]
        [SerializeField] private GameObject _avatarPrefab;
        [SerializeField] private Vector3 _avatarPrefabLocalPosition = Vector3.zero;
        [SerializeField] private Vector3 _avatarPrefabLocalEulerAngles = Vector3.zero;
        [SerializeField] private Vector3 _avatarPrefabLocalScale = Vector3.one;
        [SerializeField] private string _poseStateAnimatorParameter = "PoseState";
        [SerializeField] private float _avatarCubeSize = 0.16f;
        [SerializeField] private Color _avatarColor = new Color(0.22f, 0.75f, 1.0f, 1.0f);
        [SerializeField] private float _avatarVisualHeightOffset = 0.0f;
        [SerializeField] private float _avatarTopMarkerScale = 0.08f;

        [Header("Hand IK Retargeting")]
        [SerializeField] private bool _disableHandIkWhenWalking = true;
        [SerializeField] private Vector3 _headToLeftShoulderBodyLocal = new Vector3(-0.19f, -0.24f, -0.06f);
        [SerializeField] private Vector3 _headToRightShoulderBodyLocal = new Vector3(0.19f, -0.24f, -0.06f);

        [Header("Floor Marker")]
        [SerializeField] private int _floorMarkerId = 5;

        [Header("Target Geometry")]
        [SerializeField] private float _targetObjectRadius = 0.28f;
        [SerializeField] private float _remoteAvatarRadius = 0.0f;
        [SerializeField] private float _remoteTargetClearance = 0.0f;

        [Header("Low-Rate Receiver")]
        [SerializeField] private float _staleGraceSeconds = 0.25f;
        [SerializeField] private float _staleDecaySeconds = 0.45f;
        [SerializeField] private float _receiverSmoothingSeconds = 0.16f;
        [SerializeField] private float _gateSmoothingSeconds = 0.18f;
        [SerializeField] private float _commitmentTimeSeconds = 1.5f;
        [SerializeField] private float _decommitmentTimeSeconds = 0.5f;
        [SerializeField] private float _commitmentProbabilityThreshold = 0.45f;

        [Header("Motion")]
        [SerializeField] private float _navSpeedReference = 0.65f;
        [SerializeField] private float _velocityResponseTau = 0.14f;
        [SerializeField] private float _maxAcceleration = 2.4f;
        [SerializeField] private float _maxAvatarHorizontalSpeed = 2.2f;
        [SerializeField] private float _stopDeadband = 0.03f;
        [SerializeField] private float _remoteIdleSpeedThreshold = 0.06f;
        [SerializeField] private float _remoteIdleProbThreshold = 0.75f;
        [SerializeField] private float _remoteIdleDirectednessThreshold = 0.08f;
        [SerializeField] private float _remoteIdleHoldSeconds = 0.25f;
        [SerializeField] private float _rootFacingMinSpeed = 0.08f;
        [SerializeField] private float _turningRootRotationSmoothSeconds = 0.16f;
        [SerializeField] private float _turningMaxBodyYawDeltaPerPacket = 35f;
        [SerializeField] private float _walkAnimDesignSpeed = 1.35f;
        [SerializeField] private float _animatorSpeedSmoothSeconds = 0.18f;

        [Header("Navigation")]
        [SerializeField] private float _roadmapClearance = 0.20f;
        [SerializeField] private float _roadmapOrbitPadding = 0.35f;
        [SerializeField] private float _waypointReachRadius = 0.30f;

        [Header("Semantic Interaction")]
        [SerializeField] private bool _enableSemanticSittingRetarget = true;
        [SerializeField] private float _seatAnchorPositionSmoothSeconds = 0.18f;
        [SerializeField] private float _seatAnchorRotationSmoothSeconds = 0.18f;
        [SerializeField] private float _semanticApproachMaxSpeed = 0.85f;
        [SerializeField] private float _semanticSitHorizontalTolerance = 0.12f;
        [SerializeField] private float _semanticSeatTurnDistance = 0.35f;
        [SerializeField] private float _semanticSitPauseSeconds = 0.35f;
        [SerializeField] private float _sittingVerticalSmoothSeconds = 0.35f;
        [SerializeField] private bool _enableSemanticObjectRetarget = true;
        [SerializeField] private float _semanticObjectMaxUserSpeed = 0.20f;
        [SerializeField] private float _semanticObjectMaxDistance = 0.60f;
        [SerializeField] private float _semanticObjectFacingAngleDegrees = 50f;
        [SerializeField] private float _semanticObjectMinStandOff = 0.28f;
        [SerializeField] private float _semanticObjectMaxStandOff = 0.90f;
        [SerializeField] private float _semanticObjectApproachMaxSpeed = 0.85f;
        [SerializeField] private float _semanticObjectHorizontalTolerance = 0.10f;

        private struct Edge
        {
            public int To;
            public float Cost;
        }

        private struct RectObstacle2D
        {
            public Vector2 Center;
            public Vector2 LengthAxis;
            public Vector2 WidthAxis;
            public float HalfLength;
            public float HalfWidth;
        }

        private ChArUcoTrackingAppCoordinator _coordinator;
        private bool _subscribed;
        private float _lastLayoutRefreshTime = float.NegativeInfinity;

        private readonly Dictionary<int, Transform> _localTargetsById = new Dictionary<int, Transform>();
        private readonly Dictionary<int, Vector3> _senderTargetsById = new Dictionary<int, Vector3>();
        private readonly Dictionary<int, Quaternion> _senderTargetRotationsById = new Dictionary<int, Quaternion>();
        private readonly List<int> _sourceTargetIdsOrdered = new List<int>();
        private readonly List<int> _activeTargetIds = new List<int>();

        private readonly List<Vector2> _roadmapNodes = new List<Vector2>();
        private readonly Dictionary<int, List<Edge>> _roadmapAdjacency = new Dictionary<int, List<Edge>>();
        private readonly List<Vector2> _navPath = new List<Vector2>();
        private int _navPathGoalId = -1;

        private MotionFramePayload _lastMotion;
        private RoomInitPayload _lastRoom;

        private float[] _neutralProbs = Array.Empty<float>();
        private float[] _recvTargetProbs = Array.Empty<float>();
        private float[] _recvProbs = Array.Empty<float>();

        private float _recvTargetIdleProb = 1f;
        private float _recvIdleProb = 1f;
        private float _recvTargetConfidence;
        private float _recvConfidence;
        private float _recvTargetDirectedness;
        private float _recvDirectedness;
        private float _recvTargetEntropy = 1f;
        private float _recvEntropy = 1f;

        private Vector3 _recvTargetLocalVelocity = Vector3.zero;
        private Vector3 _recvLocalVelocity = Vector3.zero;
        private Vector3 _recvTargetSourceHeadPos = Vector3.zero;
        private Vector3 _recvSourceHeadPos = Vector3.zero;
        private Vector3 _recvTargetSourceHeadVelocity = Vector3.zero;
        private Vector3 _recvSourceHeadVelocity = Vector3.zero;
        private Quaternion _recvTargetSourceHeadRotation = Quaternion.identity;
        private Quaternion _recvSourceHeadRotation = Quaternion.identity;

        private bool _recvTargetWalkGateOpen;
        private bool _recvWalkGateOpen;
        private float _recvGateBlend;

        private float _lastPacketArrivalTime = float.NegativeInfinity;
        private bool _receiverStateInitialized;
        private bool _hasReceivedMotion;

        private int _committedTargetId = -1;
        private int _commitCandidateId = -1;
        private float _commitSupportTime;
        private float _decommitSupportTime;
        private float _remoteIdleSupportTime;

        private float _spatialScaleEma = 1f;
        private float _timeMatchedSpeedEma = 0.65f;

        private Vector3 _senderRoomCenter = Vector3.zero;
        private float _senderRoomScale = 1f;
        private Vector3 _localRoomCenter = Vector3.zero;
        private float _localRoomScale = 1f;
        private float _localTargetMeanY;
        private bool _senderRoomReady;
        private bool _localRoomReady;
        private PlayerRef _lastMotionSender;

        private GameObject _avatarObject;
        private GameObject _avatarTopMarker;
        private Animator _avatarAnimator;
        private RemoteAvatarHumanoidLookAtIK _headLookIk;
        private int _poseStateAnimatorParameterHash;
        private Material _avatarMaterial;
        private Vector3 _avatarPosition = Vector3.zero;
        private Vector3 _avatarVelocity = Vector3.zero;
        private Quaternion _avatarRotation = Quaternion.identity;
        private Quaternion _turningTargetRotation = Quaternion.identity;
        private float _lastRemoteBodyFacingYawDeg;
        private bool _hasRemoteBodyFacingYaw;
        private bool _avatarInitialized;
        private float _localFloorHeight;
        private bool _hasLocalFloorHeight;
        private int _remoteSemanticTargetMarkerId = -1;
        private RemotePoseState _remotePoseState = RemotePoseState.Standing;
        private RemoteInteractionState _remoteInteractionState = RemoteInteractionState.None;
        private float _remoteInteractionConfidence;
        private bool _wasSemanticSitting;
        private bool _semanticReturnToFloorActive;
        private float _semanticSeatReadyHoldTime;
        private bool _hasPoseStateOverride;
        private RemotePoseState _visualPoseState = RemotePoseState.Standing;
        private bool _headLookIkActive;
        private bool _leftHandIkActive;
        private bool _rightHandIkActive;
        private string _status = "booting";
        private StreamWriter _debugCsvWriter;
        private string _debugCsvPath;
        private int _debugCsvLinesSinceFlush;
        private const int DebugCsvFlushInterval = 30;

        public bool IsAvatarInitialized => _avatarInitialized;
        public Transform AvatarRootTransform => _avatarObject != null ? _avatarObject.transform : null;
        public string Status => _status;
        public int ActiveTargetCount => _activeTargetIds.Count;
        public Vector3 AvatarPosition => _avatarPosition;
        public string DebugCsvPath => _debugCsvPath;

        private bool _debugCsvActive;

        private void OnEnable()
        {
            InvokeRepeating(nameof(TrySubscribe), 0f, 0.5f);
        }

        private void OnDisable()
        {
            CancelInvoke(nameof(TrySubscribe));
            Unsubscribe();
            CloseDebugCsv();
            _debugCsvActive = false;
        }

        private void Update()
        {
            TryRefreshLocalLayout();
            EnsureAvatarObject();
            UpdateStatus();
            UpdateDebugCsvRecordingGate();

            if (!_receiverStateInitialized || !_avatarInitialized || _activeTargetIds.Count == 0)
            {
                if (_hasReceivedMotion)
                    LogAvatarStateRow();
                return;
            }

            float dt = Mathf.Max(Time.deltaTime, 1e-6f);
            _hasPoseStateOverride = false;
            UpdateReceiverState(dt);
            HandleSemanticSittingTransition();

            UpdateCommitment(dt);
            if (!TryApplySemanticInteraction(dt))
            {
                bool interacting = TryApplySemanticObjectInteraction(dt);
                TrySmoothSemanticRelease(dt);
                if (!interacting && !TryHoldRemoteIdle(dt))
                    StepAvatar(dt);
            }

            UpdateAvatarTransform();
            UpdateHeadLookIK();
            UpdateAvatarAnimation();
            LogAvatarStateRow();
        }

        private void TrySubscribe()
        {
            if (_subscribed)
                return;

            SyncDataBridge bridge = SyncDataBridge.Instance;
            if (bridge == null)
                return;

            bridge.OnMotionFrameReceived += HandleMotionFrame;
            bridge.OnRoomInitReceived += HandleRoomInit;
            _subscribed = true;
            CancelInvoke(nameof(TrySubscribe));
            Debug.Log("[RemoteAvatar] Subscribed to SyncDataBridge.");
        }

        private void Unsubscribe()
        {
            if (!_subscribed)
                return;

            SyncDataBridge bridge = SyncDataBridge.Instance;
            if (bridge != null)
            {
                bridge.OnMotionFrameReceived -= HandleMotionFrame;
                bridge.OnRoomInitReceived -= HandleRoomInit;
            }

            _subscribed = false;
        }

        private void HandleRoomInit(RoomInitPayload payload, PlayerRef sender)
        {
            _lastRoom = payload;
            _senderTargetsById.Clear();
            _senderTargetRotationsById.Clear();
            _sourceTargetIdsOrdered.Clear();

            if (payload?.markers == null)
                return;

            for (int i = 0; i < payload.markers.Length; i++)
            {
                MarkerData marker = payload.markers[i];
                if (marker == null)
                    continue;

                Vector3 pos = new Vector3(marker.posX, marker.posY, marker.posZ);
                _senderTargetsById[marker.markerId] = pos;
                _senderTargetRotationsById[marker.markerId] = new Quaternion(marker.rotX, marker.rotY, marker.rotZ, marker.rotW);
                _sourceTargetIdsOrdered.Add(marker.markerId);
            }

            _senderRoomReady = TryComputeRoomMetrics(_senderTargetsById, out _senderRoomCenter, out _senderRoomScale, out _);
            RebuildActiveTargetSet();
            TryInitializeAvatar();
            LogRoomInitRow(payload, sender);

            Debug.Log($"[RemoteAvatar] RoomInit received from {sender} with {_senderTargetsById.Count} markers.");
        }

        private void HandleMotionFrame(MotionFramePayload payload, PlayerRef sender)
        {
            _lastMotion = payload;
            _lastMotionSender = sender;
            _hasReceivedMotion = true;
            _lastPacketArrivalTime = Time.unscaledTime;
            LogMotionFrameRow(payload, sender);

            UpdateSourceTargetOrderFromMotion(payload);
            RebuildActiveTargetSet();
            if (_activeTargetIds.Count == 0)
                return;

            EnsureReceiverBuffers(_activeTargetIds.Count);

            float[] incomingProbs = BuildIncomingProbabilities(payload);
            CopyArray(incomingProbs, _recvTargetProbs);

            _recvTargetIdleProb = Mathf.Clamp01(payload.idleProb);
            _recvTargetConfidence = Mathf.Clamp01(payload.confidence);
            _recvTargetDirectedness = Mathf.Clamp01(payload.directedness);
            _recvTargetEntropy = Mathf.Clamp01(payload.targetEntropy);
            _recvTargetLocalVelocity = HorizontalOnly(payload.Velocity);
            _recvTargetSourceHeadPos = payload.HeadPosition;
            _recvTargetSourceHeadVelocity = HorizontalOnly(payload.Velocity);
            _recvTargetSourceHeadRotation = payload.HeadRotation;
            _recvTargetWalkGateOpen = payload.walkGateOpen;
            _remoteSemanticTargetMarkerId = payload.semanticTargetMarkerId;
            _remotePoseState = (RemotePoseState)payload.remotePoseState;
            _remoteInteractionState = (RemoteInteractionState)payload.remoteInteractionState;
            _remoteInteractionConfidence = Mathf.Clamp01(payload.interactionConfidence);
            UpdateTurningRootTarget(payload);

            if (!_receiverStateInitialized)
            {
                CopyArray(_recvTargetProbs, _recvProbs);
                _recvIdleProb = _recvTargetIdleProb;
                _recvConfidence = _recvTargetConfidence;
                _recvDirectedness = _recvTargetDirectedness;
                _recvEntropy = _recvTargetEntropy;
                _recvLocalVelocity = _recvTargetLocalVelocity;
                _recvSourceHeadPos = _recvTargetSourceHeadPos;
                _recvSourceHeadVelocity = _recvTargetSourceHeadVelocity;
                _recvSourceHeadRotation = _recvTargetSourceHeadRotation;
                _recvWalkGateOpen = _recvTargetWalkGateOpen;
                _recvGateBlend = _recvWalkGateOpen ? 1f : 0f;
                _receiverStateInitialized = true;
            }

            TryInitializeAvatar();
        }

        private void UpdateTurningRootTarget(MotionFramePayload payload)
        {
            if (payload == null)
                return;

            float bodyYawDeg = payload.bodyFacingYawDeg;
            if (!_hasRemoteBodyFacingYaw)
            {
                _lastRemoteBodyFacingYawDeg = bodyYawDeg;
                _hasRemoteBodyFacingYaw = true;
                _turningTargetRotation = _avatarRotation;
                return;
            }

            float yawDelta = Mathf.DeltaAngle(_lastRemoteBodyFacingYawDeg, bodyYawDeg);
            _lastRemoteBodyFacingYawDeg = bodyYawDeg;

            bool remoteTurning =
                (RemotePoseState)payload.remotePoseState == RemotePoseState.Turning &&
                payload.turnInPlaceConfidence > 0.05f;

            bool remoteWalking =
                (RemotePoseState)payload.remotePoseState == RemotePoseState.Walking;

            // Always accumulate body yaw deltas so standing turns are tracked.
            // Walking resets the accumulator because root yaw follows velocity instead.
            if (remoteWalking)
            {
                _turningTargetRotation = _avatarRotation;
                return;
            }

            float maxDelta = remoteTurning
                ? Mathf.Max(_turningMaxBodyYawDeltaPerPacket, 1f)
                : Mathf.Max(_turningMaxBodyYawDeltaPerPacket * 0.4f, 1f);
            yawDelta = Mathf.Clamp(yawDelta, -maxDelta, maxDelta);

            if (Mathf.Abs(yawDelta) > 0.01f)
                _turningTargetRotation = Quaternion.AngleAxis(yawDelta, Vector3.up) * _turningTargetRotation;
        }

        private void TryRefreshLocalLayout()
        {
            float now = Time.unscaledTime;
            if (now - _lastLayoutRefreshTime < 0.5f)
                return;

            _lastLayoutRefreshTime = now;

            if (_coordinator == null)
                _coordinator = FindFirstObjectByType<ChArUcoTrackingAppCoordinator>();

            if (_coordinator == null || !_coordinator.IsCalibrated || !_coordinator.HasInspectionTargets)
                return;

            IReadOnlyList<int> markerIds = _coordinator.IntentTargetMarkerIds;
            IReadOnlyList<Transform> transforms = _coordinator.IntentTargetTransforms;
            if (markerIds == null || transforms == null || markerIds.Count == 0 || markerIds.Count != transforms.Count)
                return;

            _localTargetsById.Clear();
            for (int i = 0; i < markerIds.Count; i++)
            {
                if (transforms[i] != null)
                    _localTargetsById[markerIds[i]] = transforms[i];
            }

            _localRoomReady = TryComputeRoomMetrics(_localTargetsById, out _localRoomCenter, out _localRoomScale, out _localTargetMeanY);
            if (_localRoomReady)
            {
                float roomScaleRatio = Mathf.Clamp(_localRoomScale / Mathf.Max(_senderRoomScale, 1e-6f), 0.25f, 4f);
                _spatialScaleEma = roomScaleRatio;
                _timeMatchedSpeedEma = _navSpeedReference * roomScaleRatio;
            }

            if (_coordinator.TryGetFloorReferenceWorldPose(out Pose floorPose) &&
                _coordinator.FloorReferenceMarkerId == _floorMarkerId)
            {
                _localFloorHeight = floorPose.position.y;
                _hasLocalFloorHeight = true;
            }
            else
            {
                _hasLocalFloorHeight = false;
            }

            RebuildActiveTargetSet();
            BuildNavigationRoadmap();
            TryInitializeAvatar();
        }

        private void RebuildActiveTargetSet()
        {
            List<int> nextIds = new List<int>();
            for (int i = 0; i < _sourceTargetIdsOrdered.Count; i++)
            {
                int markerId = _sourceTargetIdsOrdered[i];
                if (markerId != _floorMarkerId &&
                    _senderTargetsById.ContainsKey(markerId) &&
                    _localTargetsById.ContainsKey(markerId))
                {
                    nextIds.Add(markerId);
                }
            }

            bool changed = nextIds.Count != _activeTargetIds.Count;
            if (!changed)
            {
                for (int i = 0; i < nextIds.Count; i++)
                {
                    if (nextIds[i] != _activeTargetIds[i])
                    {
                        changed = true;
                        break;
                    }
                }
            }

            if (!changed)
                return;

            _activeTargetIds.Clear();
            _activeTargetIds.AddRange(nextIds);

            EnsureReceiverBuffers(_activeTargetIds.Count);
            ResetCommitment();
            _navPath.Clear();
            _navPathGoalId = -1;
        }

        private void EnsureReceiverBuffers(int count)
        {
            if (count <= 0)
            {
                _neutralProbs = Array.Empty<float>();
                _recvTargetProbs = Array.Empty<float>();
                _recvProbs = Array.Empty<float>();
                return;
            }

            if (_neutralProbs.Length == count && _recvTargetProbs.Length == count && _recvProbs.Length == count)
                return;

            _neutralProbs = new float[count];
            _recvTargetProbs = new float[count];
            _recvProbs = new float[count];

            float uniform = 1f / count;
            for (int i = 0; i < count; i++)
            {
                _neutralProbs[i] = uniform;
                _recvTargetProbs[i] = uniform;
                _recvProbs[i] = uniform;
            }
        }

        private void ResetCommitment()
        {
            _committedTargetId = -1;
            _commitCandidateId = -1;
            _commitSupportTime = 0f;
            _decommitSupportTime = 0f;
        }

        private void UpdateSourceTargetOrderFromMotion(MotionFramePayload payload)
        {
            if (payload?.targetMarkerIds == null || payload.targetMarkerIds.Length == 0)
                return;

            _sourceTargetIdsOrdered.Clear();
            for (int i = 0; i < payload.targetMarkerIds.Length; i++)
                _sourceTargetIdsOrdered.Add(payload.targetMarkerIds[i]);
        }

        private float[] BuildIncomingProbabilities(MotionFramePayload payload)
        {
            if (_activeTargetIds.Count == 0)
                return Array.Empty<float>();

            float[] probs = new float[_activeTargetIds.Count];
            float[] sourceProbs = payload.targetProbs;
            if (sourceProbs == null || sourceProbs.Length == 0)
            {
                CopyArray(_neutralProbs, probs);
                return probs;
            }

            List<int> packetOrder = new List<int>();
            if (payload.targetMarkerIds != null && payload.targetMarkerIds.Length == sourceProbs.Length)
            {
                for (int i = 0; i < payload.targetMarkerIds.Length; i++)
                    packetOrder.Add(payload.targetMarkerIds[i]);
            }
            else if (_sourceTargetIdsOrdered.Count == sourceProbs.Length)
            {
                packetOrder.AddRange(_sourceTargetIdsOrdered);
            }

            if (packetOrder.Count != sourceProbs.Length)
            {
                CopyArray(_neutralProbs, probs);
                return probs;
            }

            for (int i = 0; i < _activeTargetIds.Count; i++)
            {
                int markerId = _activeTargetIds[i];
                float value = 0f;
                for (int j = 0; j < packetOrder.Count; j++)
                {
                    if (packetOrder[j] == markerId)
                    {
                        value = sourceProbs[j];
                        break;
                    }
                }
                probs[i] = value;
            }

            NormalizeProbArray(probs);
            return probs;
        }

        private bool IsRemoteSeatInteractionActive()
        {
            return _remoteInteractionState == RemoteInteractionState.SitCandidate ||
                   (_remotePoseState == RemotePoseState.Sitting &&
                    _remoteInteractionState == RemoteInteractionState.Sitting);
        }

        private void TryInitializeAvatar()
        {
            if (_avatarInitialized || !_localRoomReady || !_senderRoomReady || !_hasReceivedMotion)
                return;

            _avatarPosition = MapStartPosition(_recvTargetSourceHeadPos);
            if (!TryGetFloorMarkerHeight(out float floorHeight))
                return;

            _avatarPosition.y = floorHeight;
            _avatarVelocity = Vector3.zero;
            _avatarRotation = Quaternion.identity;
            _turningTargetRotation = _avatarRotation;
            _avatarInitialized = true;
            UpdateAvatarTransform();
            _status = "initialized";

            Debug.Log("[RemoteAvatar] Initialized remote avatar in local room.");
        }

        private void EnsureAvatarObject()
        {
            if (_avatarObject != null)
                return;

            if (_avatarPrefab != null)
            {
                _avatarObject = new GameObject("RemoteAvatarRoot");

                GameObject avatarVisual = Instantiate(_avatarPrefab, _avatarObject.transform);
                avatarVisual.name = $"{_avatarPrefab.name}_Remote";
                avatarVisual.transform.localPosition = _avatarPrefabLocalPosition;
                avatarVisual.transform.localEulerAngles = _avatarPrefabLocalEulerAngles;
                avatarVisual.transform.localScale = _avatarPrefabLocalScale;

                RemoveCollidersInChildren(avatarVisual);
                CacheAvatarAnimator();
                return;
            }

            if (transform.childCount > 0)
            {
                _avatarObject = transform.GetChild(0).gameObject;
                _avatarObject.SetActive(_avatarInitialized);
                RemoveCollidersInChildren(_avatarObject);
                CacheAvatarAnimator();
                return;
            }

            _avatarObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _avatarObject.name = "RemoteAvatarCube";
            _avatarObject.transform.localScale = Vector3.one * _avatarCubeSize;

            Collider collider = _avatarObject.GetComponent<Collider>();
            if (collider != null)
                Destroy(collider);

            Renderer renderer = _avatarObject.GetComponent<Renderer>();
            if (renderer != null)
            {
                _avatarMaterial = CreateAvatarMaterial();
                renderer.sharedMaterial = _avatarMaterial;
            }

            _avatarTopMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _avatarTopMarker.name = "RemoteAvatarTopMarker";
            _avatarTopMarker.transform.SetParent(_avatarObject.transform, false);
            _avatarTopMarker.transform.localPosition = new Vector3(0f, _avatarCubeSize * 0.75f, 0f);
            _avatarTopMarker.transform.localScale = Vector3.one * _avatarTopMarkerScale;

            Collider topCollider = _avatarTopMarker.GetComponent<Collider>();
            if (topCollider != null)
                Destroy(topCollider);

            Renderer topRenderer = _avatarTopMarker.GetComponent<Renderer>();
            if (topRenderer != null)
            {
                Material topMaterial = CreateAvatarMaterial();
                Color topColor = Color.Lerp(_avatarColor, Color.white, 0.45f);
                ApplyAvatarColor(topMaterial, topColor);
                topRenderer.sharedMaterial = topMaterial;
            }

            CacheAvatarAnimator();
        }

        private void CacheAvatarAnimator()
        {
            _avatarAnimator = _avatarObject != null
                ? _avatarObject.GetComponentInChildren<Animator>(true)
                : null;
            _headLookIk = _avatarAnimator != null
                ? _avatarAnimator.GetComponent<RemoteAvatarHumanoidLookAtIK>()
                : null;
            if (_headLookIk == null &&
                _avatarAnimator != null &&
                _avatarAnimator.avatar != null &&
                _avatarAnimator.avatar.isHuman)
            {
                _headLookIk = _avatarAnimator.gameObject.AddComponent<RemoteAvatarHumanoidLookAtIK>();
            }

            _poseStateAnimatorParameterHash = Animator.StringToHash(_poseStateAnimatorParameter);
            _headLookIkActive = false;

            if (_avatarAnimator != null && _avatarAnimator.avatar != null)
            {
                Debug.Log(
                    $"[RemoteAvatar] Animator avatar human={_avatarAnimator.avatar.isHuman} " +
                    $"valid={_avatarAnimator.avatar.isValid} lookIK={(_headLookIk != null ? 1 : 0)}");
            }
        }

        private static void RemoveCollidersInChildren(GameObject root)
        {
            if (root == null)
                return;

            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null)
                    Destroy(colliders[i]);
            }
        }

        private void UpdateReceiverState(float dt)
        {
            float packetGapSeconds = Mathf.Max(0f, Time.unscaledTime - _lastPacketArrivalTime);

            if (packetGapSeconds > _staleGraceSeconds)
            {
                float decayAlpha = AlphaFromTau(dt, _staleDecaySeconds);
                BlendProbArrays(_recvTargetProbs, _neutralProbs, decayAlpha);
                _recvTargetIdleProb = Mathf.Lerp(_recvTargetIdleProb, 1f, decayAlpha);
                _recvTargetConfidence = Mathf.Lerp(_recvTargetConfidence, 0f, decayAlpha);
                _recvTargetDirectedness = Mathf.Lerp(_recvTargetDirectedness, 0f, decayAlpha);
                _recvTargetEntropy = Mathf.Lerp(_recvTargetEntropy, 1f, decayAlpha);
                _recvTargetLocalVelocity = Vector3.Lerp(_recvTargetLocalVelocity, Vector3.zero, decayAlpha);
                _recvTargetSourceHeadVelocity = Vector3.Lerp(_recvTargetSourceHeadVelocity, Vector3.zero, decayAlpha);
                _recvTargetSourceHeadPos += _recvTargetSourceHeadVelocity * dt;
                _recvTargetWalkGateOpen = _recvGateBlend >= 0.5f;
            }

            float smoothAlpha = AlphaFromTau(dt, _receiverSmoothingSeconds);
            BlendProbArrays(_recvProbs, _recvTargetProbs, smoothAlpha);
            _recvIdleProb = Mathf.Lerp(_recvIdleProb, _recvTargetIdleProb, smoothAlpha);
            _recvConfidence = Mathf.Lerp(_recvConfidence, _recvTargetConfidence, smoothAlpha);
            _recvDirectedness = Mathf.Lerp(_recvDirectedness, _recvTargetDirectedness, smoothAlpha);
            _recvEntropy = Mathf.Lerp(_recvEntropy, _recvTargetEntropy, smoothAlpha);
            _recvLocalVelocity = Vector3.Lerp(_recvLocalVelocity, _recvTargetLocalVelocity, smoothAlpha);
            _recvSourceHeadVelocity = Vector3.Lerp(_recvSourceHeadVelocity, _recvTargetSourceHeadVelocity, smoothAlpha);
            _recvSourceHeadRotation = Quaternion.Slerp(_recvSourceHeadRotation, _recvTargetSourceHeadRotation, smoothAlpha);

            Vector3 predictedSourcePos = _recvSourceHeadPos + _recvSourceHeadVelocity * dt;
            _recvSourceHeadPos = Vector3.Lerp(predictedSourcePos, _recvTargetSourceHeadPos, smoothAlpha);

            float gateTarget = _recvTargetWalkGateOpen ? 1f : 0f;
            float gateAlpha = AlphaFromTau(dt, _gateSmoothingSeconds);
            _recvGateBlend = Mathf.Lerp(_recvGateBlend, gateTarget, gateAlpha);
            _recvWalkGateOpen = _recvGateBlend >= 0.5f;

            _recvIdleProb = Mathf.Clamp01(_recvIdleProb);
            _recvConfidence = Mathf.Clamp01(_recvConfidence);
            _recvDirectedness = Mathf.Clamp01(_recvDirectedness);
            _recvEntropy = Mathf.Clamp01(_recvEntropy);
            _recvLocalVelocity = HorizontalOnly(_recvLocalVelocity);
            _recvSourceHeadVelocity = HorizontalOnly(_recvSourceHeadVelocity);
            _recvSourceHeadPos.y = 0f;
        }

        private void UpdateCommitment(float dt)
        {
            if (_activeTargetIds.Count == 0)
                return;

            int topIdx = 0;
            float topProb = _recvProbs[0];
            for (int i = 1; i < _recvProbs.Length; i++)
            {
                if (_recvProbs[i] > topProb)
                {
                    topProb = _recvProbs[i];
                    topIdx = i;
                }
            }

            int topTargetId = _activeTargetIds[topIdx];
            bool userNavigating = _recvIdleProb < 0.6f && _recvDirectedness > 0.05f;

            if (topProb >= _commitmentProbabilityThreshold && userNavigating)
            {
                if (topTargetId == _commitCandidateId)
                {
                    _commitSupportTime += dt;
                }
                else
                {
                    _commitCandidateId = topTargetId;
                    _commitSupportTime = dt;
                }
            }
            else
            {
                _commitSupportTime = Mathf.Max(0f, _commitSupportTime - dt);
            }

            if (_commitSupportTime >= _commitmentTimeSeconds)
            {
                _committedTargetId = _commitCandidateId;
                _decommitSupportTime = 0f;
            }

            if (_committedTargetId == -1)
                return;

            if (topTargetId != _committedTargetId || topProb < _commitmentProbabilityThreshold * 0.7f)
            {
                _decommitSupportTime += dt;
                if (_decommitSupportTime >= _decommitmentTimeSeconds)
                {
                    ResetCommitment();
                }
            }
            else
            {
                _decommitSupportTime = 0f;
            }
        }

        private void StepAvatar(float dt)
        {
            float localSpeed = HorizontalNorm(_recvLocalVelocity);
            float baseSpeed = _recvWalkGateOpen
                ? (0.10f * _navSpeedReference + 0.90f * localSpeed)
                : localSpeed;

            int topTargetId = GetTopTargetId(_recvProbs, _activeTargetIds);
            float speedFactor = baseSpeed;
            float remoteStopRadius = _targetObjectRadius + _remoteAvatarRadius + _remoteTargetClearance;

            if (topTargetId != -1 &&
                _senderTargetsById.TryGetValue(topTargetId, out Vector3 senderTargetPos) &&
                _localTargetsById.TryGetValue(topTargetId, out Transform localTarget))
            {
                Vector3 localToTarget = senderTargetPos - _recvSourceHeadPos;
                localToTarget.y = 0f;
                float localDistToTarget = Mathf.Max(HorizontalNorm(localToTarget) - _targetObjectRadius, 0f);

                Vector3 remoteToTarget = localTarget.position - _avatarPosition;
                remoteToTarget.y = 0f;
                float remoteDistToTarget = Mathf.Max(HorizontalNorm(remoteToTarget) - remoteStopRadius, 0f);

                float spatialScaleAlpha = AlphaForDt(0.15f, dt, 72f);
                float timeMatchedAlpha = AlphaForDt(0.40f, dt, 72f);

                float rawScale = Mathf.Clamp(remoteDistToTarget / Mathf.Max(localDistToTarget, 0.15f), 0.25f, 4f);
                _spatialScaleEma = Mathf.Lerp(_spatialScaleEma, rawScale, spatialScaleAlpha);

                float etaLocal = Mathf.Clamp(Mathf.Max(localDistToTarget / Mathf.Max(localSpeed, 1e-6f), 0.5f), 0.5f, 20f);
                float timeMatchedSpeed = Mathf.Clamp(remoteDistToTarget / etaLocal, 0f, _navSpeedReference * 4f);
                _timeMatchedSpeedEma = Mathf.Lerp(_timeMatchedSpeedEma, timeMatchedSpeed, timeMatchedAlpha);

                float speedWeight = Mathf.Clamp01(_recvDirectedness);
                speedFactor = Mathf.Lerp(baseSpeed, _timeMatchedSpeedEma, speedWeight);
            }

            Vector3 intentMoveVector = BuildIntentMoveVector(_recvProbs, _recvDirectedness, _avatarPosition);
            Vector3 mirrorMoveVector = BuildMirrorMoveVector(_recvLocalVelocity, _navSpeedReference);
            Vector3 moveVector = _recvGateBlend * intentMoveVector + (1f - _recvGateBlend) * mirrorMoveVector;
            Vector3 preferredDir = HorizontalUnit(moveVector);

            int goalTargetId = _committedTargetId;
            if (goalTargetId != -1 && _localTargetsById.TryGetValue(goalTargetId, out Transform goalTarget))
            {
                Vector3 goalPoint = ApproachPointForTarget(_avatarPosition, goalTarget.position, remoteStopRadius);
                Vector2 goalXZ = new Vector2(goalPoint.x, goalPoint.z);
                Vector2 currentXZ = new Vector2(_avatarPosition.x, _avatarPosition.z);

                if (goalTargetId != _navPathGoalId || _navPath.Count == 0)
                {
                    _navPath.Clear();
                    _navPath.AddRange(PlanPathAStar(currentXZ, goalXZ));
                    _navPathGoalId = goalTargetId;
                }

                while (_navPath.Count > 0)
                {
                    if (Vector2.Distance(currentXZ, _navPath[0]) < _waypointReachRadius)
                        _navPath.RemoveAt(0);
                    else
                        break;
                }

                if (_navPath.Count > 0)
                {
                    Vector2 wpDelta = _navPath[0] - currentXZ;
                    if (wpDelta.sqrMagnitude > 1e-8f)
                        preferredDir = new Vector3(wpDelta.x, 0f, wpDelta.y).normalized;
                }
                else
                {
                    Vector3 goalDelta = goalPoint - _avatarPosition;
                    goalDelta.y = 0f;
                    if (goalDelta.sqrMagnitude > 1e-8f)
                        preferredDir = goalDelta.normalized;
                }
            }

            Vector3 adjustedDir = ApplyObstacleAvoidance(_avatarPosition, preferredDir, goalTargetId);
            Vector3 desiredVelocity = adjustedDir * speedFactor;
            Vector3 smoothedVelocity = SmoothVelocityCommand(_avatarVelocity, desiredVelocity, dt);

            Vector3 candidatePos = _avatarPosition + smoothedVelocity * dt;
            candidatePos.y = _avatarPosition.y;
            bool positionCorrected = false;

            foreach (KeyValuePair<int, Transform> pair in _localTargetsById)
            {
                if (TryGetLocalRectangularObstacle(pair.Key, pair.Value, _remoteAvatarRadius + _remoteTargetClearance, out RectObstacle2D rect))
                {
                    Vector2 candidateXZ = new Vector2(candidatePos.x, candidatePos.z);
                    if (PointInsideRectObstacle(candidateXZ, rect))
                    {
                        Vector2 pushed = PushPointOutsideRectObstacle(candidateXZ, rect, 0.015f);
                        candidatePos.x = pushed.x;
                        candidatePos.z = pushed.y;
                        candidatePos.y = _avatarPosition.y;
                        positionCorrected = true;
                    }

                    continue;
                }

                Vector3 targetPos = pair.Value.position;
                Vector3 delta = candidatePos - targetPos;
                delta.y = 0f;
                float dist = HorizontalNorm(delta);
                if (dist >= remoteStopRadius)
                    continue;

                if (goalTargetId != -1 && pair.Key == goalTargetId)
                {
                    candidatePos = ApproachPointForTarget(_avatarPosition, targetPos, remoteStopRadius);
                    candidatePos.y = _avatarPosition.y;
                    positionCorrected = true;
                }
                else
                {
                    Vector3 pushDir = HorizontalUnit(delta);
                    if (pushDir.sqrMagnitude <= 1e-8f)
                        pushDir = HorizontalUnit(candidatePos - _avatarPosition);
                    if (pushDir.sqrMagnitude <= 1e-8f)
                        pushDir = Vector3.right;

                    candidatePos = targetPos + pushDir * remoteStopRadius;
                    candidatePos.y = _avatarPosition.y;
                    positionCorrected = true;
                }
            }

            if (!_semanticReturnToFloorActive && TryGetFloorMarkerHeight(out float floorHeight))
            {
                float verticalAlpha = AlphaFromTau(dt, 0.22f);
                candidatePos.y = Mathf.Lerp(_avatarPosition.y, floorHeight, verticalAlpha);
            }

            _avatarVelocity = positionCorrected
                ? Vector3.zero
                : ClampHorizontalVelocity(HorizontalOnly((candidatePos - _avatarPosition) / Mathf.Max(dt, 1e-6f)));
            _avatarPosition = candidatePos;
        }

        private bool TryApplySemanticInteraction(float dt)
        {
            if (!_enableSemanticSittingRetarget ||
                _coordinator == null ||
                _remoteSemanticTargetMarkerId < 0)
            {
                return false;
            }

            bool isSitting = _remotePoseState == RemotePoseState.Sitting &&
                             _remoteInteractionState == RemoteInteractionState.Sitting;
            bool isApproaching = _remoteInteractionState == RemoteInteractionState.SitCandidate;

            if (!isSitting && !isApproaching)
            {
                return false;
            }

            if (!_coordinator.TryGetChairSeatAnchorWorldPose(_remoteSemanticTargetMarkerId, out Pose seatPose))
                return false;

            Vector3 previousPosition = _avatarPosition;
            Vector3 toSeat = HorizontalOnly(seatPose.position - _avatarPosition);
            float horizontalDistance = toSeat.magnitude;
            bool seatReached = horizontalDistance <= _semanticSitHorizontalTolerance;

            if (!seatReached)
            {
                _semanticSeatReadyHoldTime = 0f;
                Vector3 step = toSeat.normalized * Mathf.Min(
                    horizontalDistance,
                    Mathf.Max(_semanticApproachMaxSpeed, 0.05f) * dt);
                _avatarPosition += step;
                if (TryGetFloorMarkerHeight(out float floorHeight))
                    _avatarPosition.y = floorHeight;

                _avatarVelocity = ClampHorizontalVelocity(HorizontalOnly((_avatarPosition - previousPosition) / Mathf.Max(dt, 1e-6f)));
                ApplySemanticSeatRotation(seatPose, toSeat, horizontalDistance, dt);
                OverridePoseState(RemotePoseState.Walking);
                _semanticReturnToFloorActive = false;
                _status = $"semantic_walk_to_seat target={_remoteSemanticTargetMarkerId} dist={horizontalDistance:F2}";
            }
            else
            {
                _semanticSeatReadyHoldTime += dt;

                float seatAlpha = AlphaFromTau(dt, _seatAnchorPositionSmoothSeconds);
                Vector3 seatAlignedPosition = _avatarPosition;
                seatAlignedPosition.x = Mathf.Lerp(_avatarPosition.x, seatPose.position.x, seatAlpha);
                seatAlignedPosition.z = Mathf.Lerp(_avatarPosition.z, seatPose.position.z, seatAlpha);
                if (HorizontalOnly(seatPose.position - seatAlignedPosition).sqrMagnitude <= 0.000225f)
                {
                    seatAlignedPosition.x = seatPose.position.x;
                    seatAlignedPosition.z = seatPose.position.z;
                }
                _avatarPosition = seatAlignedPosition;

                if (isSitting)
                {
                    if (_semanticSeatReadyHoldTime < _semanticSitPauseSeconds)
                    {
                        if (TryGetFloorMarkerHeight(out float floorHeight))
                            _avatarPosition.y = floorHeight;
                        OverridePoseState(RemotePoseState.Standing);
                        _status = $"semantic_pause_before_sit target={_remoteSemanticTargetMarkerId} hold={_semanticSeatReadyHoldTime:F2}";
                        _avatarVelocity = Vector3.zero;
                        ApplySemanticSeatRotation(seatPose, toSeat, horizontalDistance, dt);
                        _semanticReturnToFloorActive = false;
                        _committedTargetId = _remoteSemanticTargetMarkerId;
                        _navPath.Clear();
                        _navPathGoalId = -1;
                        return true;
                    }

                    float targetY = ResolveSittingRootHeight(seatPose);
                    float verticalAlpha = AlphaFromTau(dt, _sittingVerticalSmoothSeconds);
                    _avatarPosition.y = Mathf.Lerp(_avatarPosition.y, targetY, verticalAlpha);
                    OverridePoseState(RemotePoseState.Sitting);
                    _status = Mathf.Abs(_avatarPosition.y - targetY) <= 0.02f
                        ? $"semantic_sitting target={_remoteSemanticTargetMarkerId} conf={_remoteInteractionConfidence:F2}"
                        : $"semantic_sit_lowering target={_remoteSemanticTargetMarkerId} conf={_remoteInteractionConfidence:F2}";
                }
                else if (TryGetFloorMarkerHeight(out float floorHeight))
                {
                    _avatarPosition.y = floorHeight;
                    OverridePoseState(RemotePoseState.Standing);
                    _status = $"semantic_ready_to_sit target={_remoteSemanticTargetMarkerId} conf={_remoteInteractionConfidence:F2}";
                }
                else
                {
                    OverridePoseState(RemotePoseState.Standing);
                    _status = $"semantic_ready_to_sit target={_remoteSemanticTargetMarkerId} conf={_remoteInteractionConfidence:F2}";
                }

                _avatarVelocity = Vector3.zero;
                ApplySemanticSeatRotation(seatPose, toSeat, horizontalDistance, dt);
                _semanticReturnToFloorActive = false;
            }

            _committedTargetId = _remoteSemanticTargetMarkerId;
            _navPath.Clear();
            _navPathGoalId = -1;
            return true;
        }

        private bool TryApplySemanticObjectInteraction(float dt)
        {
            if (!_enableSemanticObjectRetarget ||
                _coordinator == null ||
                IsRemoteSeatInteractionActive() ||
                HorizontalNorm(_recvSourceHeadVelocity) > Mathf.Max(_semanticObjectMaxUserSpeed, 0.01f))
            {
                return false;
            }

            if (!TryResolveSemanticObjectPose(out int markerId, out Vector3 targetPosition, out Quaternion targetRotation))
                return false;

            Vector3 previousPosition = _avatarPosition;
            Vector3 toTarget = HorizontalOnly(targetPosition - _avatarPosition);
            float distance = toTarget.magnitude;
            if (distance > _semanticObjectHorizontalTolerance)
            {
                Vector3 step = toTarget.normalized * Mathf.Min(
                    distance,
                    Mathf.Max(_semanticObjectApproachMaxSpeed, 0.05f) * dt);
                _avatarPosition += step;
                OverridePoseState(distance > 0.18f ? RemotePoseState.Walking : RemotePoseState.Standing);
            }
            else
            {
                float positionAlpha = AlphaFromTau(dt, _seatAnchorPositionSmoothSeconds);
                _avatarPosition.x = Mathf.Lerp(_avatarPosition.x, targetPosition.x, positionAlpha);
                _avatarPosition.z = Mathf.Lerp(_avatarPosition.z, targetPosition.z, positionAlpha);
                OverridePoseState(RemotePoseState.Standing);
            }

            if (TryGetFloorMarkerHeight(out float floorHeight))
                _avatarPosition.y = floorHeight;

            float rotationAlpha = AlphaFromTau(dt, _seatAnchorRotationSmoothSeconds);
            _avatarRotation = Quaternion.Slerp(_avatarRotation, targetRotation, rotationAlpha);
            _avatarVelocity = ClampHorizontalVelocity(HorizontalOnly((_avatarPosition - previousPosition) / Mathf.Max(dt, 1e-6f)));

            _semanticReturnToFloorActive = false;
            _committedTargetId = markerId;
            _navPath.Clear();
            _navPathGoalId = -1;
            _status = distance > _semanticObjectHorizontalTolerance
                ? $"semantic_walk_to_object target={markerId} dist={distance:F2}"
                : $"semantic_face_object target={markerId}";
            return true;
        }

        private bool TryResolveSemanticObjectPose(out int markerId, out Vector3 targetPosition, out Quaternion targetRotation)
        {
            markerId = -1;
            targetPosition = _avatarPosition;
            targetRotation = _avatarRotation;

            Vector3 headForward3 = HorizontalOnly(_recvSourceHeadRotation * Vector3.forward);
            if (headForward3.sqrMagnitude <= 1e-8f)
                return false;

            Vector2 headForward = new Vector2(headForward3.x, headForward3.z).normalized;
            Vector2 sourceHead = new Vector2(_recvSourceHeadPos.x, _recvSourceHeadPos.z);

            float bestScore = float.PositiveInfinity;
            for (int i = 0; i < _activeTargetIds.Count; i++)
            {
                int candidateId = _activeTargetIds[i];
                if (!TryGetSemanticObjectInfo(candidateId, out string semanticLabel, out Vector2 sizeMeters, out Vector3 localLengthAxis, out Vector3 localWidthAxis) ||
                    !_senderTargetsById.TryGetValue(candidateId, out Vector3 senderPosition) ||
                    !_senderTargetRotationsById.TryGetValue(candidateId, out Quaternion senderRotation) ||
                    !_localTargetsById.TryGetValue(candidateId, out Transform localTarget) ||
                    localTarget == null)
                {
                    continue;
                }

                if (!TryBuildRectObstacle(senderPosition, senderRotation, sizeMeters, localLengthAxis, localWidthAxis, 0f, out RectObstacle2D senderFrame) ||
                    !TryBuildRectObstacle(localTarget.position, localTarget.rotation, sizeMeters, localLengthAxis, localWidthAxis, 0f, out RectObstacle2D localFrame))
                {
                    continue;
                }

                Vector2 senderToHead = sourceHead - senderFrame.Center;
                float sourceDistance = senderToHead.magnitude;
                if (sourceDistance <= 1e-4f || sourceDistance > Mathf.Max(_semanticObjectMaxDistance, 0.2f))
                    continue;

                Vector2 headToObject = (senderFrame.Center - sourceHead).normalized;
                float facingAngle = Vector2.Angle(headForward, headToObject);
                if (facingAngle > Mathf.Clamp(_semanticObjectFacingAngleDegrees, 1f, 180f))
                    continue;

                Vector2 senderDirection = senderToHead / sourceDistance;
                Vector2 localDirection =
                    localFrame.LengthAxis * Vector2.Dot(senderToHead, senderFrame.LengthAxis) +
                    localFrame.WidthAxis * Vector2.Dot(senderToHead, senderFrame.WidthAxis);
                if (localDirection.sqrMagnitude <= 1e-8f)
                    localDirection = senderDirection;
                localDirection.Normalize();

                bool isRound = string.Equals(semanticLabel, "RoundTable", StringComparison.Ordinal);
                float sourceBoundary = BoundaryDistanceAlongDirection(senderDirection, senderFrame, isRound);
                float localBoundary = BoundaryDistanceAlongDirection(localDirection, localFrame, isRound);
                float standOff = Mathf.Clamp(
                    sourceDistance - sourceBoundary,
                    Mathf.Max(_semanticObjectMinStandOff, 0f),
                    Mathf.Max(_semanticObjectMaxStandOff, _semanticObjectMinStandOff));
                float localDistance = localBoundary + standOff;

                Vector2 localTargetXZ = localFrame.Center + localDirection * localDistance;
                Vector3 candidatePosition = new Vector3(localTargetXZ.x, _avatarPosition.y, localTargetXZ.y);
                if (TryGetFloorMarkerHeight(out float floorHeight))
                    candidatePosition.y = floorHeight;

                Vector3 faceObject = HorizontalOnly(localTarget.position - candidatePosition);
                if (faceObject.sqrMagnitude <= 1e-8f)
                    faceObject = localTarget.forward;
                Quaternion candidateRotation = Quaternion.LookRotation(faceObject.normalized, Vector3.up);

                float score = facingAngle / Mathf.Max(_semanticObjectFacingAngleDegrees, 1f) + sourceDistance * 0.25f;
                if (score < bestScore)
                {
                    bestScore = score;
                    markerId = candidateId;
                    targetPosition = candidatePosition;
                    targetRotation = candidateRotation;
                }
            }

            return markerId >= 0;
        }

        private bool TryGetSemanticObjectInfo(
            int markerId,
            out string semanticLabel,
            out Vector2 sizeMeters,
            out Vector3 localLengthAxis,
            out Vector3 localWidthAxis)
        {
            if (_coordinator != null &&
                _coordinator.TryGetMarkerSemanticInfo(
                    markerId,
                    out semanticLabel,
                    out sizeMeters,
                    out _,
                    out localLengthAxis,
                    out localWidthAxis,
                    out _) &&
                (string.Equals(semanticLabel, "RoundTable", StringComparison.Ordinal) ||
                 string.Equals(semanticLabel, "RectangularTrashBin", StringComparison.Ordinal)))
            {
                if (sizeMeters.x <= 1e-4f || sizeMeters.y <= 1e-4f)
                    sizeMeters = string.Equals(semanticLabel, "RoundTable", StringComparison.Ordinal)
                        ? new Vector2(0.55f, 0.55f)
                        : new Vector2(0.53f, 0.30f);
                if (localLengthAxis.sqrMagnitude <= 1e-8f)
                    localLengthAxis = Vector3.right;
                if (localWidthAxis.sqrMagnitude <= 1e-8f)
                    localWidthAxis = Vector3.up;
                return true;
            }

            if (markerId == 2)
            {
                semanticLabel = "RoundTable";
                sizeMeters = new Vector2(0.55f, 0.55f);
                localLengthAxis = Vector3.right;
                localWidthAxis = Vector3.up;
                return true;
            }

            if (markerId == 3)
            {
                semanticLabel = "RectangularTrashBin";
                sizeMeters = new Vector2(0.53f, 0.30f);
                localLengthAxis = Vector3.right;
                localWidthAxis = Vector3.up;
                return true;
            }

            semanticLabel = null;
            sizeMeters = Vector2.zero;
            localLengthAxis = Vector3.right;
            localWidthAxis = Vector3.up;
            return false;
        }

        private static float BoundaryDistanceAlongDirection(Vector2 direction, RectObstacle2D frame, bool round)
        {
            if (direction.sqrMagnitude <= 1e-8f)
                return Mathf.Max(frame.HalfLength, frame.HalfWidth);

            direction.Normalize();
            if (round)
                return Mathf.Max(frame.HalfLength, frame.HalfWidth);

            float lengthComponent = Mathf.Abs(Vector2.Dot(direction, frame.LengthAxis));
            float widthComponent = Mathf.Abs(Vector2.Dot(direction, frame.WidthAxis));
            float lengthHit = lengthComponent > 1e-5f ? frame.HalfLength / lengthComponent : float.PositiveInfinity;
            float widthHit = widthComponent > 1e-5f ? frame.HalfWidth / widthComponent : float.PositiveInfinity;
            float hit = Mathf.Min(lengthHit, widthHit);
            return float.IsInfinity(hit) ? Mathf.Max(frame.HalfLength, frame.HalfWidth) : hit;
        }

        private float ResolveSittingRootHeight(Pose seatPose)
        {
            if (_hasLocalFloorHeight)
            {
                float hipHeightAboveFeet = seatPose.position.y - _localFloorHeight;
                return seatPose.position.y - hipHeightAboveFeet;
            }
            return seatPose.position.y;
        }

        private void ApplySemanticSeatRotation(Pose seatPose, Vector3 toSeat, float horizontalDistance, float dt)
        {
            Quaternion targetRotation = seatPose.rotation;
            if (horizontalDistance > _semanticSeatTurnDistance && toSeat.sqrMagnitude > 1e-8f)
                targetRotation = Quaternion.LookRotation(toSeat.normalized, Vector3.up);

            float rotationAlpha = AlphaFromTau(dt, _seatAnchorRotationSmoothSeconds);
            _avatarRotation = Quaternion.Slerp(_avatarRotation, targetRotation, rotationAlpha);
        }

        private bool TrySmoothSemanticRelease(float dt)
        {
            if (!_semanticReturnToFloorActive || !TryGetFloorMarkerHeight(out float floorHeight))
                return false;

            float verticalAlpha = AlphaFromTau(dt, _sittingVerticalSmoothSeconds);
            _avatarPosition.y = Mathf.Lerp(_avatarPosition.y, floorHeight, verticalAlpha);
            _avatarVelocity = Vector3.zero;
            _status = "semantic_release_to_floor";

            if (Mathf.Abs(_avatarPosition.y - floorHeight) <= 0.015f)
            {
                _avatarPosition.y = floorHeight;
                _semanticReturnToFloorActive = false;
            }

            return true;
        }

        private void HandleSemanticSittingTransition()
        {
            bool isSemanticSitting =
                _remotePoseState == RemotePoseState.Sitting &&
                _remoteInteractionState == RemoteInteractionState.Sitting &&
                _remoteSemanticTargetMarkerId >= 0;

            if (_wasSemanticSitting && !isSemanticSitting)
            {
                _semanticSeatReadyHoldTime = 0f;
                _semanticReturnToFloorActive = true;
                _avatarVelocity = Vector3.zero;
                ResetCommitment();
                _navPath.Clear();
                _navPathGoalId = -1;
                _remoteIdleSupportTime = 0f;
            }
            else if (!isSemanticSitting &&
                     _remoteInteractionState != RemoteInteractionState.SitCandidate)
            {
                _semanticSeatReadyHoldTime = 0f;
            }

            _wasSemanticSitting = isSemanticSitting;
        }

        private bool TryHoldRemoteIdle(float dt)
        {
            bool remoteIdle =
                HorizontalNorm(_recvLocalVelocity) <= _remoteIdleSpeedThreshold &&
                _recvIdleProb >= _remoteIdleProbThreshold &&
                _recvDirectedness <= _remoteIdleDirectednessThreshold;

            _remoteIdleSupportTime = remoteIdle
                ? _remoteIdleSupportTime + dt
                : 0f;

            if (_remoteIdleSupportTime < _remoteIdleHoldSeconds)
                return false;

            _avatarVelocity = Vector3.zero;
            _navPath.Clear();
            _navPathGoalId = -1;
            _status = "remote_idle_hold";
            return true;
        }

        private void UpdateAvatarTransform()
        {
            if (_avatarObject == null || !_avatarInitialized)
                return;

            if (!_avatarObject.activeSelf)
                _avatarObject.SetActive(true);

            Vector3 visualPosition = _avatarPosition + Vector3.up * _avatarVisualHeightOffset;
            _avatarObject.transform.position = visualPosition;

            bool inSemanticInteraction =
                _remoteInteractionState == RemoteInteractionState.SitCandidate ||
                (_remotePoseState == RemotePoseState.Sitting &&
                 _remoteInteractionState == RemoteInteractionState.Sitting);

            RemotePoseState poseState = _hasPoseStateOverride ? _visualPoseState : _remotePoseState;
            if (!inSemanticInteraction && poseState == RemotePoseState.Walking)
            {
                Vector3 facing = HorizontalOnly(_avatarVelocity);
                float minFacingSpeed = Mathf.Max(_rootFacingMinSpeed, _stopDeadband);
                if (facing.sqrMagnitude > minFacingSpeed * minFacingSpeed)
                    _avatarRotation = Quaternion.LookRotation(facing.normalized, Vector3.up);
                _turningTargetRotation = _avatarRotation;
            }
            else if (!inSemanticInteraction && poseState == RemotePoseState.Turning)
            {
                float rotationAlpha = AlphaFromTau(Time.deltaTime, _turningRootRotationSmoothSeconds);
                _avatarRotation = Quaternion.Slerp(_avatarRotation, _turningTargetRotation, rotationAlpha);
            }
            else if (!inSemanticInteraction)
            {
                // Standing: apply body yaw tracking so subtle body turns are reflected.
                float standingAlpha = AlphaFromTau(Time.deltaTime, 0.42f);
                _avatarRotation = Quaternion.Slerp(_avatarRotation, _turningTargetRotation, standingAlpha);
            }

            _avatarObject.transform.rotation = _avatarRotation;
        }

        private void UpdateAvatarAnimation()
        {
            if (_avatarAnimator == null)
                return;

            RemotePoseState poseState = _hasPoseStateOverride ? _visualPoseState : _remotePoseState;
            if (poseState == RemotePoseState.Turning)
                poseState = RemotePoseState.Standing;
            _avatarAnimator.SetInteger(_poseStateAnimatorParameterHash, (int)poseState);

            float targetSpeed = 1f;
            if (poseState == RemotePoseState.Walking)
            {
                float actualSpeed = HorizontalNorm(_avatarVelocity);
                float designSpeed = Mathf.Max(_walkAnimDesignSpeed, 0.1f);
                targetSpeed = Mathf.Clamp(actualSpeed / designSpeed, 0.4f, 1.8f);
            }

            float speedAlpha = AlphaFromTau(Time.deltaTime, _animatorSpeedSmoothSeconds);
            _avatarAnimator.speed = Mathf.Lerp(_avatarAnimator.speed, targetSpeed, speedAlpha);
        }

        private void OverridePoseState(RemotePoseState poseState)
        {
            _visualPoseState = poseState;
            _hasPoseStateOverride = true;
        }

        private void UpdateHeadLookIK()
        {
            if (_headLookIk == null || !_hasReceivedMotion)
            {
                _headLookIkActive = false;
                _leftHandIkActive = false;
                _rightHandIkActive = false;
                return;
            }

            bool stale = Time.unscaledTime - _lastPacketArrivalTime > _staleGraceSeconds;
            float confidence = stale ? 0f : _lastMotion.headLookConfidence;
            _headLookIk.SetRemoteHeadLook(
                _lastMotion.headLookYawDeg,
                _lastMotion.headLookPitchDeg,
                confidence,
                _avatarRotation);
            RemotePoseState ikPoseState = _hasPoseStateOverride ? _visualPoseState : _remotePoseState;
            _headLookIk.SetRemoteSittingPose(ikPoseState == RemotePoseState.Sitting);
            _headLookIkActive = _headLookIk.IsActive;

            bool handIkSuppressed = _disableHandIkWhenWalking &&
                                   ikPoseState == RemotePoseState.Walking;

            bool armsValid = !stale && _lastMotion.armsTracked;
            bool spineValid = !stale && _lastMotion.spineTracked;
            bool legsValid = !stale && _lastMotion.legsTracked;

            Vector3 leftHandPos = Vector3.zero;
            Quaternion leftHandRot = Quaternion.identity;
            Vector3 rightHandPos = Vector3.zero;
            Quaternion rightHandRot = Quaternion.identity;
            bool useBodyTrackedArms = armsValid;
            bool allowHandPose = !stale && (!handIkSuppressed || useBodyTrackedArms);
            bool leftTracked = allowHandPose &&
                               TryBuildRemoteHandTarget(_lastMotion, true, out leftHandPos, out leftHandRot);
            bool rightTracked = allowHandPose &&
                                TryBuildRemoteHandTarget(_lastMotion, false, out rightHandPos, out rightHandRot);
            _headLookIk.SetRemoteHandTarget(true, leftHandPos, leftHandRot, leftTracked);
            _headLookIk.SetRemoteHandTarget(false, rightHandPos, rightHandRot, rightTracked);

            // Arms: body tracking wrist → IK target, elbow → IK hint
            if (useBodyTrackedArms)
            {
                Vector3 leftShoulderWorld = ReconstructJointWorldPos(_lastMotion.LeftShoulderPosition);
                Vector3 rightShoulderWorld = ReconstructJointWorldPos(_lastMotion.RightShoulderPosition);
                Vector3 leftElbowWorld = ReconstructJointWorldPos(_lastMotion.LeftElbowPosition);
                Vector3 rightElbowWorld = ReconstructJointWorldPos(_lastMotion.RightElbowPosition);
                Vector3 leftWristWorld = ReconstructJointWorldPos(_lastMotion.LeftWristPosition);
                Vector3 rightWristWorld = ReconstructJointWorldPos(_lastMotion.RightWristPosition);

                _headLookIk.SetRemoteElbowMeasured(true, leftElbowWorld);
                _headLookIk.SetRemoteElbowMeasured(false, rightElbowWorld);
                _headLookIk.SetRemoteArmJoints(true, leftShoulderWorld, leftElbowWorld, leftWristWorld);
                _headLookIk.SetRemoteArmJoints(false, rightShoulderWorld, rightElbowWorld, rightWristWorld);
            }
            else
            {
                _headLookIk.SetRemoteElbowMeasured(true, Vector3.zero, false);
                _headLookIk.SetRemoteElbowMeasured(false, Vector3.zero, false);
                _headLookIk.SetRemoteArmJoints(true, Vector3.zero, Vector3.zero, Vector3.zero, false);
                _headLookIk.SetRemoteArmJoints(false, Vector3.zero, Vector3.zero, Vector3.zero, false);
            }

            // Spine: independent of arms
            if (spineValid)
            {
                Vector3 hipsWorld = ReconstructJointWorldPos(_lastMotion.HipsPosition);
                Vector3 spineLowerWorld = ReconstructJointWorldPos(_lastMotion.SpineLowerPosition);
                Vector3 spineMiddleWorld = ReconstructJointWorldPos(_lastMotion.SpineMiddlePosition);
                Vector3 spineUpperWorld = ReconstructJointWorldPos(_lastMotion.SpineUpperPosition);
                Vector3 neckWorld = ReconstructJointWorldPos(_lastMotion.NeckPosition);
                _headLookIk.SetRemoteSpineJoints(hipsWorld, spineLowerWorld, spineMiddleWorld, spineUpperWorld, neckWorld);
            }
            else
            {
                _headLookIk.SetRemoteSpineJoints(Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero, false);
            }

            // Legs: independent of arms and spine
            if (legsValid)
            {
                Vector3 leftUpperLegWorld = ReconstructJointWorldPos(_lastMotion.LeftUpperLegPosition);
                Vector3 leftLowerLegWorld = ReconstructJointWorldPos(_lastMotion.LeftLowerLegPosition);
                Vector3 leftFootWorld = ReconstructJointWorldPos(_lastMotion.LeftFootPosition);
                Vector3 rightUpperLegWorld = ReconstructJointWorldPos(_lastMotion.RightUpperLegPosition);
                Vector3 rightLowerLegWorld = ReconstructJointWorldPos(_lastMotion.RightLowerLegPosition);
                Vector3 rightFootWorld = ReconstructJointWorldPos(_lastMotion.RightFootPosition);
                _headLookIk.SetRemoteLegJoints(true, leftUpperLegWorld, leftLowerLegWorld, leftFootWorld);
                _headLookIk.SetRemoteLegJoints(false, rightUpperLegWorld, rightLowerLegWorld, rightFootWorld);
            }
            else
            {
                _headLookIk.SetRemoteLegJoints(true, Vector3.zero, Vector3.zero, Vector3.zero, false);
                _headLookIk.SetRemoteLegJoints(false, Vector3.zero, Vector3.zero, Vector3.zero, false);
            }
            _headLookIk.SetRemoteFingerPose(
                true,
                !stale && _lastMotion.leftFingersTracked,
                _lastMotion.leftThumbCurl,
                _lastMotion.leftIndexCurl,
                _lastMotion.leftMiddleCurl,
                _lastMotion.leftRingCurl,
                _lastMotion.leftPinkyCurl);
            _headLookIk.SetRemoteFingerPose(
                false,
                !stale && _lastMotion.rightFingersTracked,
                _lastMotion.rightThumbCurl,
                _lastMotion.rightIndexCurl,
                _lastMotion.rightMiddleCurl,
                _lastMotion.rightRingCurl,
                _lastMotion.rightPinkyCurl);
            _leftHandIkActive = _headLookIk.IsLeftHandActive;
            _rightHandIkActive = _headLookIk.IsRightHandActive;
        }

        private Vector3 ReconstructJointWorldPos(Vector3 bodyLocalOffset)
        {
            Transform head = _avatarAnimator != null
                ? _avatarAnimator.GetBoneTransform(HumanBodyBones.Head)
                : null;
            Vector3 headWorldPos = head != null
                ? head.position
                : _avatarPosition + Vector3.up * 1.6f;
            return headWorldPos + _avatarRotation * bodyLocalOffset;
        }

        private bool TryBuildRemoteHandTarget(
            MotionFramePayload payload,
            bool left,
            out Vector3 worldPosition,
            out Quaternion worldRotation)
        {
            worldPosition = Vector3.zero;
            worldRotation = Quaternion.identity;
            if (payload == null || _avatarAnimator == null)
                return false;

            bool tracked = left ? payload.leftHandTracked : payload.rightHandTracked;
            if (!tracked)
                return false;

            Vector3 handOffsetInBodySpace = left ? payload.LeftHandPosition : payload.RightHandPosition;
            Quaternion handRotationInBodySpace = left ? payload.LeftHandRotation : payload.RightHandRotation;

            // When body tracking is available, use measured shoulder position.
            // Otherwise fall back to the estimated head-to-shoulder offset.
            Vector3 shoulderToHandBodyLocal;
            Vector3 shoulderWorldPos;

            HumanBodyBones shoulderBone = left
                ? HumanBodyBones.LeftUpperArm
                : HumanBodyBones.RightUpperArm;
            Transform shoulder = _avatarAnimator.GetBoneTransform(shoulderBone);

            Transform head = _avatarAnimator.GetBoneTransform(HumanBodyBones.Head);
            Vector3 headWorldPosition = head != null
                ? head.position
                : _avatarPosition + Vector3.up * Mathf.Clamp(payload.headPosY, 1.1f, 2.2f);

            if (payload.armsTracked)
            {
                // Use measured shoulder position from body tracking.
                Vector3 shoulderBodyLocal = left
                    ? payload.LeftShoulderPosition
                    : payload.RightShoulderPosition;
                shoulderToHandBodyLocal = handOffsetInBodySpace - shoulderBodyLocal;
                shoulderWorldPos = headWorldPosition + _avatarRotation * shoulderBodyLocal;
            }
            else
            {
                // Fallback: estimate shoulder from fixed head-to-shoulder offset.
                Vector3 estimatedHeadToShoulder = left
                    ? _headToLeftShoulderBodyLocal
                    : _headToRightShoulderBodyLocal;
                shoulderToHandBodyLocal = handOffsetInBodySpace - estimatedHeadToShoulder;
                shoulderWorldPos = shoulder != null
                    ? shoulder.position
                    : headWorldPosition + _avatarRotation * estimatedHeadToShoulder;
            }

            worldPosition = shoulderWorldPos + _avatarRotation * shoulderToHandBodyLocal;
            worldRotation = _avatarRotation * handRotationInBodySpace;
            return true;
        }

        private void UpdateStatus()
        {
            if (!_subscribed)
            {
                _status = "waiting_syncbridge";
                return;
            }

            if (!_localRoomReady)
            {
                _status = "waiting_local_layout";
                return;
            }

            if (!_senderRoomReady)
            {
                _status = "waiting_remote_roominit";
                return;
            }

            if (!HasFloorReference())
            {
                _status = $"waiting_floor_marker_{_floorMarkerId}";
                return;
            }

            if (!_hasReceivedMotion)
            {
                _status = "waiting_remote_motion";
                return;
            }

            if (_activeTargetIds.Count == 0)
            {
                _status = $"no_shared_targets local={_localTargetsById.Count} remote={_senderTargetsById.Count}";
                return;
            }

            if (!_receiverStateInitialized)
            {
                _status = "receiver_not_initialized";
                return;
            }

            if (!_avatarInitialized)
            {
                _status = "ready_to_init_avatar";
                return;
            }

            if (_remotePoseState == RemotePoseState.Sitting &&
                _remoteInteractionState == RemoteInteractionState.Sitting &&
                _remoteSemanticTargetMarkerId >= 0)
            {
                _status = $"semantic_sitting target={_remoteSemanticTargetMarkerId} conf={_remoteInteractionConfidence:F2}";
                return;
            }

            if (_remotePoseState == RemotePoseState.Turning)
            {
                _status = $"turning_in_place conf={_lastMotion.turnInPlaceConfidence:F2}";
                return;
            }

            _status = $"driving targets={_activeTargetIds.Count}";
        }

        private Vector3 BuildIntentMoveVector(float[] targetProbs, float directedness, Vector3 currentPos)
        {
            Vector3 moveDir = Vector3.zero;
            for (int i = 0; i < _activeTargetIds.Count && i < targetProbs.Length; i++)
            {
                int markerId = _activeTargetIds[i];
                if (!_localTargetsById.TryGetValue(markerId, out Transform target))
                    continue;

                Vector3 delta = target.position - currentPos;
                delta.y = 0f;
                float dist = HorizontalNorm(delta);
                if (dist > 1e-6f)
                    moveDir += Mathf.Max(targetProbs[i], 0f) * (delta / dist);
            }

            moveDir = HorizontalUnit(moveDir);
            return moveDir * Mathf.Clamp01(directedness);
        }

        private static Vector3 BuildMirrorMoveVector(Vector3 localVelocity, float navSpeedRef)
        {
            Vector3 velocity = HorizontalOnly(localVelocity);
            float magnitude = HorizontalNorm(velocity);
            if (magnitude <= 1e-6f)
                return Vector3.zero;

            float mirrorGain = Mathf.Clamp01(magnitude / Mathf.Max(navSpeedRef, 1e-6f));
            return (velocity / magnitude) * mirrorGain;
        }

        private bool TryGetLocalRectangularObstacle(int markerId, Transform markerTransform, float padding, out RectObstacle2D rect)
        {
            rect = default;
            if (markerTransform == null ||
                !TryGetRectangularObstacleSemantic(markerId, out Vector2 sizeMeters, out Vector3 localLengthAxis, out Vector3 localWidthAxis))
                return false;

            return TryBuildRectObstacle(
                markerTransform.position,
                markerTransform.rotation,
                sizeMeters,
                localLengthAxis,
                localWidthAxis,
                padding,
                out rect);
        }

        private bool TryGetRectangularObstacleSemantic(
            int markerId,
            out Vector2 sizeMeters,
            out Vector3 localLengthAxis,
            out Vector3 localWidthAxis)
        {
            if (_coordinator != null &&
                _coordinator.TryGetMarkerSemanticInfo(
                    markerId,
                    out string semanticLabel,
                    out sizeMeters,
                    out _,
                    out localLengthAxis,
                    out localWidthAxis,
                    out _) &&
                string.Equals(semanticLabel, "RectangularTrashBin", StringComparison.Ordinal))
            {
                if (sizeMeters.x <= 1e-4f || sizeMeters.y <= 1e-4f)
                    sizeMeters = new Vector2(0.53f, 0.30f);
                if (localLengthAxis.sqrMagnitude <= 1e-8f)
                    localLengthAxis = Vector3.right;
                if (localWidthAxis.sqrMagnitude <= 1e-8f)
                    localWidthAxis = Vector3.up;
                return true;
            }

            if (markerId == 3)
            {
                sizeMeters = new Vector2(0.53f, 0.30f);
                localLengthAxis = Vector3.right;
                localWidthAxis = Vector3.up;
                return true;
            }

            sizeMeters = Vector2.zero;
            localLengthAxis = Vector3.right;
            localWidthAxis = Vector3.up;
            return false;
        }

        private static bool TryBuildRectObstacle(
            Vector3 center,
            Quaternion rotation,
            Vector2 sizeMeters,
            Vector3 localLengthAxis,
            Vector3 localWidthAxis,
            float padding,
            out RectObstacle2D rect)
        {
            rect = default;

            Vector2 lengthAxis = HorizontalAxis(rotation * localLengthAxis);
            Vector2 widthAxis = HorizontalAxis(rotation * localWidthAxis);

            if (lengthAxis.sqrMagnitude <= 1e-8f)
                lengthAxis = HorizontalAxis(rotation * Vector3.right);
            if (lengthAxis.sqrMagnitude <= 1e-8f)
                lengthAxis = Vector2.right;
            lengthAxis.Normalize();

            if (widthAxis.sqrMagnitude <= 1e-8f || Mathf.Abs(Vector2.Dot(widthAxis.normalized, lengthAxis)) > 0.92f)
                widthAxis = new Vector2(-lengthAxis.y, lengthAxis.x);
            else
                widthAxis.Normalize();

            rect = new RectObstacle2D
            {
                Center = new Vector2(center.x, center.z),
                LengthAxis = lengthAxis,
                WidthAxis = widthAxis,
                HalfLength = Mathf.Max(0.01f, sizeMeters.x * 0.5f + padding),
                HalfWidth = Mathf.Max(0.01f, sizeMeters.y * 0.5f + padding),
            };
            return true;
        }

        private static Vector2 HorizontalAxis(Vector3 axis)
        {
            return new Vector2(axis.x, axis.z);
        }

        private static bool PointInsideRectObstacle(Vector2 point, RectObstacle2D rect)
        {
            Vector2 local = point - rect.Center;
            float length = Mathf.Abs(Vector2.Dot(local, rect.LengthAxis));
            float width = Mathf.Abs(Vector2.Dot(local, rect.WidthAxis));
            return length < rect.HalfLength && width < rect.HalfWidth;
        }

        private static float DistanceOutsideRectObstacle(Vector2 point, RectObstacle2D rect)
        {
            Vector2 local = point - rect.Center;
            float lengthOutside = Mathf.Abs(Vector2.Dot(local, rect.LengthAxis)) - rect.HalfLength;
            float widthOutside = Mathf.Abs(Vector2.Dot(local, rect.WidthAxis)) - rect.HalfWidth;
            float outsideLength = Mathf.Max(lengthOutside, 0f);
            float outsideWidth = Mathf.Max(widthOutside, 0f);
            if (outsideLength <= 0f && outsideWidth <= 0f)
                return 0f;
            return Mathf.Sqrt(outsideLength * outsideLength + outsideWidth * outsideWidth);
        }

        private static Vector2 DirectionAwayFromRectObstacle(Vector2 point, RectObstacle2D rect)
        {
            Vector2 local = point - rect.Center;
            float signedLength = Vector2.Dot(local, rect.LengthAxis);
            float signedWidth = Vector2.Dot(local, rect.WidthAxis);
            float absLength = Mathf.Abs(signedLength);
            float absWidth = Mathf.Abs(signedWidth);

            bool insideLength = absLength < rect.HalfLength;
            bool insideWidth = absWidth < rect.HalfWidth;
            if (insideLength && insideWidth)
            {
                float lengthClearance = rect.HalfLength - absLength;
                float widthClearance = rect.HalfWidth - absWidth;
                if (lengthClearance < widthClearance)
                    return rect.LengthAxis * (signedLength >= 0f ? 1f : -1f);
                return rect.WidthAxis * (signedWidth >= 0f ? 1f : -1f);
            }

            Vector2 closest =
                rect.Center +
                rect.LengthAxis * Mathf.Clamp(signedLength, -rect.HalfLength, rect.HalfLength) +
                rect.WidthAxis * Mathf.Clamp(signedWidth, -rect.HalfWidth, rect.HalfWidth);
            Vector2 away = point - closest;
            if (away.sqrMagnitude <= 1e-8f)
                away = point - rect.Center;
            if (away.sqrMagnitude <= 1e-8f)
                return rect.LengthAxis;
            return away.normalized;
        }

        private static Vector2 PushPointOutsideRectObstacle(Vector2 point, RectObstacle2D rect, float extraPadding)
        {
            if (!PointInsideRectObstacle(point, rect))
                return point;

            Vector2 direction = DirectionAwayFromRectObstacle(point, rect);
            Vector2 local = point - rect.Center;
            float signedLength = Vector2.Dot(local, rect.LengthAxis);
            float signedWidth = Vector2.Dot(local, rect.WidthAxis);

            if (Mathf.Abs(Vector2.Dot(direction, rect.LengthAxis)) > Mathf.Abs(Vector2.Dot(direction, rect.WidthAxis)))
            {
                float sign = Vector2.Dot(direction, rect.LengthAxis) >= 0f ? 1f : -1f;
                signedLength = sign * (rect.HalfLength + extraPadding);
            }
            else
            {
                float sign = Vector2.Dot(direction, rect.WidthAxis) >= 0f ? 1f : -1f;
                signedWidth = sign * (rect.HalfWidth + extraPadding);
            }

            return rect.Center + rect.LengthAxis * signedLength + rect.WidthAxis * signedWidth;
        }

        private Vector3 ApplyObstacleAvoidance(Vector3 currentPos, Vector3 preferredDir, int goalTargetId)
        {
            Vector3 adjusted = HorizontalUnit(preferredDir);
            if (adjusted.sqrMagnitude <= 1e-8f)
                return adjusted;

            float baseClearance = _targetObjectRadius + _remoteAvatarRadius + _remoteTargetClearance;
            float influenceRadius = baseClearance + 0.55f;

            foreach (KeyValuePair<int, Transform> pair in _localTargetsById)
            {
                if (TryGetLocalRectangularObstacle(pair.Key, pair.Value, _remoteAvatarRadius + _remoteTargetClearance, out RectObstacle2D rect))
                {
                    Vector2 currentXZ = new Vector2(currentPos.x, currentPos.z);
                    float distToRect = DistanceOutsideRectObstacle(currentXZ, rect);
                    bool isGoalRect = goalTargetId != -1 && pair.Key == goalTargetId;

                    if (isGoalRect)
                    {
                        if (PointInsideRectObstacle(currentXZ, rect))
                        {
                            Vector2 away2 = DirectionAwayFromRectObstacle(currentXZ, rect);
                            adjusted += new Vector3(away2.x, 0f, away2.y) * 1.35f;
                        }
                        continue;
                    }

                    if (distToRect < influenceRadius)
                    {
                        Vector2 away2 = DirectionAwayFromRectObstacle(currentXZ, rect);
                        float strength = (influenceRadius - distToRect) / Mathf.Max(influenceRadius, 1e-6f);
                        adjusted += new Vector3(away2.x, 0f, away2.y) * (0.95f * strength);
                    }

                    continue;
                }

                Vector3 center = pair.Value.position;
                Vector3 delta = currentPos - center;
                delta.y = 0f;
                float dist = HorizontalNorm(delta);
                if (dist <= 1e-8f)
                    continue;

                if (goalTargetId != -1 && pair.Key == goalTargetId)
                {
                    if (dist < baseClearance)
                    {
                        adjusted += HorizontalUnit(delta) * (1.2f + (baseClearance - dist) / Mathf.Max(baseClearance, 1e-6f));
                    }
                    continue;
                }

                if (dist < influenceRadius)
                {
                    Vector3 away = HorizontalUnit(delta);
                    float strength = (influenceRadius - dist) / Mathf.Max(influenceRadius - baseClearance, 1e-6f);
                    adjusted += away * (0.95f * strength);
                }

                float forward = Vector2.Dot(
                    new Vector2(adjusted.x, adjusted.z),
                    -new Vector2(delta.x, delta.z) / dist);

                if (forward > 0.2f)
                {
                    Vector3 lateral = HorizontalUnit(new Vector3(-delta.z, 0f, delta.x));
                    float side = Vector3.Dot(lateral, adjusted) >= 0f ? 1f : -1f;
                    float corridor = Mathf.Max(dist - baseClearance, 1e-6f);
                    if (corridor < 0.45f)
                        adjusted += side * lateral * (0.35f + 0.35f * (0.45f - corridor) / 0.45f);
                }
            }

            return HorizontalUnit(adjusted);
        }

        private Vector3 SmoothVelocityCommand(
            Vector3 prevVelocity,
            Vector3 desiredVelocity,
            float dt)
        {
            prevVelocity = ClampHorizontalVelocity(prevVelocity);
            desiredVelocity = ClampHorizontalVelocity(desiredVelocity);

            float alpha = AlphaFromTau(dt, _velocityResponseTau);
            Vector3 blended = Vector3.Lerp(prevVelocity, desiredVelocity, alpha);
            Vector3 delta = HorizontalOnly(blended - prevVelocity);
            float deltaNorm = HorizontalNorm(delta);
            float maxDelta = Mathf.Max(_maxAcceleration, 1e-6f) * Mathf.Max(dt, 1e-6f);
            if (deltaNorm > maxDelta)
                blended = prevVelocity + delta * (maxDelta / deltaNorm);

            blended = HorizontalOnly(blended);
            float desiredSpeed = HorizontalNorm(desiredVelocity);
            float blendedSpeed = HorizontalNorm(blended);
            if (desiredSpeed < _stopDeadband && blendedSpeed < _stopDeadband * 1.5f)
                return Vector3.zero;

            return ClampHorizontalVelocity(blended);
        }

        private Vector3 ClampHorizontalVelocity(Vector3 velocity)
        {
            velocity = HorizontalOnly(velocity);
            float speed = HorizontalNorm(velocity);
            float maxSpeed = Mathf.Max(_maxAvatarHorizontalSpeed, 0.01f);
            if (speed <= maxSpeed)
                return velocity;

            return velocity * (maxSpeed / speed);
        }

        private Vector3 ApproachPointForTarget(Vector3 currentPos, Vector3 targetPos, float standOffRadius)
        {
            Vector3 delta = targetPos - currentPos;
            delta.y = 0f;
            float dist = HorizontalNorm(delta);
            if (dist <= standOffRadius)
            {
                Vector3 goal = currentPos;
                goal.y = targetPos.y;
                return goal;
            }

            Vector3 goalPos = targetPos - HorizontalUnit(delta) * standOffRadius;
            goalPos.y = targetPos.y;
            return goalPos;
        }

        private void BuildNavigationRoadmap()
        {
            _roadmapNodes.Clear();
            _roadmapAdjacency.Clear();

            if (_localTargetsById.Count == 0)
                return;

            float minDist = _targetObjectRadius + _roadmapClearance;
            float orbitRadius = minDist + _roadmapOrbitPadding;
            Vector2[] directions =
            {
                new Vector2(1f, 0f),
                new Vector2(0.7071f, 0.7071f),
                new Vector2(0f, 1f),
                new Vector2(-0.7071f, 0.7071f),
                new Vector2(-1f, 0f),
                new Vector2(-0.7071f, -0.7071f),
                new Vector2(0f, -1f),
                new Vector2(0.7071f, -0.7071f),
            };

            AddRoadmapNode(new Vector2(_localRoomCenter.x, _localRoomCenter.z));

            foreach (KeyValuePair<int, Transform> pair in _localTargetsById)
            {
                Vector3 center = pair.Value.position;
                Vector2 centerXZ = new Vector2(center.x, center.z);
                for (int i = 0; i < directions.Length; i++)
                {
                    Vector2 node = centerXZ + directions[i] * orbitRadius;
                    if (PointClearsObstacles(node, minDist))
                        AddRoadmapNode(node);
                }
            }

            for (int i = 0; i < _roadmapNodes.Count; i++)
                _roadmapAdjacency[i] = new List<Edge>();

            for (int i = 0; i < _roadmapNodes.Count; i++)
            {
                for (int j = i + 1; j < _roadmapNodes.Count; j++)
                {
                    if (!SegmentClearsObstacles(_roadmapNodes[i], _roadmapNodes[j], minDist))
                        continue;

                    float distance = Vector2.Distance(_roadmapNodes[i], _roadmapNodes[j]);
                    _roadmapAdjacency[i].Add(new Edge { To = j, Cost = distance });
                    _roadmapAdjacency[j].Add(new Edge { To = i, Cost = distance });
                }
            }
        }

        private void AddRoadmapNode(Vector2 node)
        {
            for (int i = 0; i < _roadmapNodes.Count; i++)
            {
                if (Vector2.Distance(_roadmapNodes[i], node) < 0.08f)
                    return;
            }
            _roadmapNodes.Add(node);
        }

        private List<Vector2> PlanPathAStar(Vector2 start, Vector2 goal)
        {
            float minDist = _targetObjectRadius + _roadmapClearance;
            List<Vector2> result = new List<Vector2>();

            if (SegmentClearsObstacles(start, goal, minDist))
            {
                result.Add(goal);
                return result;
            }

            int nodeCount = _roadmapNodes.Count;
            if (nodeCount == 0)
            {
                result.Add(goal);
                return result;
            }

            Vector2[] allNodes = new Vector2[nodeCount + 2];
            for (int i = 0; i < nodeCount; i++)
                allNodes[i] = _roadmapNodes[i];
            int startIndex = nodeCount;
            int goalIndex = nodeCount + 1;
            allNodes[startIndex] = start;
            allNodes[goalIndex] = goal;

            Dictionary<int, List<Edge>> fullAdj = new Dictionary<int, List<Edge>>();
            for (int i = 0; i < nodeCount; i++)
                fullAdj[i] = new List<Edge>(_roadmapAdjacency[i]);
            fullAdj[startIndex] = new List<Edge>();
            fullAdj[goalIndex] = new List<Edge>();

            for (int i = 0; i < nodeCount; i++)
            {
                if (SegmentClearsObstacles(start, allNodes[i], minDist))
                {
                    float d = Vector2.Distance(start, allNodes[i]);
                    fullAdj[startIndex].Add(new Edge { To = i, Cost = d });
                    fullAdj[i].Add(new Edge { To = startIndex, Cost = d });
                }

                if (SegmentClearsObstacles(goal, allNodes[i], minDist))
                {
                    float d = Vector2.Distance(goal, allNodes[i]);
                    fullAdj[goalIndex].Add(new Edge { To = i, Cost = d });
                    fullAdj[i].Add(new Edge { To = goalIndex, Cost = d });
                }
            }

            if (SegmentClearsObstacles(start, goal, minDist))
            {
                float d = Vector2.Distance(start, goal);
                fullAdj[startIndex].Add(new Edge { To = goalIndex, Cost = d });
                fullAdj[goalIndex].Add(new Edge { To = startIndex, Cost = d });
            }

            Dictionary<int, float> gCost = new Dictionary<int, float>();
            Dictionary<int, int> previous = new Dictionary<int, int>();
            HashSet<int> open = new HashSet<int>();
            HashSet<int> closed = new HashSet<int>();

            gCost[startIndex] = 0f;
            previous[startIndex] = -1;
            open.Add(startIndex);

            while (open.Count > 0)
            {
                int current = -1;
                float bestF = float.PositiveInfinity;
                foreach (int idx in open)
                {
                    float g = gCost[idx];
                    float h = Vector2.Distance(allNodes[idx], allNodes[goalIndex]);
                    float f = g + h;
                    if (f < bestF)
                    {
                        bestF = f;
                        current = idx;
                    }
                }

                if (current == goalIndex)
                {
                    List<Vector2> path = new List<Vector2>();
                    int cursor = goalIndex;
                    while (cursor != -1)
                    {
                        path.Add(allNodes[cursor]);
                        cursor = previous.ContainsKey(cursor) ? previous[cursor] : -1;
                    }
                    path.Reverse();
                    for (int i = 1; i < path.Count; i++)
                        result.Add(path[i]);
                    return result;
                }

                open.Remove(current);
                closed.Add(current);

                List<Edge> neighbours = fullAdj.ContainsKey(current) ? fullAdj[current] : null;
                if (neighbours == null)
                    continue;

                for (int i = 0; i < neighbours.Count; i++)
                {
                    Edge edge = neighbours[i];
                    if (closed.Contains(edge.To))
                        continue;

                    float tentativeG = gCost[current] + edge.Cost;
                    if (!gCost.ContainsKey(edge.To) || tentativeG < gCost[edge.To])
                    {
                        gCost[edge.To] = tentativeG;
                        previous[edge.To] = current;
                        open.Add(edge.To);
                    }
                }
            }

            result.Add(goal);
            return result;
        }

        private bool PointClearsObstacles(Vector2 point, float minDist)
        {
            float rectangularPadding = Mathf.Max(0f, minDist - _targetObjectRadius);
            foreach (KeyValuePair<int, Transform> pair in _localTargetsById)
            {
                if (TryGetLocalRectangularObstacle(pair.Key, pair.Value, rectangularPadding, out RectObstacle2D rect))
                {
                    if (PointInsideRectObstacle(point, rect))
                        return false;
                    continue;
                }

                Vector3 pos = pair.Value.position;
                float dist = Vector2.Distance(point, new Vector2(pos.x, pos.z));
                if (dist < minDist)
                    return false;
            }
            return true;
        }

        private bool SegmentClearsObstacles(Vector2 a, Vector2 b, float minDist)
        {
            if (_localTargetsById.Count == 0)
                return true;

            const int samples = 30;
            for (int sample = 0; sample <= samples; sample++)
            {
                Vector2 point = Vector2.Lerp(a, b, sample / (float)samples);
                if (!PointClearsObstacles(point, minDist))
                    return false;
            }

            return true;
        }

        private Vector3 MapStartPosition(Vector3 senderHeadPos)
        {
            Vector3 offset = senderHeadPos - _senderRoomCenter;
            offset.y = 0f;

            float scaleRatio = _localRoomScale / Mathf.Max(_senderRoomScale, 1e-6f);
            Vector3 mapped = _localRoomCenter;
            mapped.x += offset.x * scaleRatio;
            mapped.z += offset.z * scaleRatio;
            mapped.y = 0f;
            return mapped;
        }

        private bool HasFloorReference()
        {
            return _hasLocalFloorHeight;
        }

        private bool TryGetFloorMarkerHeight(out float floorHeight)
        {
            floorHeight = _localFloorHeight;
            return _hasLocalFloorHeight;
        }

        private static bool TryComputeRoomMetrics(
            Dictionary<int, Transform> targets,
            out Vector3 center,
            out float scale,
            out float meanY)
        {
            Dictionary<int, Vector3> positions = new Dictionary<int, Vector3>();
            foreach (KeyValuePair<int, Transform> pair in targets)
            {
                if (pair.Value != null)
                    positions[pair.Key] = pair.Value.position;
            }
            return TryComputeRoomMetrics(positions, out center, out scale, out meanY);
        }

        private static bool TryComputeRoomMetrics(
            Dictionary<int, Vector3> positions,
            out Vector3 center,
            out float scale,
            out float meanY)
        {
            center = Vector3.zero;
            scale = 1f;
            meanY = 0f;

            if (positions == null || positions.Count == 0)
                return false;

            foreach (KeyValuePair<int, Vector3> pair in positions)
            {
                center += pair.Value;
                meanY += pair.Value.y;
            }

            center /= positions.Count;
            meanY /= positions.Count;

            float sumHoriz = 0f;
            foreach (KeyValuePair<int, Vector3> pair in positions)
            {
                Vector3 delta = pair.Value - center;
                delta.y = 0f;
                sumHoriz += HorizontalNorm(delta);
            }

            scale = Mathf.Max(sumHoriz / positions.Count, 1e-6f);
            center.y = meanY;
            return true;
        }

        private static int GetTopTargetId(float[] probs, List<int> ids)
        {
            if (probs == null || ids == null || probs.Length == 0 || ids.Count == 0)
                return -1;

            int best = 0;
            for (int i = 1; i < probs.Length && i < ids.Count; i++)
            {
                if (probs[i] > probs[best])
                    best = i;
            }
            return best < ids.Count ? ids[best] : -1;
        }

        private static void BlendProbArrays(float[] current, float[] target, float alpha)
        {
            if (current == null || target == null || current.Length != target.Length)
                return;

            for (int i = 0; i < current.Length; i++)
                current[i] = Mathf.Lerp(current[i], target[i], alpha);

            NormalizeProbArray(current);
        }

        private static void CopyArray(float[] source, float[] destination)
        {
            if (source == null || destination == null)
                return;

            int count = Mathf.Min(source.Length, destination.Length);
            for (int i = 0; i < count; i++)
                destination[i] = source[i];
        }

        private static void NormalizeProbArray(float[] probs)
        {
            if (probs == null || probs.Length == 0)
                return;

            float total = 0f;
            for (int i = 0; i < probs.Length; i++)
            {
                probs[i] = Mathf.Max(0f, probs[i]);
                total += probs[i];
            }

            if (total <= 1e-10f)
            {
                float uniform = 1f / probs.Length;
                for (int i = 0; i < probs.Length; i++)
                    probs[i] = uniform;
                return;
            }

            for (int i = 0; i < probs.Length; i++)
                probs[i] /= total;
        }

        private Material CreateAvatarMaterial()
        {
            Shader shader =
                Shader.Find("Universal Render Pipeline/Unlit") ??
                Shader.Find("Unlit/Color") ??
                Shader.Find("Sprites/Default") ??
                Shader.Find("Standard");

            Material material = new Material(shader);
            ApplyAvatarColor(material, _avatarColor);
            return material;
        }

        private static void ApplyAvatarColor(Material material, Color color)
        {
            if (material == null)
                return;

            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);

            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);

            if (material.HasProperty("_EmissionColor"))
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * 1.8f);
            }
        }

        private void UpdateDebugCsvRecordingGate()
        {
            if (_coordinator == null)
                _coordinator = FindFirstObjectByType<ChArUcoTrackingAppCoordinator>();

            bool shouldRecord = _coordinator != null && _coordinator.IsRecording;

            if (shouldRecord && !_debugCsvActive)
            {
                OpenDebugCsv();
                _debugCsvActive = true;
            }
            else if (!shouldRecord && _debugCsvActive)
            {
                CloseDebugCsv();
                _debugCsvActive = false;
            }
        }

        private void OpenDebugCsv()
        {
            if (_debugCsvWriter != null)
                return;

            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
            string deviceName = SanitizeFileNamePart(SystemInfo.deviceName);
            string suffix = Guid.NewGuid().ToString("N").Substring(0, 6);
            _debugCsvPath = Path.Combine(Application.persistentDataPath, $"RemoteAvatarDebug_{timestamp}_{deviceName}_{suffix}.csv");
            _debugCsvWriter = new StreamWriter(_debugCsvPath, false, Encoding.UTF8);
            _debugCsvWriter.WriteLine(BuildDebugCsvHeader());
            _debugCsvLinesSinceFlush = 0;

            Debug.Log($"[RemoteAvatar] Debug CSV logging to: {_debugCsvPath}");
        }

        private void CloseDebugCsv()
        {
            if (_debugCsvWriter == null)
                return;

            _debugCsvWriter.Flush();
            _debugCsvWriter.Close();
            _debugCsvWriter = null;
            _debugCsvLinesSinceFlush = 0;
        }

        private void LogMotionFrameRow(MotionFramePayload payload, PlayerRef sender)
        {
            WriteDebugCsvRow("motion_received", payload, sender, BuildRoomSummary(_lastRoom));
        }

        private void LogRoomInitRow(RoomInitPayload payload, PlayerRef sender)
        {
            WriteDebugCsvRow("room_init_received", _lastMotion, sender, BuildRoomSummary(payload));
        }

        private void LogAvatarStateRow()
        {
            WriteDebugCsvRow("avatar_state", _lastMotion, _lastMotionSender, BuildRoomSummary(_lastRoom));
        }

        private void WriteDebugCsvRow(
            string rowType,
            MotionFramePayload payload,
            PlayerRef sender,
            string roomSummary)
        {
            if (_debugCsvWriter == null)
                return;

            DateTimeOffset now = DateTimeOffset.UtcNow;
            long localUnixMs = now.ToUnixTimeMilliseconds();
            long payloadTimestampMs = payload != null ? payload.timestampMs : 0L;
            long payloadAgeMs = payload != null ? localUnixMs - payloadTimestampMs : 0L;

            var line = new StringBuilder(512);
            AppendCsvField(line, now.ToString("O", CultureInfo.InvariantCulture));
            AppendCsvField(line, localUnixMs.ToString(CultureInfo.InvariantCulture));
            AppendCsvField(line, Time.unscaledTime.ToString("F6", CultureInfo.InvariantCulture));
            AppendCsvField(line, rowType);
            AppendCsvField(line, sender.ToString());
            AppendCsvField(line, payload != null ? payloadTimestampMs.ToString(CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payloadAgeMs.ToString(CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, _status);
            AppendCsvField(line, _avatarInitialized ? "1" : "0");
            AppendCsvField(line, _committedTargetId.ToString(CultureInfo.InvariantCulture));
            AppendCsvField(line, payload != null ? payload.topTargetMarkerId.ToString(CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.idleProb.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.confidence.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.directedness.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.targetEntropy.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null && payload.walkGateOpen ? "1" : "0");
            AppendCsvField(line, payload != null ? payload.semanticTargetMarkerId.ToString(CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.remotePoseState.ToString(CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.remoteInteractionState.ToString(CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.interactionConfidence.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.headPosX.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.headPosY.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.headPosZ.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.headRotX.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.headRotY.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.headRotZ.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.headRotW.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.headLookYawDeg.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.headLookPitchDeg.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.headLookConfidence.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, _headLookIkActive ? "1" : "0");
            AppendCsvField(line, payload != null && payload.leftHandTracked ? "1" : "0");
            AppendCsvField(line, payload != null && payload.rightHandTracked ? "1" : "0");
            AppendCsvField(line, payload != null && payload.leftFingersTracked ? "1" : "0");
            AppendCsvField(line, payload != null && payload.rightFingersTracked ? "1" : "0");
            AppendCsvField(line, payload != null ? payload.leftThumbCurl.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.leftIndexCurl.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.leftMiddleCurl.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.leftRingCurl.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.leftPinkyCurl.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.rightThumbCurl.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.rightIndexCurl.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.rightMiddleCurl.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.rightRingCurl.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.rightPinkyCurl.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, _leftHandIkActive ? "1" : "0");
            AppendCsvField(line, _rightHandIkActive ? "1" : "0");
            AppendCsvField(line, payload != null ? payload.velX.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.velY.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.velZ.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.angVelX.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.angVelY.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, payload != null ? payload.angVelZ.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, BuildMarkerIdList(payload));
            AppendCsvField(line, BuildProbabilityList(payload));
            AppendCsvField(line, _avatarInitialized ? _avatarPosition.x.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, _avatarInitialized ? _avatarPosition.y.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, _avatarInitialized ? _avatarPosition.z.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, _avatarInitialized ? _avatarVelocity.x.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, _avatarInitialized ? _avatarVelocity.y.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, _avatarInitialized ? _avatarVelocity.z.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);

            // Avatar rotation
            AppendCsvField(line, _avatarInitialized ? _avatarRotation.x.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, _avatarInitialized ? _avatarRotation.y.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, _avatarInitialized ? _avatarRotation.z.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
            AppendCsvField(line, _avatarInitialized ? _avatarRotation.w.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);

            // Pose state and interaction
            AppendCsvField(line, ((int)_visualPoseState).ToString(CultureInfo.InvariantCulture));
            AppendCsvField(line, ((int)_remoteInteractionState).ToString(CultureInfo.InvariantCulture));

            // Body tracking flags
            AppendCsvField(line, payload != null && payload.armsTracked ? "1" : "0");
            AppendCsvField(line, payload != null && payload.spineTracked ? "1" : "0");
            AppendCsvField(line, payload != null && payload.legsTracked ? "1" : "0");

            // Body joint positions (raw from payload)
            AppendCsvF3(line, payload?.leftShoulderPosX); AppendCsvF3(line, payload?.leftShoulderPosY); AppendCsvF3(line, payload?.leftShoulderPosZ);
            AppendCsvF3(line, payload?.rightShoulderPosX); AppendCsvF3(line, payload?.rightShoulderPosY); AppendCsvF3(line, payload?.rightShoulderPosZ);
            AppendCsvF3(line, payload?.leftElbowPosX); AppendCsvF3(line, payload?.leftElbowPosY); AppendCsvF3(line, payload?.leftElbowPosZ);
            AppendCsvF3(line, payload?.rightElbowPosX); AppendCsvF3(line, payload?.rightElbowPosY); AppendCsvF3(line, payload?.rightElbowPosZ);
            AppendCsvF3(line, payload?.leftWristPosX); AppendCsvF3(line, payload?.leftWristPosY); AppendCsvF3(line, payload?.leftWristPosZ);
            AppendCsvF3(line, payload?.rightWristPosX); AppendCsvF3(line, payload?.rightWristPosY); AppendCsvF3(line, payload?.rightWristPosZ);
            AppendCsvF3(line, payload?.hipsPosX); AppendCsvF3(line, payload?.hipsPosY); AppendCsvF3(line, payload?.hipsPosZ);
            AppendCsvF3(line, payload?.spineLowerPosX); AppendCsvF3(line, payload?.spineLowerPosY); AppendCsvF3(line, payload?.spineLowerPosZ);
            AppendCsvF3(line, payload?.spineMiddlePosX); AppendCsvF3(line, payload?.spineMiddlePosY); AppendCsvF3(line, payload?.spineMiddlePosZ);
            AppendCsvF3(line, payload?.spineUpperPosX); AppendCsvF3(line, payload?.spineUpperPosY); AppendCsvF3(line, payload?.spineUpperPosZ);
            AppendCsvF3(line, payload?.neckPosX); AppendCsvF3(line, payload?.neckPosY); AppendCsvF3(line, payload?.neckPosZ);
            AppendCsvF3(line, payload?.leftUpperLegPosX); AppendCsvF3(line, payload?.leftUpperLegPosY); AppendCsvF3(line, payload?.leftUpperLegPosZ);
            AppendCsvF3(line, payload?.leftLowerLegPosX); AppendCsvF3(line, payload?.leftLowerLegPosY); AppendCsvF3(line, payload?.leftLowerLegPosZ);
            AppendCsvF3(line, payload?.leftFootPosX); AppendCsvF3(line, payload?.leftFootPosY); AppendCsvF3(line, payload?.leftFootPosZ);
            AppendCsvF3(line, payload?.rightUpperLegPosX); AppendCsvF3(line, payload?.rightUpperLegPosY); AppendCsvF3(line, payload?.rightUpperLegPosZ);
            AppendCsvF3(line, payload?.rightLowerLegPosX); AppendCsvF3(line, payload?.rightLowerLegPosY); AppendCsvF3(line, payload?.rightLowerLegPosZ);
            AppendCsvF3(line, payload?.rightFootPosX); AppendCsvF3(line, payload?.rightFootPosY); AppendCsvF3(line, payload?.rightFootPosZ);

            // IK smoothed state (world positions after smoothing)
            RemoteAvatarHumanoidLookAtIK ik = _headLookIk;
            AppendCsvF3(line, ik?.DebugSmoothedLeftArmWeight);
            AppendCsvF3(line, ik?.DebugSmoothedRightArmWeight);
            AppendCsvF3(line, ik?.DebugSmoothedSpineWeight);
            AppendCsvF3(line, ik?.DebugSmoothedLeftLegWeight);
            AppendCsvF3(line, ik?.DebugSmoothedRightLegWeight);
            AppendVec3(line, ik?.DebugSmoothedLeftWrist);
            AppendVec3(line, ik?.DebugSmoothedRightWrist);
            AppendVec3(line, ik?.DebugSmoothedLeftElbow);
            AppendVec3(line, ik?.DebugSmoothedRightElbow);

            // Body facing
            AppendCsvF3(line, payload?.bodyFacingYawDeg);
            AppendCsvF3(line, payload?.turnInPlaceConfidence);

            AppendCsvField(line, roomSummary);

            _debugCsvWriter.WriteLine(line.ToString());
            _debugCsvLinesSinceFlush++;
            if (_debugCsvLinesSinceFlush >= DebugCsvFlushInterval)
            {
                _debugCsvWriter.Flush();
                _debugCsvLinesSinceFlush = 0;
            }
        }

        private static string BuildDebugCsvHeader()
        {
            return string.Join(",",
                "LocalTimestampUtc",
                "LocalUnixMs",
                "RealtimeSinceStartup",
                "RowType",
                "SenderPlayer",
                "PayloadTimestampMs",
                "PayloadAgeMs",
                "Status",
                "AvatarInitialized",
                "CommittedTargetId",
                "TopTargetMarkerId",
                "IdleProb",
                "Confidence",
                "Directedness",
                "TargetEntropy",
                "WalkGateOpen",
                "SemanticTargetMarkerId",
                "RemotePoseState",
                "RemoteInteractionState",
                "InteractionConfidence",
                "HeadPosX",
                "HeadPosY",
                "HeadPosZ",
                "HeadRotX",
                "HeadRotY",
                "HeadRotZ",
                "HeadRotW",
                "HeadLookYawDeg",
                "HeadLookPitchDeg",
                "HeadLookConfidence",
                "HeadLookIkActive",
                "LeftHandTracked",
                "RightHandTracked",
                "LeftFingersTracked",
                "RightFingersTracked",
                "LeftThumbCurl",
                "LeftIndexCurl",
                "LeftMiddleCurl",
                "LeftRingCurl",
                "LeftPinkyCurl",
                "RightThumbCurl",
                "RightIndexCurl",
                "RightMiddleCurl",
                "RightRingCurl",
                "RightPinkyCurl",
                "LeftHandIkActive",
                "RightHandIkActive",
                "VelX",
                "VelY",
                "VelZ",
                "AngVelX",
                "AngVelY",
                "AngVelZ",
                "TargetMarkerIds",
                "TargetProbs",
                "AvatarPosX",
                "AvatarPosY",
                "AvatarPosZ",
                "AvatarVelX",
                "AvatarVelY",
                "AvatarVelZ",
                "AvatarRotX",
                "AvatarRotY",
                "AvatarRotZ",
                "AvatarRotW",
                "PoseState",
                "InteractionState",
                "ArmsTracked",
                "SpineTracked",
                "LegsTracked",
                "LeftShoulderX", "LeftShoulderY", "LeftShoulderZ",
                "RightShoulderX", "RightShoulderY", "RightShoulderZ",
                "LeftElbowX", "LeftElbowY", "LeftElbowZ",
                "RightElbowX", "RightElbowY", "RightElbowZ",
                "LeftWristX", "LeftWristY", "LeftWristZ",
                "RightWristX", "RightWristY", "RightWristZ",
                "HipsX", "HipsY", "HipsZ",
                "SpineLowerX", "SpineLowerY", "SpineLowerZ",
                "SpineMiddleX", "SpineMiddleY", "SpineMiddleZ",
                "SpineUpperX", "SpineUpperY", "SpineUpperZ",
                "NeckX", "NeckY", "NeckZ",
                "LeftUpperLegX", "LeftUpperLegY", "LeftUpperLegZ",
                "LeftLowerLegX", "LeftLowerLegY", "LeftLowerLegZ",
                "LeftFootX", "LeftFootY", "LeftFootZ",
                "RightUpperLegX", "RightUpperLegY", "RightUpperLegZ",
                "RightLowerLegX", "RightLowerLegY", "RightLowerLegZ",
                "RightFootX", "RightFootY", "RightFootZ",
                "IKSmoothedLeftArmWeight",
                "IKSmoothedRightArmWeight",
                "IKSmoothedSpineWeight",
                "IKSmoothedLeftLegWeight",
                "IKSmoothedRightLegWeight",
                "IKSmoothedLeftWristX", "IKSmoothedLeftWristY", "IKSmoothedLeftWristZ",
                "IKSmoothedRightWristX", "IKSmoothedRightWristY", "IKSmoothedRightWristZ",
                "IKSmoothedLeftElbowX", "IKSmoothedLeftElbowY", "IKSmoothedLeftElbowZ",
                "IKSmoothedRightElbowX", "IKSmoothedRightElbowY", "IKSmoothedRightElbowZ",
                "BodyFacingYawDeg",
                "TurnInPlaceConfidence",
                "RoomMarkerSummary");
        }

        private static string BuildMarkerIdList(MotionFramePayload payload)
        {
            if (payload?.targetMarkerIds == null || payload.targetMarkerIds.Length == 0)
                return string.Empty;

            return string.Join("|", payload.targetMarkerIds);
        }

        private static string BuildProbabilityList(MotionFramePayload payload)
        {
            if (payload?.targetProbs == null || payload.targetProbs.Length == 0)
                return string.Empty;

            string[] values = new string[payload.targetProbs.Length];
            for (int i = 0; i < payload.targetProbs.Length; i++)
                values[i] = payload.targetProbs[i].ToString("F6", CultureInfo.InvariantCulture);

            return string.Join("|", values);
        }

        private static string BuildRoomSummary(RoomInitPayload payload)
        {
            if (payload?.markers == null || payload.markers.Length == 0)
                return string.Empty;

            string[] entries = new string[payload.markers.Length];
            for (int i = 0; i < payload.markers.Length; i++)
            {
                MarkerData marker = payload.markers[i];
                if (marker == null)
                    continue;

                entries[i] = string.Format(
                    CultureInfo.InvariantCulture,
                    "M{0}({1:F3}|{2:F3}|{3:F3})",
                    marker.markerId,
                    marker.posX,
                    marker.posY,
                    marker.posZ);
            }

            return string.Join(";", entries);
        }

        private static void AppendCsvF3(StringBuilder builder, float? value)
        {
            AppendCsvField(builder, value.HasValue ? value.Value.ToString("F6", CultureInfo.InvariantCulture) : string.Empty);
        }

        private static void AppendVec3(StringBuilder builder, Vector3? value)
        {
            if (value.HasValue)
            {
                AppendCsvField(builder, value.Value.x.ToString("F6", CultureInfo.InvariantCulture));
                AppendCsvField(builder, value.Value.y.ToString("F6", CultureInfo.InvariantCulture));
                AppendCsvField(builder, value.Value.z.ToString("F6", CultureInfo.InvariantCulture));
            }
            else
            {
                AppendCsvField(builder, string.Empty);
                AppendCsvField(builder, string.Empty);
                AppendCsvField(builder, string.Empty);
            }
        }

        private static void AppendCsvField(StringBuilder builder, string value)
        {
            if (builder.Length > 0)
                builder.Append(',');

            if (string.IsNullOrEmpty(value))
                return;

            bool needsQuotes =
                value.IndexOf(',') >= 0 ||
                value.IndexOf('"') >= 0 ||
                value.IndexOf('\n') >= 0 ||
                value.IndexOf('\r') >= 0;

            if (!needsQuotes)
            {
                builder.Append(value);
                return;
            }

            builder.Append('"');
            builder.Append(value.Replace("\"", "\"\""));
            builder.Append('"');
        }

        private static string SanitizeFileNamePart(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "device";

            char[] invalidChars = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (Array.IndexOf(invalidChars, c) >= 0 || char.IsWhiteSpace(c))
                    builder.Append('_');
                else
                    builder.Append(c);
            }

            return builder.Length > 0 ? builder.ToString() : "device";
        }

        private static float AlphaFromTau(float dt, float tau)
        {
            tau = Mathf.Max(tau, 1e-6f);
            return Mathf.Clamp01(1f - Mathf.Exp(-Mathf.Max(dt, 1e-6f) / tau));
        }

        private static float AlphaForDt(float alphaRef, float dt, float refHz)
        {
            alphaRef = Mathf.Clamp(alphaRef, 1e-6f, 0.999999f);
            dt = Mathf.Max(dt, 1e-6f);
            float refDt = 1f / Mathf.Max(refHz, 1e-6f);
            float tau = -refDt / Mathf.Log(1f - alphaRef);
            return Mathf.Clamp01(1f - Mathf.Exp(-dt / Mathf.Max(tau, 1e-6f)));
        }

        private static float HorizontalNorm(Vector3 vec)
        {
            vec.y = 0f;
            return vec.magnitude;
        }

        private static Vector3 HorizontalOnly(Vector3 vec)
        {
            vec.y = 0f;
            return vec;
        }

        private static Vector3 HorizontalUnit(Vector3 vec)
        {
            vec.y = 0f;
            float mag = vec.magnitude;
            return mag > 1e-8f ? vec / mag : Vector3.zero;
        }
    }
}
#endif

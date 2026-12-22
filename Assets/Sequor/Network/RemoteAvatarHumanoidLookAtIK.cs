using UnityEngine;

namespace TryAR.Network
{
    [RequireComponent(typeof(Animator))]
    public sealed class RemoteAvatarHumanoidLookAtIK : MonoBehaviour
    {
        [SerializeField] private bool _headLookEnabled = true;
        [SerializeField] private float _headLookDistance = 3.0f;
        [SerializeField] private float _headLookSmoothSeconds = 0.12f;
        [SerializeField] private float _headLookMaxYaw = 65f;
        [SerializeField] private float _headLookMaxPitch = 35f;
        [SerializeField] [Range(0f, 1f)] private float _bodyWeight = 0f;
        [SerializeField] [Range(0f, 1f)] private float _headWeight = 0.75f;
        [SerializeField] [Range(0f, 1f)] private float _eyesWeight = 0f;
        [SerializeField] [Range(0f, 1f)] private float _clampWeight = 0.55f;
        [SerializeField] private bool _handIkEnabled = true;
        [SerializeField] private float _handIkSmoothSeconds = 0.08f;
        [SerializeField] [Range(0f, 1f)] private float _handPositionWeight = 1f;
        [SerializeField] [Range(0f, 1f)] private float _handRotationWeight = 0.25f;
        [SerializeField] private bool _handRotationEnabled = true;
        [SerializeField] private Vector3 _leftHandRotationOffsetEuler = Vector3.zero;
        [SerializeField] private Vector3 _rightHandRotationOffsetEuler = Vector3.zero;
        [SerializeField] [Range(0f, 1f)] private float _elbowHintWeight = 0.85f;
        [SerializeField] private float _elbowHintSideBias = 0.75f;
        [SerializeField] private float _elbowHintDownBias = 0.25f;
        [SerializeField] private float _elbowHintBackBias = 0.18f;
        [SerializeField] private float _elbowHintDistanceScale = 0.55f;
        [SerializeField] private float _armReachMultiplier = 1.05f;
        [SerializeField] private bool _bodyTrackedArmPoseEnabled = true;
        [SerializeField] [Range(0f, 1f)] private float _bodyTrackedArmPoseWeight = 1f;
        [SerializeField] private bool _retargetBodyTrackedArmsToAvatarScale = true;
        [SerializeField] private bool _holdLastBodyTrackedArmPoseOnLoss = true;
        [SerializeField] private float _bodyTrackedArmPoseHoldSeconds = 0.35f;
        [SerializeField] private float _bodyTrackedArmPoseFadeSeconds = 0.25f;
        [SerializeField] private float _bodyTrackedArmMaxFrameJump = 0.35f;
        [SerializeField] [Range(0f, 1f)] private float _bodyTrackedStraightArmExtensionStart = 0.93f;
        [SerializeField] [Range(0f, 1f)] private float _bodyTrackedStraightArmBlend = 0.85f;
        [SerializeField] [Range(0f, 1f)] private float _bodyTrackedStraightArmHintReduction = 0.75f;
        [SerializeField] private bool _sittingLapContactEnabled = true;
        [SerializeField] [Range(0f, 1f)] private float _sittingLapContactWeight = 0.8f;
        [SerializeField] private float _sittingLapContactMaxHorizontalDistance = 0.22f;
        [SerializeField] private float _sittingLapContactMaxVerticalGap = 0.24f;
        [SerializeField] private float _sittingLapContactYOffset = 0.035f;
        [SerializeField] private bool _bodyTrackedSpinePoseEnabled = false;
        [SerializeField] [Range(0f, 1f)] private float _bodyTrackedSpinePoseWeight = 0f;
        [SerializeField] private bool _bodyTrackedLegPoseEnabled = false;
        [SerializeField] [Range(0f, 1f)] private float _bodyTrackedLegPoseWeight = 0f;
        [SerializeField] private bool _fingerPoseEnabled = true;
        [SerializeField] private bool _deriveFingerCurlAxesFromAvatar = true;
        [SerializeField] private float _fingerPoseSmoothSeconds = 0.06f;
        [SerializeField] [Range(0f, 1f)] private float _fingerPoseWeight = 1f;
        [SerializeField] private float _fingerProximalCurlDegrees = 54f;
        [SerializeField] private float _fingerIntermediateCurlDegrees = 68f;
        [SerializeField] private float _fingerDistalCurlDegrees = 38f;
        [SerializeField] private float _thumbProximalCurlDegrees = 28f;
        [SerializeField] private float _thumbIntermediateCurlDegrees = 40f;
        [SerializeField] private float _thumbDistalCurlDegrees = 24f;
        [SerializeField] private float _leftFingerCurlSign = 1f;
        [SerializeField] private float _rightFingerCurlSign = 1f;

        private Animator _animator;
        private Quaternion _bodyWorldRotation = Quaternion.identity;
        private const int FingerCount = 5;
        private const int ThumbFinger = 0;
        private const int IndexFinger = 1;
        private const int MiddleFinger = 2;
        private const int RingFinger = 3;
        private const int PinkyFinger = 4;
        private float _targetYawDeg;
        private float _targetPitchDeg;
        private float _targetWeight;
        private bool _remoteSittingPose;
        private float _smoothedYawDeg;
        private float _smoothedPitchDeg;
        private float _smoothedWeight;
        private bool _initialized;
        private Vector3 _targetLeftHandPosition;
        private Vector3 _targetRightHandPosition;
        private Vector3 _smoothedLeftHandPosition;
        private Vector3 _smoothedRightHandPosition;
        private Quaternion _targetLeftHandRotation = Quaternion.identity;
        private Quaternion _targetRightHandRotation = Quaternion.identity;
        private Quaternion _smoothedLeftHandRotation = Quaternion.identity;
        private Quaternion _smoothedRightHandRotation = Quaternion.identity;
        private float _targetLeftHandWeight;
        private float _targetRightHandWeight;
        private float _smoothedLeftHandWeight;
        private float _smoothedRightHandWeight;
        private Vector3 _measuredLeftElbowWorld;
        private Vector3 _measuredRightElbowWorld;
        private bool _hasMeasuredLeftElbow;
        private bool _hasMeasuredRightElbow;
        private Vector3 _targetLeftShoulderWorld;
        private Vector3 _targetLeftElbowWorld;
        private Vector3 _targetLeftWristWorld;
        private Vector3 _targetRightShoulderWorld;
        private Vector3 _targetRightElbowWorld;
        private Vector3 _targetRightWristWorld;
        private Vector3 _smoothedLeftShoulderWorld;
        private Vector3 _smoothedLeftElbowWorld;
        private Vector3 _smoothedLeftWristWorld;
        private Vector3 _smoothedRightShoulderWorld;
        private Vector3 _smoothedRightElbowWorld;
        private Vector3 _smoothedRightWristWorld;
        private float _targetLeftArmPoseWeight;
        private float _targetRightArmPoseWeight;
        private float _smoothedLeftArmPoseWeight;
        private float _smoothedRightArmPoseWeight;
        private float _lastLeftArmPoseTrackedTime = float.NegativeInfinity;
        private float _lastRightArmPoseTrackedTime = float.NegativeInfinity;
        private bool _hasLastLeftArmPose;
        private bool _hasLastRightArmPose;
        private readonly float[] _targetLeftFingerCurls = new float[FingerCount];
        private readonly float[] _targetRightFingerCurls = new float[FingerCount];
        private readonly float[] _smoothedLeftFingerCurls = new float[FingerCount];
        private readonly float[] _smoothedRightFingerCurls = new float[FingerCount];
        private float _targetLeftFingerWeight;
        private float _targetRightFingerWeight;
        private float _smoothedLeftFingerWeight;
        private float _smoothedRightFingerWeight;
        private FingerChain[] _leftFingerChains;
        private FingerChain[] _rightFingerChains;
        private bool _fingerChainsCached;

        // Spine body tracking
        private Vector3 _targetHipsWorld;
        private Vector3 _targetSpineLowerWorld;
        private Vector3 _targetSpineMiddleWorld;
        private Vector3 _targetSpineUpperWorld;
        private Vector3 _targetNeckWorld;
        private Vector3 _smoothedHipsWorld;
        private Vector3 _smoothedSpineLowerWorld;
        private Vector3 _smoothedSpineMiddleWorld;
        private Vector3 _smoothedSpineUpperWorld;
        private Vector3 _smoothedNeckWorld;
        private float _targetSpinePoseWeight;
        private float _smoothedSpinePoseWeight;

        // Leg body tracking
        private Vector3 _targetLeftUpperLegWorld;
        private Vector3 _targetLeftLowerLegWorld;
        private Vector3 _targetLeftFootWorld;
        private Vector3 _targetRightUpperLegWorld;
        private Vector3 _targetRightLowerLegWorld;
        private Vector3 _targetRightFootWorld;
        private Vector3 _smoothedLeftUpperLegWorld;
        private Vector3 _smoothedLeftLowerLegWorld;
        private Vector3 _smoothedLeftFootWorld;
        private Vector3 _smoothedRightUpperLegWorld;
        private Vector3 _smoothedRightLowerLegWorld;
        private Vector3 _smoothedRightFootWorld;
        private float _targetLeftLegPoseWeight;
        private float _targetRightLegPoseWeight;
        private float _smoothedLeftLegPoseWeight;
        private float _smoothedRightLegPoseWeight;

        public bool IsActive => _headLookEnabled &&
                                _animator != null &&
                                _animator.isHuman &&
                                _smoothedWeight > 0.001f;
        public bool IsLeftHandActive => _handIkEnabled &&
                                        _animator != null &&
                                        _animator.isHuman &&
                                        _smoothedLeftHandWeight > 0.001f;
        public bool IsRightHandActive => _handIkEnabled &&
                                         _animator != null &&
                                         _animator.isHuman &&
                                         _smoothedRightHandWeight > 0.001f;
        public bool IsLeftFingerPoseActive => _fingerPoseEnabled &&
                                              _smoothedLeftFingerWeight > 0.001f &&
                                              HasAnyFingerChain(true);
        public bool IsRightFingerPoseActive => _fingerPoseEnabled &&
                                               _smoothedRightFingerWeight > 0.001f &&
                                               HasAnyFingerChain(false);

        // Debug accessors
        public float DebugSmoothedLeftArmWeight => _smoothedLeftArmPoseWeight;
        public float DebugSmoothedRightArmWeight => _smoothedRightArmPoseWeight;
        public float DebugSmoothedSpineWeight => _smoothedSpinePoseWeight;
        public float DebugSmoothedLeftLegWeight => _smoothedLeftLegPoseWeight;
        public float DebugSmoothedRightLegWeight => _smoothedRightLegPoseWeight;
        public Vector3 DebugSmoothedLeftWrist => _smoothedLeftWristWorld;
        public Vector3 DebugSmoothedRightWrist => _smoothedRightWristWorld;
        public Vector3 DebugSmoothedLeftElbow => _smoothedLeftElbowWorld;
        public Vector3 DebugSmoothedRightElbow => _smoothedRightElbowWorld;
        public Vector3 DebugSmoothedLeftShoulder => _smoothedLeftShoulderWorld;
        public Vector3 DebugSmoothedRightShoulder => _smoothedRightShoulderWorld;

        private void Awake()
        {
            _animator = GetComponent<Animator>();
            CacheFingerChains();
        }

        public void SetRemoteHeadLook(float yawDeg, float pitchDeg, float confidence, Quaternion bodyWorldRotation)
        {
            _bodyWorldRotation = bodyWorldRotation;
            _targetYawDeg = Mathf.Clamp(yawDeg, -_headLookMaxYaw, _headLookMaxYaw);
            _targetPitchDeg = Mathf.Clamp(pitchDeg, -_headLookMaxPitch, _headLookMaxPitch);
            _targetWeight = _headLookEnabled && _animator != null && _animator.isHuman
                ? Mathf.Clamp01(confidence)
                : 0f;
        }

        public void SetRemoteSittingPose(bool sitting)
        {
            _remoteSittingPose = sitting;
        }

        public void SetRemoteHandTarget(
            bool left,
            Vector3 worldPosition,
            Quaternion worldRotation,
            bool tracked,
            float confidence = 1f)
        {
            float targetWeight = _handIkEnabled && tracked && _animator != null && _animator.isHuman
                ? Mathf.Clamp01(confidence)
                : 0f;

            if (left)
            {
                _targetLeftHandPosition = worldPosition;
                _targetLeftHandRotation = ApplyHandRotationOffset(worldRotation, true);
                _targetLeftHandWeight = targetWeight;
            }
            else
            {
                _targetRightHandPosition = worldPosition;
                _targetRightHandRotation = ApplyHandRotationOffset(worldRotation, false);
                _targetRightHandWeight = targetWeight;
            }
        }

        public void SetRemoteElbowMeasured(bool left, Vector3 worldPosition, bool valid = true)
        {
            if (left)
            {
                _measuredLeftElbowWorld = worldPosition;
                _hasMeasuredLeftElbow = valid;
            }
            else
            {
                _measuredRightElbowWorld = worldPosition;
                _hasMeasuredRightElbow = valid;
            }
        }

        public void SetRemoteArmJoints(
            bool left,
            Vector3 shoulderWorld,
            Vector3 elbowWorld,
            Vector3 wristWorld,
            bool tracked = true,
            float confidence = 1f)
        {
            if (left)
            {
                ResolveBodyTrackedArmTarget(
                    shoulderWorld,
                    elbowWorld,
                    wristWorld,
                    tracked,
                    confidence,
                    ref _targetLeftShoulderWorld,
                    ref _targetLeftElbowWorld,
                    ref _targetLeftWristWorld,
                    ref _targetLeftArmPoseWeight,
                    ref _lastLeftArmPoseTrackedTime,
                    ref _hasLastLeftArmPose);
            }
            else
            {
                ResolveBodyTrackedArmTarget(
                    shoulderWorld,
                    elbowWorld,
                    wristWorld,
                    tracked,
                    confidence,
                    ref _targetRightShoulderWorld,
                    ref _targetRightElbowWorld,
                    ref _targetRightWristWorld,
                    ref _targetRightArmPoseWeight,
                    ref _lastRightArmPoseTrackedTime,
                    ref _hasLastRightArmPose);
            }
        }

        public void SetRemoteFingerPose(
            bool left,
            bool tracked,
            float thumbCurl,
            float indexCurl,
            float middleCurl,
            float ringCurl,
            float pinkyCurl,
            float confidence = 1f)
        {
            float targetWeight = _fingerPoseEnabled && tracked && HasAnyFingerChain(left)
                ? Mathf.Clamp01(confidence)
                : 0f;
            float[] target = left ? _targetLeftFingerCurls : _targetRightFingerCurls;
            target[ThumbFinger] = Mathf.Clamp01(thumbCurl);
            target[IndexFinger] = Mathf.Clamp01(indexCurl);
            target[MiddleFinger] = Mathf.Clamp01(middleCurl);
            target[RingFinger] = Mathf.Clamp01(ringCurl);
            target[PinkyFinger] = Mathf.Clamp01(pinkyCurl);

            if (left)
                _targetLeftFingerWeight = targetWeight;
            else
                _targetRightFingerWeight = targetWeight;
        }

        public void SetRemoteSpineJoints(
            Vector3 hipsWorld,
            Vector3 spineLowerWorld,
            Vector3 spineMiddleWorld,
            Vector3 spineUpperWorld,
            Vector3 neckWorld,
            bool tracked = true,
            float confidence = 1f)
        {
            float targetWeight = _bodyTrackedSpinePoseEnabled && tracked && _animator != null && _animator.isHuman
                ? Mathf.Clamp01(confidence)
                : 0f;

            _targetHipsWorld = hipsWorld;
            _targetSpineLowerWorld = spineLowerWorld;
            _targetSpineMiddleWorld = spineMiddleWorld;
            _targetSpineUpperWorld = spineUpperWorld;
            _targetNeckWorld = neckWorld;
            _targetSpinePoseWeight = targetWeight;
        }

        public void SetRemoteLegJoints(
            bool left,
            Vector3 upperLegWorld,
            Vector3 lowerLegWorld,
            Vector3 footWorld,
            bool tracked = true,
            float confidence = 1f)
        {
            float targetWeight = _bodyTrackedLegPoseEnabled && tracked && _animator != null && _animator.isHuman
                ? Mathf.Clamp01(confidence)
                : 0f;

            if (left)
            {
                _targetLeftUpperLegWorld = upperLegWorld;
                _targetLeftLowerLegWorld = lowerLegWorld;
                _targetLeftFootWorld = footWorld;
                _targetLeftLegPoseWeight = targetWeight;
            }
            else
            {
                _targetRightUpperLegWorld = upperLegWorld;
                _targetRightLowerLegWorld = lowerLegWorld;
                _targetRightFootWorld = footWorld;
                _targetRightLegPoseWeight = targetWeight;
            }
        }

        private void Update()
        {
            if (!_initialized)
            {
                _smoothedYawDeg = _targetYawDeg;
                _smoothedPitchDeg = _targetPitchDeg;
                _smoothedWeight = _targetWeight;
                _smoothedLeftHandPosition = _targetLeftHandPosition;
                _smoothedRightHandPosition = _targetRightHandPosition;
                _smoothedLeftHandRotation = _targetLeftHandRotation;
                _smoothedRightHandRotation = _targetRightHandRotation;
                _smoothedLeftHandWeight = _targetLeftHandWeight;
                _smoothedRightHandWeight = _targetRightHandWeight;
                _smoothedLeftShoulderWorld = _targetLeftShoulderWorld;
                _smoothedLeftElbowWorld = _targetLeftElbowWorld;
                _smoothedLeftWristWorld = _targetLeftWristWorld;
                _smoothedRightShoulderWorld = _targetRightShoulderWorld;
                _smoothedRightElbowWorld = _targetRightElbowWorld;
                _smoothedRightWristWorld = _targetRightWristWorld;
                _smoothedLeftArmPoseWeight = _targetLeftArmPoseWeight;
                _smoothedRightArmPoseWeight = _targetRightArmPoseWeight;
                CopyFingerCurls(_targetLeftFingerCurls, _smoothedLeftFingerCurls);
                CopyFingerCurls(_targetRightFingerCurls, _smoothedRightFingerCurls);
                _smoothedLeftFingerWeight = _targetLeftFingerWeight;
                _smoothedRightFingerWeight = _targetRightFingerWeight;
                _smoothedHipsWorld = _targetHipsWorld;
                _smoothedSpineLowerWorld = _targetSpineLowerWorld;
                _smoothedSpineMiddleWorld = _targetSpineMiddleWorld;
                _smoothedSpineUpperWorld = _targetSpineUpperWorld;
                _smoothedNeckWorld = _targetNeckWorld;
                _smoothedSpinePoseWeight = _targetSpinePoseWeight;
                _smoothedLeftUpperLegWorld = _targetLeftUpperLegWorld;
                _smoothedLeftLowerLegWorld = _targetLeftLowerLegWorld;
                _smoothedLeftFootWorld = _targetLeftFootWorld;
                _smoothedRightUpperLegWorld = _targetRightUpperLegWorld;
                _smoothedRightLowerLegWorld = _targetRightLowerLegWorld;
                _smoothedRightFootWorld = _targetRightFootWorld;
                _smoothedLeftLegPoseWeight = _targetLeftLegPoseWeight;
                _smoothedRightLegPoseWeight = _targetRightLegPoseWeight;
                _initialized = true;
                return;
            }

            float alpha = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(_headLookSmoothSeconds, 1e-6f));
            _smoothedYawDeg += Mathf.DeltaAngle(_smoothedYawDeg, _targetYawDeg) * alpha;
            _smoothedPitchDeg = Mathf.Lerp(_smoothedPitchDeg, _targetPitchDeg, alpha);
            _smoothedWeight = Mathf.Lerp(_smoothedWeight, _targetWeight, alpha);

            float handAlpha = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(_handIkSmoothSeconds, 1e-6f));
            SmoothHand(
                _targetLeftHandPosition,
                _targetLeftHandRotation,
                _targetLeftHandWeight,
                ref _smoothedLeftHandPosition,
                ref _smoothedLeftHandRotation,
                ref _smoothedLeftHandWeight,
                handAlpha);
            SmoothHand(
                _targetRightHandPosition,
                _targetRightHandRotation,
                _targetRightHandWeight,
                ref _smoothedRightHandPosition,
                ref _smoothedRightHandRotation,
                ref _smoothedRightHandWeight,
                handAlpha);
            SmoothArmPose(
                _targetLeftShoulderWorld,
                _targetLeftElbowWorld,
                _targetLeftWristWorld,
                _targetLeftArmPoseWeight,
                ref _smoothedLeftShoulderWorld,
                ref _smoothedLeftElbowWorld,
                ref _smoothedLeftWristWorld,
                ref _smoothedLeftArmPoseWeight,
                handAlpha);
            SmoothArmPose(
                _targetRightShoulderWorld,
                _targetRightElbowWorld,
                _targetRightWristWorld,
                _targetRightArmPoseWeight,
                ref _smoothedRightShoulderWorld,
                ref _smoothedRightElbowWorld,
                ref _smoothedRightWristWorld,
                ref _smoothedRightArmPoseWeight,
                handAlpha);

            float fingerAlpha = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(_fingerPoseSmoothSeconds, 1e-6f));
            SmoothFingerPose(
                _targetLeftFingerCurls,
                _targetLeftFingerWeight,
                _smoothedLeftFingerCurls,
                ref _smoothedLeftFingerWeight,
                fingerAlpha);
            SmoothFingerPose(
                _targetRightFingerCurls,
                _targetRightFingerWeight,
                _smoothedRightFingerCurls,
                ref _smoothedRightFingerWeight,
                fingerAlpha);

            // Smooth spine joints
            SmoothChain5(
                _targetHipsWorld, _targetSpineLowerWorld, _targetSpineMiddleWorld, _targetSpineUpperWorld, _targetNeckWorld,
                _targetSpinePoseWeight,
                ref _smoothedHipsWorld, ref _smoothedSpineLowerWorld, ref _smoothedSpineMiddleWorld, ref _smoothedSpineUpperWorld, ref _smoothedNeckWorld,
                ref _smoothedSpinePoseWeight,
                handAlpha);

            // Smooth leg joints
            SmoothLegPose(
                _targetLeftUpperLegWorld, _targetLeftLowerLegWorld, _targetLeftFootWorld,
                _targetLeftLegPoseWeight,
                ref _smoothedLeftUpperLegWorld, ref _smoothedLeftLowerLegWorld, ref _smoothedLeftFootWorld,
                ref _smoothedLeftLegPoseWeight,
                handAlpha);
            SmoothLegPose(
                _targetRightUpperLegWorld, _targetRightLowerLegWorld, _targetRightFootWorld,
                _targetRightLegPoseWeight,
                ref _smoothedRightUpperLegWorld, ref _smoothedRightLowerLegWorld, ref _smoothedRightFootWorld,
                ref _smoothedRightLegPoseWeight,
                handAlpha);
        }

        private void OnAnimatorIK(int layerIndex)
        {
            if (_animator == null || !_animator.isHuman)
                return;

            ApplyHeadLook();
            ApplyHandIK(
                AvatarIKGoal.LeftHand,
                _smoothedLeftHandPosition,
                _smoothedLeftHandRotation,
                _smoothedLeftHandWeight);
            ApplyHandIK(
                AvatarIKGoal.RightHand,
                _smoothedRightHandPosition,
                _smoothedRightHandRotation,
                _smoothedRightHandWeight);
        }

        private void LateUpdate()
        {
            ApplyBodyTrackedSpinePose();
            ApplyBodyTrackedLegPose(true);
            ApplyBodyTrackedLegPose(false);
            ApplyFingerPose(true);
            ApplyFingerPose(false);
        }

        private void ApplyHeadLook()
        {
            if (!_headLookEnabled || _smoothedWeight <= 0.001f)
            {
                _animator.SetLookAtWeight(0f);
                return;
            }

            Transform head = _animator.GetBoneTransform(HumanBodyBones.Head);
            if (head == null)
            {
                _animator.SetLookAtWeight(0f);
                return;
            }

            Vector3 lookDirection = BuildLookDirection();
            _animator.SetLookAtWeight(
                _smoothedWeight,
                _bodyWeight,
                _headWeight,
                _eyesWeight,
                _clampWeight);
            _animator.SetLookAtPosition(head.position + lookDirection * Mathf.Max(_headLookDistance, 0.1f));
        }

        private void ApplyHandIK(
            AvatarIKGoal goal,
            Vector3 position,
            Quaternion rotation,
            float weight)
        {
            AvatarIKHint hint = ElbowHintForGoal(goal);
            bool left = goal == AvatarIKGoal.LeftHand;

            // Body tracking path: use measured wrist as IK target, elbow as IK hint.
            // Must check before the fallback hand-position gate: body tracking owns
            // wrist/elbow placement, while hand tracking can still supply palm rotation.
            if (HasBodyTrackedArmPose(goal))
            {
                float bodyWeight = Mathf.Clamp01(
                    (left ? _smoothedLeftArmPoseWeight : _smoothedRightArmPoseWeight) *
                    _bodyTrackedArmPoseWeight);

                Vector3 wristWorld = left ? _smoothedLeftWristWorld : _smoothedRightWristWorld;
                Vector3 elbowWorld = left ? _smoothedLeftElbowWorld : _smoothedRightElbowWorld;
                if (_retargetBodyTrackedArmsToAvatarScale &&
                    TryBuildAvatarScaledBodyArmPose(goal, out Vector3 scaledElbowWorld, out Vector3 scaledWristWorld))
                {
                    elbowWorld = scaledElbowWorld;
                    wristWorld = scaledWristWorld;
                }
                if (TryApplySittingLapContact(goal, wristWorld, out Vector3 lapContactWristWorld))
                    wristWorld = lapContactWristWorld;

                float posWeight = bodyWeight * _handPositionWeight;
                float hintWeight = bodyWeight * _elbowHintWeight;
                float straightFactor = ComputeBodyTrackedStraightArmFactor(left);
                hintWeight *= 1f - straightFactor * Mathf.Clamp01(_bodyTrackedStraightArmHintReduction);
                float bodyRotationWeight = _handRotationEnabled
                    ? Mathf.Clamp01(weight * _handRotationWeight)
                    : 0f;

                _animator.SetIKPositionWeight(goal, posWeight);
                _animator.SetIKRotationWeight(goal, bodyRotationWeight);
                _animator.SetIKHintPositionWeight(hint, Mathf.Clamp01(hintWeight));
                _animator.SetIKHintPosition(hint, elbowWorld);
                _animator.SetIKPosition(goal, wristWorld);
                if (bodyRotationWeight > 0.001f)
                    _animator.SetIKRotation(goal, rotation);
                return;
            }

            if (!_handIkEnabled || weight <= 0.001f)
            {
                _animator.SetIKPositionWeight(goal, 0f);
                _animator.SetIKRotationWeight(goal, 0f);
                _animator.SetIKHintPositionWeight(hint, 0f);
                return;
            }

            // Hand tracking / fallback path
            Vector3 clampedPosition = ClampHandTargetToArmReach(goal, position);
            bool targetWasClamped = (clampedPosition - position).sqrMagnitude > 0.000001f;
            float positionWeight = weight * _handPositionWeight;
            float rotationWeight = _handRotationEnabled
                ? weight * _handRotationWeight * (targetWasClamped ? 0.25f : 1f)
                : 0f;

            bool hasMeasuredElbow = left ? _hasMeasuredLeftElbow : _hasMeasuredRightElbow;
            Vector3 elbowHintPos;
            float fallbackHintWeight;

            if (hasMeasuredElbow)
            {
                elbowHintPos = left ? _measuredLeftElbowWorld : _measuredRightElbowWorld;
                fallbackHintWeight = weight * _elbowHintWeight;
            }
            else
            {
                elbowHintPos = BuildElbowHint(goal, clampedPosition);
                float extensionRatio = ComputeArmExtensionRatio(goal, clampedPosition);
                fallbackHintWeight = weight * _elbowHintWeight * (1f - extensionRatio * 0.88f);
            }

            _animator.SetIKPositionWeight(goal, positionWeight);
            _animator.SetIKRotationWeight(goal, rotationWeight);
            _animator.SetIKHintPositionWeight(hint, Mathf.Clamp01(fallbackHintWeight));
            _animator.SetIKHintPosition(hint, elbowHintPos);
            _animator.SetIKPosition(goal, clampedPosition);
            _animator.SetIKRotation(goal, rotation);
        }

        private bool HasBodyTrackedArmPose(AvatarIKGoal goal)
        {
            if (!_bodyTrackedArmPoseEnabled || _animator == null || !_animator.isHuman)
                return false;

            float weight = goal == AvatarIKGoal.LeftHand
                ? _smoothedLeftArmPoseWeight
                : _smoothedRightArmPoseWeight;
            return weight * _bodyTrackedArmPoseWeight > 0.001f;
        }

        private void ResolveBodyTrackedArmTarget(
            Vector3 shoulderWorld,
            Vector3 elbowWorld,
            Vector3 wristWorld,
            bool tracked,
            float confidence,
            ref Vector3 targetShoulder,
            ref Vector3 targetElbow,
            ref Vector3 targetWrist,
            ref float targetWeight,
            ref float lastTrackedTime,
            ref bool hasLastPose)
        {
            bool canUseLivePose = _bodyTrackedArmPoseEnabled &&
                                  tracked &&
                                  _animator != null &&
                                  _animator.isHuman &&
                                  IsUsableIncomingArmPose(
                                      shoulderWorld,
                                      elbowWorld,
                                      wristWorld,
                                      targetWrist,
                                      hasLastPose,
                                      lastTrackedTime);

            if (canUseLivePose)
            {
                targetShoulder = shoulderWorld;
                targetElbow = elbowWorld;
                targetWrist = wristWorld;
                targetWeight = Mathf.Clamp01(confidence);
                lastTrackedTime = Time.unscaledTime;
                hasLastPose = true;
                return;
            }

            if (TryGetHeldBodyTrackedArmWeight(lastTrackedTime, hasLastPose, out float heldWeight))
            {
                targetWeight = heldWeight;
                return;
            }

            targetWeight = 0f;
        }

        private bool IsUsableIncomingArmPose(
            Vector3 shoulderWorld,
            Vector3 elbowWorld,
            Vector3 wristWorld,
            Vector3 previousWristWorld,
            bool hasPreviousPose,
            float lastTrackedTime)
        {
            Vector3 upper = elbowWorld - shoulderWorld;
            Vector3 lower = wristWorld - elbowWorld;
            if (!IsUsableArmSegment(upper) || !IsUsableArmSegment(lower))
                return false;

            float maxFrameJump = Mathf.Max(_bodyTrackedArmMaxFrameJump, 0f);
            if (maxFrameJump <= 0f || !hasPreviousPose)
                return true;

            float age = Time.unscaledTime - lastTrackedTime;
            if (age > 0.2f)
                return true;

            return Vector3.Distance(previousWristWorld, wristWorld) <= maxFrameJump;
        }

        private bool TryGetHeldBodyTrackedArmWeight(
            float lastTrackedTime,
            bool hasLastPose,
            out float heldWeight)
        {
            heldWeight = 0f;
            if (!_bodyTrackedArmPoseEnabled || !_holdLastBodyTrackedArmPoseOnLoss || !hasLastPose)
                return false;

            float age = Time.unscaledTime - lastTrackedTime;
            float holdSeconds = Mathf.Max(_bodyTrackedArmPoseHoldSeconds, 0f);
            if (age <= holdSeconds)
            {
                heldWeight = 1f;
                return true;
            }

            float fadeSeconds = Mathf.Max(_bodyTrackedArmPoseFadeSeconds, 0f);
            if (fadeSeconds <= 1e-6f || age > holdSeconds + fadeSeconds)
                return false;

            heldWeight = 1f - Mathf.Clamp01((age - holdSeconds) / fadeSeconds);
            return heldWeight > 0.001f;
        }

        private bool TryApplySittingLapContact(
            AvatarIKGoal goal,
            Vector3 wristWorld,
            out Vector3 adjustedWristWorld)
        {
            adjustedWristWorld = wristWorld;
            if (!_sittingLapContactEnabled ||
                !_remoteSittingPose ||
                _animator == null ||
                !_animator.isHuman)
            {
                return false;
            }

            bool left = goal == AvatarIKGoal.LeftHand;
            Transform upperLeg = _animator.GetBoneTransform(left
                ? HumanBodyBones.LeftUpperLeg
                : HumanBodyBones.RightUpperLeg);
            Transform lowerLeg = _animator.GetBoneTransform(left
                ? HumanBodyBones.LeftLowerLeg
                : HumanBodyBones.RightLowerLeg);
            if (upperLeg == null || lowerLeg == null)
                return false;

            Vector3 thighPoint = ClosestPointOnSegment(upperLeg.position, lowerLeg.position, wristWorld);
            Vector3 horizontalDelta = wristWorld - thighPoint;
            horizontalDelta.y = 0f;
            float horizontalDistance = horizontalDelta.magnitude;
            float verticalGap = wristWorld.y - thighPoint.y;
            if (horizontalDistance > Mathf.Max(_sittingLapContactMaxHorizontalDistance, 0.01f) ||
                verticalGap < 0f ||
                verticalGap > Mathf.Max(_sittingLapContactMaxVerticalGap, 0.01f))
            {
                return false;
            }

            float weight = Mathf.Clamp01(_sittingLapContactWeight);
            Vector3 target = wristWorld;
            target.x = Mathf.Lerp(wristWorld.x, thighPoint.x, weight * 0.25f);
            target.y = Mathf.Lerp(wristWorld.y, thighPoint.y + _sittingLapContactYOffset, weight);
            target.z = Mathf.Lerp(wristWorld.z, thighPoint.z, weight * 0.25f);
            adjustedWristWorld = target;
            return true;
        }

        private static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 point)
        {
            Vector3 segment = b - a;
            float sqrLength = segment.sqrMagnitude;
            if (sqrLength <= 1e-8f)
                return a;

            float t = Vector3.Dot(point - a, segment) / sqrLength;
            return a + segment * Mathf.Clamp01(t);
        }

        private bool TryBuildAvatarScaledBodyArmPose(
            AvatarIKGoal goal,
            out Vector3 elbowWorld,
            out Vector3 wristWorld)
        {
            elbowWorld = Vector3.zero;
            wristWorld = Vector3.zero;

            bool left = goal == AvatarIKGoal.LeftHand;
            Transform upper = _animator.GetBoneTransform(left
                ? HumanBodyBones.LeftUpperArm
                : HumanBodyBones.RightUpperArm);
            Transform lower = _animator.GetBoneTransform(left
                ? HumanBodyBones.LeftLowerArm
                : HumanBodyBones.RightLowerArm);
            Transform hand = _animator.GetBoneTransform(left
                ? HumanBodyBones.LeftHand
                : HumanBodyBones.RightHand);
            if (upper == null || lower == null || hand == null)
                return false;

            Vector3 measuredShoulder = left ? _smoothedLeftShoulderWorld : _smoothedRightShoulderWorld;
            Vector3 measuredElbow = left ? _smoothedLeftElbowWorld : _smoothedRightElbowWorld;
            Vector3 measuredWrist = left ? _smoothedLeftWristWorld : _smoothedRightWristWorld;
            Vector3 measuredUpper = measuredElbow - measuredShoulder;
            Vector3 measuredLower = measuredWrist - measuredElbow;
            Vector3 measuredReach = measuredWrist - measuredShoulder;
            if (!IsUsableArmSegment(measuredUpper) || !IsUsableArmSegment(measuredLower))
                return false;

            float avatarUpperLength = Vector3.Distance(upper.position, lower.position);
            float avatarLowerLength = Vector3.Distance(lower.position, hand.position);
            if (avatarUpperLength <= 0.02f || avatarLowerLength <= 0.02f)
                return false;

            float reachScale = Mathf.Clamp(_armReachMultiplier, 0.5f, 1.15f);
            elbowWorld = upper.position + measuredUpper.normalized * avatarUpperLength * reachScale;
            wristWorld = elbowWorld + measuredLower.normalized * avatarLowerLength * reachScale;

            if (measuredReach.sqrMagnitude > 1e-8f)
            {
                float straightFactor = ComputeStraightArmFactor(
                    measuredReach.magnitude,
                    measuredUpper.magnitude + measuredLower.magnitude);
                if (straightFactor > 0.001f)
                {
                    Vector3 reachDirection = measuredReach.normalized;
                    Vector3 straightElbowWorld = upper.position + reachDirection * avatarUpperLength * reachScale;
                    Vector3 straightWristWorld = upper.position +
                                                 reachDirection * (avatarUpperLength + avatarLowerLength) * reachScale;
                    elbowWorld = Vector3.Lerp(elbowWorld, straightElbowWorld, straightFactor);
                    wristWorld = Vector3.Lerp(wristWorld, straightWristWorld, straightFactor);
                }
            }

            return true;
        }

        private static bool IsUsableArmSegment(Vector3 segment)
        {
            float length = segment.magnitude;
            return length >= 0.05f && length <= 0.75f;
        }

        private float ComputeBodyTrackedStraightArmFactor(bool left)
        {
            Vector3 shoulder = left ? _smoothedLeftShoulderWorld : _smoothedRightShoulderWorld;
            Vector3 elbow = left ? _smoothedLeftElbowWorld : _smoothedRightElbowWorld;
            Vector3 wrist = left ? _smoothedLeftWristWorld : _smoothedRightWristWorld;
            Vector3 upper = elbow - shoulder;
            Vector3 lower = wrist - elbow;
            Vector3 reach = wrist - shoulder;
            if (!IsUsableArmSegment(upper) || !IsUsableArmSegment(lower) || reach.sqrMagnitude <= 1e-8f)
                return 0f;

            return ComputeStraightArmFactor(reach.magnitude, upper.magnitude + lower.magnitude);
        }

        private float ComputeStraightArmFactor(float reachLength, float totalSegmentLength)
        {
            if (totalSegmentLength <= 1e-6f)
                return 0f;

            float extensionRatio = Mathf.Clamp01(reachLength / totalSegmentLength);
            float start = Mathf.Clamp(_bodyTrackedStraightArmExtensionStart, 0.5f, 0.999f);
            float factor = Mathf.InverseLerp(start, 1f, extensionRatio);
            return Mathf.Clamp01(factor * _bodyTrackedStraightArmBlend);
        }

        private void ApplyBodyTrackedArmPose(bool left)
        {
            if (!_bodyTrackedArmPoseEnabled || _animator == null || !_animator.isHuman)
                return;

            float weight = Mathf.Clamp01(
                (left ? _smoothedLeftArmPoseWeight : _smoothedRightArmPoseWeight) *
                _bodyTrackedArmPoseWeight);
            if (weight <= 0.001f)
                return;

            Transform upper = _animator.GetBoneTransform(left
                ? HumanBodyBones.LeftUpperArm
                : HumanBodyBones.RightUpperArm);
            Transform lower = _animator.GetBoneTransform(left
                ? HumanBodyBones.LeftLowerArm
                : HumanBodyBones.RightLowerArm);
            Transform hand = _animator.GetBoneTransform(left
                ? HumanBodyBones.LeftHand
                : HumanBodyBones.RightHand);
            if (upper == null || lower == null || hand == null)
                return;

            Vector3 shoulder = left ? _smoothedLeftShoulderWorld : _smoothedRightShoulderWorld;
            Vector3 elbow = left ? _smoothedLeftElbowWorld : _smoothedRightElbowWorld;
            Vector3 wrist = left ? _smoothedLeftWristWorld : _smoothedRightWristWorld;
            Vector3 measuredUpper = elbow - shoulder;
            Vector3 measuredLower = wrist - elbow;
            if (measuredUpper.sqrMagnitude <= 1e-8f || measuredLower.sqrMagnitude <= 1e-8f)
                return;

            RotateBoneTowardChild(upper, lower, measuredUpper.normalized, weight);
            RotateBoneTowardChild(lower, hand, measuredLower.normalized, weight);
        }

        private void ApplyBodyTrackedSpinePose()
        {
            if (!_bodyTrackedSpinePoseEnabled || _animator == null || !_animator.isHuman)
                return;

            float weight = Mathf.Clamp01(_smoothedSpinePoseWeight * _bodyTrackedSpinePoseWeight);
            if (weight <= 0.001f)
                return;

            Transform hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform spine = _animator.GetBoneTransform(HumanBodyBones.Spine);
            Transform chest = _animator.GetBoneTransform(HumanBodyBones.Chest);
            Transform upperChest = _animator.GetBoneTransform(HumanBodyBones.UpperChest);
            Transform neck = _animator.GetBoneTransform(HumanBodyBones.Neck);
            if (hips == null || spine == null || chest == null)
                return;

            // Hips → Spine
            Vector3 dirHipsToSpineLower = _smoothedSpineLowerWorld - _smoothedHipsWorld;
            if (dirHipsToSpineLower.sqrMagnitude > 1e-8f && spine != null)
                RotateBoneTowardChild(hips, spine, dirHipsToSpineLower.normalized, weight);

            // Spine → Chest (or UpperChest if available)
            Transform spineChild = upperChest != null ? upperChest : chest;
            Vector3 dirSpineToLower = _smoothedSpineMiddleWorld - _smoothedSpineLowerWorld;
            if (dirSpineToLower.sqrMagnitude > 1e-8f)
                RotateBoneTowardChild(spine, spineChild, dirSpineToLower.normalized, weight);

            // UpperChest → Chest (if UpperChest exists)
            if (upperChest != null)
            {
                Vector3 dirMiddleToUpper = _smoothedSpineUpperWorld - _smoothedSpineMiddleWorld;
                if (dirMiddleToUpper.sqrMagnitude > 1e-8f)
                    RotateBoneTowardChild(upperChest, chest, dirMiddleToUpper.normalized, weight);
            }

            // Chest → Neck
            if (neck != null)
            {
                Vector3 dirToUpper = _smoothedNeckWorld - _smoothedSpineUpperWorld;
                if (dirToUpper.sqrMagnitude > 1e-8f)
                    RotateBoneTowardChild(chest, neck, dirToUpper.normalized, weight);
            }
        }

        private void ApplyBodyTrackedLegPose(bool left)
        {
            if (!_bodyTrackedLegPoseEnabled || _animator == null || !_animator.isHuman)
                return;

            float weight = Mathf.Clamp01(
                (left ? _smoothedLeftLegPoseWeight : _smoothedRightLegPoseWeight) *
                _bodyTrackedLegPoseWeight);
            if (weight <= 0.001f)
                return;

            Transform upperLeg = _animator.GetBoneTransform(left
                ? HumanBodyBones.LeftUpperLeg
                : HumanBodyBones.RightUpperLeg);
            Transform lowerLeg = _animator.GetBoneTransform(left
                ? HumanBodyBones.LeftLowerLeg
                : HumanBodyBones.RightLowerLeg);
            Transform foot = _animator.GetBoneTransform(left
                ? HumanBodyBones.LeftFoot
                : HumanBodyBones.RightFoot);
            if (upperLeg == null || lowerLeg == null || foot == null)
                return;

            Vector3 upperLegPos = left ? _smoothedLeftUpperLegWorld : _smoothedRightUpperLegWorld;
            Vector3 lowerLegPos = left ? _smoothedLeftLowerLegWorld : _smoothedRightLowerLegWorld;
            Vector3 footPos = left ? _smoothedLeftFootWorld : _smoothedRightFootWorld;

            Vector3 dirUpperToLower = lowerLegPos - upperLegPos;
            Vector3 dirLowerToFoot = footPos - lowerLegPos;
            if (dirUpperToLower.sqrMagnitude <= 1e-8f || dirLowerToFoot.sqrMagnitude <= 1e-8f)
                return;

            RotateBoneTowardChild(upperLeg, lowerLeg, dirUpperToLower.normalized, weight);
            RotateBoneTowardChild(lowerLeg, foot, dirLowerToFoot.normalized, weight);
        }

        private static void RotateBoneTowardChild(
            Transform bone,
            Transform child,
            Vector3 desiredChildDirectionWorld,
            float weight)
        {
            Vector3 currentDirection = child.position - bone.position;
            if (currentDirection.sqrMagnitude <= 1e-8f ||
                desiredChildDirectionWorld.sqrMagnitude <= 1e-8f)
            {
                return;
            }

            Quaternion delta = Quaternion.FromToRotation(
                currentDirection.normalized,
                desiredChildDirectionWorld.normalized);
            Quaternion targetRotation = delta * bone.rotation;
            bone.rotation = Quaternion.Slerp(bone.rotation, targetRotation, Mathf.Clamp01(weight));
        }

        private Vector3 ClampHandTargetToArmReach(AvatarIKGoal goal, Vector3 targetPosition)
        {
            HumanBodyBones upperBone = goal == AvatarIKGoal.LeftHand
                ? HumanBodyBones.LeftUpperArm
                : HumanBodyBones.RightUpperArm;
            HumanBodyBones lowerBone = goal == AvatarIKGoal.LeftHand
                ? HumanBodyBones.LeftLowerArm
                : HumanBodyBones.RightLowerArm;
            HumanBodyBones handBone = goal == AvatarIKGoal.LeftHand
                ? HumanBodyBones.LeftHand
                : HumanBodyBones.RightHand;

            Transform upper = _animator.GetBoneTransform(upperBone);
            Transform lower = _animator.GetBoneTransform(lowerBone);
            Transform hand = _animator.GetBoneTransform(handBone);
            if (upper == null || lower == null || hand == null)
                return targetPosition;

            float armLength = Vector3.Distance(upper.position, lower.position) + Vector3.Distance(lower.position, hand.position);
            float maxReach = Mathf.Max(armLength * Mathf.Max(_armReachMultiplier, 0.1f), 0.05f);
            Vector3 fromUpper = targetPosition - upper.position;
            float distance = fromUpper.magnitude;
            if (distance <= maxReach || distance <= 1e-6f)
                return targetPosition;

            return upper.position + fromUpper * (maxReach / distance);
        }

        private float ComputeArmExtensionRatio(AvatarIKGoal goal, Vector3 handTargetPosition)
        {
            HumanBodyBones upperBone = goal == AvatarIKGoal.LeftHand
                ? HumanBodyBones.LeftUpperArm
                : HumanBodyBones.RightUpperArm;
            HumanBodyBones lowerBone = goal == AvatarIKGoal.LeftHand
                ? HumanBodyBones.LeftLowerArm
                : HumanBodyBones.RightLowerArm;
            HumanBodyBones handBone = goal == AvatarIKGoal.LeftHand
                ? HumanBodyBones.LeftHand
                : HumanBodyBones.RightHand;

            Transform upper = _animator.GetBoneTransform(upperBone);
            Transform lower = _animator.GetBoneTransform(lowerBone);
            Transform hand = _animator.GetBoneTransform(handBone);
            if (upper == null || lower == null || hand == null)
                return 0f;

            float armLength = Vector3.Distance(upper.position, lower.position) +
                              Vector3.Distance(lower.position, hand.position);
            float currentReach = (handTargetPosition - upper.position).magnitude;
            return Mathf.Clamp01(currentReach / Mathf.Max(armLength, 0.05f));
        }

        private Vector3 BuildElbowHint(AvatarIKGoal goal, Vector3 handTargetPosition)
        {
            bool left = goal == AvatarIKGoal.LeftHand;
            HumanBodyBones upperBone = left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
            HumanBodyBones lowerBone = left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;

            Transform upper = _animator.GetBoneTransform(upperBone);
            Transform lower = _animator.GetBoneTransform(lowerBone);
            if (upper == null)
                return handTargetPosition;

            Vector3 shoulderToHand = handTargetPosition - upper.position;
            float reachDistance = Mathf.Max(shoulderToHand.magnitude, 0.15f);
            Vector3 reachDir = shoulderToHand / reachDistance;

            // Pole direction adapts to the reach: perpendicular to the reach
            // direction, biased downward and slightly behind the shoulder.
            Vector3 perp = Vector3.Cross(reachDir, Vector3.up);
            if (perp.sqrMagnitude <= 1e-6f)
                perp = Vector3.right; // arm is vertical, pick arbitrary lateral

            perp.Normalize();
            float sideSign = left ? -1f : 1f;
            Vector3 bodyBack = (_bodyWorldRotation * Vector3.back).normalized;
            Vector3 pole = perp * sideSign * Mathf.Max(_elbowHintSideBias, 0.1f) +
                           Vector3.down * Mathf.Max(_elbowHintDownBias, 0.1f) +
                           bodyBack * Mathf.Max(_elbowHintBackBias, 0f);

            if (pole.sqrMagnitude <= 1e-8f)
                pole = lower != null ? lower.position - upper.position : perp * sideSign;

            pole.Normalize();
            Vector3 midpoint = upper.position + shoulderToHand * 0.5f;
            return midpoint + pole * (reachDistance * Mathf.Max(_elbowHintDistanceScale, 0.05f));
        }

        private static AvatarIKHint ElbowHintForGoal(AvatarIKGoal goal)
        {
            return goal == AvatarIKGoal.LeftHand ? AvatarIKHint.LeftElbow : AvatarIKHint.RightElbow;
        }

        private void ApplyFingerPose(bool left)
        {
            if (!_fingerPoseEnabled || _animator == null)
                return;

            if (!_fingerChainsCached)
                CacheFingerChains();

            FingerChain[] chains = left ? _leftFingerChains : _rightFingerChains;
            if (chains == null || chains.Length != FingerCount)
                return;

            float weight = Mathf.Clamp01((left ? _smoothedLeftFingerWeight : _smoothedRightFingerWeight) * _fingerPoseWeight);
            float[] curls = left ? _smoothedLeftFingerCurls : _smoothedRightFingerCurls;
            float sign = left ? _leftFingerCurlSign : _rightFingerCurlSign;
            if (Mathf.Abs(sign) <= 1e-6f)
                sign = 1f;

            ApplyFingerChain(chains[ThumbFinger], curls[ThumbFinger], weight, sign, true);
            ApplyFingerChain(chains[IndexFinger], curls[IndexFinger], weight, sign, false);
            ApplyFingerChain(chains[MiddleFinger], curls[MiddleFinger], weight, sign, false);
            ApplyFingerChain(chains[RingFinger], curls[RingFinger], weight, sign, false);
            ApplyFingerChain(chains[PinkyFinger], curls[PinkyFinger], weight, sign, false);
        }

        private void ApplyFingerChain(FingerChain chain, float curl, float weight, float sign, bool thumb)
        {
            if (!chain.IsValid)
                return;

            curl = Mathf.Clamp01(curl);
            float proximalDegrees = thumb ? _thumbProximalCurlDegrees : _fingerProximalCurlDegrees;
            float intermediateDegrees = thumb ? _thumbIntermediateCurlDegrees : _fingerIntermediateCurlDegrees;
            float distalDegrees = thumb ? _thumbDistalCurlDegrees : _fingerDistalCurlDegrees;

            Vector3 proximalAxis = _deriveFingerCurlAxesFromAvatar ? chain.ProximalCurlAxisLocal : Vector3.right;
            Vector3 intermediateAxis = _deriveFingerCurlAxesFromAvatar ? chain.IntermediateCurlAxisLocal : Vector3.right;
            Vector3 distalAxis = _deriveFingerCurlAxesFromAvatar ? chain.DistalCurlAxisLocal : Vector3.right;

            ApplyBoneCurl(chain.Proximal, chain.ProximalRest, proximalAxis, sign * proximalDegrees * curl, weight);
            ApplyBoneCurl(chain.Intermediate, chain.IntermediateRest, intermediateAxis, sign * intermediateDegrees * curl, weight);
            ApplyBoneCurl(chain.Distal, chain.DistalRest, distalAxis, sign * distalDegrees * curl, weight);
        }

        private static void ApplyBoneCurl(
            Transform bone,
            Quaternion restRotation,
            Vector3 curlAxisLocal,
            float degrees,
            float weight)
        {
            if (bone == null)
                return;

            Vector3 axis = curlAxisLocal.sqrMagnitude > 1e-8f ? curlAxisLocal.normalized : Vector3.right;
            Quaternion curledRotation = restRotation * Quaternion.AngleAxis(degrees, axis);
            bone.localRotation = Quaternion.Slerp(restRotation, curledRotation, Mathf.Clamp01(weight));
        }

        private bool HasAnyFingerChain(bool left)
        {
            if (!_fingerChainsCached)
                CacheFingerChains();

            FingerChain[] chains = left ? _leftFingerChains : _rightFingerChains;
            if (chains == null)
                return false;

            for (int i = 0; i < chains.Length; i++)
            {
                if (chains[i].IsValid)
                    return true;
            }

            return false;
        }

        private void CacheFingerChains()
        {
            Transform root = _animator != null ? _animator.transform : transform;
            _leftFingerChains = BuildFingerChains(root, "LeftHand");
            _rightFingerChains = BuildFingerChains(root, "RightHand");
            _fingerChainsCached = true;
        }

        private static FingerChain[] BuildFingerChains(Transform root, string prefix)
        {
            Transform hand = FindDeepChild(root, prefix);
            Vector3 palmCurlDirection = BuildPalmCurlDirection(root, prefix, hand);
            FingerCurlDirections fingerCurlDirections = FingerCurlDirections.Uniform(palmCurlDirection);
            FingerCurlDirections thumbCurlDirections = BuildThumbCurlDirections(root, prefix, hand, palmCurlDirection);
            return new[]
            {
                BuildFingerChain(root, $"{prefix}Thumb1", $"{prefix}Thumb2", $"{prefix}Thumb3", thumbCurlDirections),
                BuildFingerChain(root, $"{prefix}Index1", $"{prefix}Index2", $"{prefix}Index3", fingerCurlDirections),
                BuildFingerChain(root, $"{prefix}Middle1", $"{prefix}Middle2", $"{prefix}Middle3", fingerCurlDirections),
                BuildFingerChain(root, $"{prefix}Ring1", $"{prefix}Ring2", $"{prefix}Ring3", fingerCurlDirections),
                BuildFingerChain(root, $"{prefix}Pinky1", $"{prefix}Pinky2", $"{prefix}Pinky3", fingerCurlDirections),
            };
        }

        private static FingerChain BuildFingerChain(
            Transform root,
            string proximalName,
            string intermediateName,
            string distalName,
            FingerCurlDirections curlDirections)
        {
            Transform proximal = FindDeepChild(root, proximalName);
            Transform intermediate = FindDeepChild(root, intermediateName);
            Transform distal = FindDeepChild(root, distalName);
            return new FingerChain(proximal, intermediate, distal, curlDirections);
        }

        private static Transform FindDeepChild(Transform root, string childName)
        {
            if (root == null)
                return null;

            Transform[] children = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i] != null && children[i].name == childName)
                    return children[i];
            }

            return null;
        }

        private Quaternion ApplyHandRotationOffset(Quaternion worldRotation, bool left)
        {
            Vector3 euler = left ? _leftHandRotationOffsetEuler : _rightHandRotationOffsetEuler;
            return worldRotation * Quaternion.Euler(euler);
        }

        private static Vector3 BuildPalmCurlDirection(Transform root, string prefix, Transform hand)
        {
            Transform thumb = FindDeepChild(root, $"{prefix}Thumb1");
            Transform index = FindDeepChild(root, $"{prefix}Index1");
            Transform middle = FindDeepChild(root, $"{prefix}Middle1");
            Transform ring = FindDeepChild(root, $"{prefix}Ring1");
            Transform pinky = FindDeepChild(root, $"{prefix}Pinky1");

            if (hand == null || index == null || pinky == null)
                return Vector3.down;

            Vector3 across = index.position - pinky.position;
            Vector3 forward = middle != null
                ? middle.position - hand.position
                : BuildPalmCenter(hand, index, middle, ring, pinky) - hand.position;

            if (across.sqrMagnitude <= 1e-8f || forward.sqrMagnitude <= 1e-8f)
                return Vector3.down;

            Vector3 normal = Vector3.Cross(across.normalized, forward.normalized);
            if (normal.sqrMagnitude <= 1e-8f)
                return Vector3.down;

            normal.Normalize();

            if (thumb != null)
            {
                Vector3 palmCenter = BuildPalmCenter(hand, index, middle, ring, pinky);
                Vector3 thumbSide = thumb.position - palmCenter;
                if (thumbSide.sqrMagnitude > 1e-8f && Vector3.Dot(normal, thumbSide) < 0f)
                    normal = -normal;
            }

            return normal;
        }

        private static FingerCurlDirections BuildThumbCurlDirections(
            Transform root,
            string prefix,
            Transform hand,
            Vector3 palmCurlDirection)
        {
            Transform thumb1 = FindDeepChild(root, $"{prefix}Thumb1");
            Transform thumb2 = FindDeepChild(root, $"{prefix}Thumb2");
            Transform thumb3 = FindDeepChild(root, $"{prefix}Thumb3");
            Transform index = FindDeepChild(root, $"{prefix}Index1");
            Transform middle = FindDeepChild(root, $"{prefix}Middle1");

            Vector3 fallback = palmCurlDirection.sqrMagnitude > 1e-8f
                ? palmCurlDirection.normalized
                : Vector3.down;

            if (thumb1 == null)
                return FingerCurlDirections.Uniform(fallback);

            // Compute the thumb's flexion direction from hand geometry.
            // The thumb flexes perpendicular to its own bone direction, toward the index finger.
            Vector3 thumbDir = thumb2 != null
                ? (thumb2.position - thumb1.position)
                : Vector3.zero;
            if (thumbDir.sqrMagnitude <= 1e-8f)
                thumbDir = fallback;

            Vector3 fingerTarget = index != null ? index.position :
                               hand != null ? hand.position : thumb1.position;
            if (middle != null)
                fingerTarget = Vector3.Lerp(fingerTarget, middle.position, 0.25f);

            Vector3 toFinger = fingerTarget - thumb1.position;
            // Project onto the plane perpendicular to the thumb bone — this is the natural
            // flexion direction for the thumb's MCP and IP joints.
            Vector3 flexDir = Vector3.ProjectOnPlane(toFinger, thumbDir);
            if (flexDir.sqrMagnitude <= 1e-8f)
                return FingerCurlDirections.Uniform(fallback);
            flexDir.Normalize();

            return new FingerCurlDirections(flexDir, flexDir, flexDir);
        }

        private static Vector3 BuildPalmCenter(
            Transform hand,
            Transform index,
            Transform middle,
            Transform ring,
            Transform pinky)
        {
            Vector3 sum = Vector3.zero;
            int count = 0;
            AddPoint(hand, ref sum, ref count);
            AddPoint(index, ref sum, ref count);
            AddPoint(middle, ref sum, ref count);
            AddPoint(ring, ref sum, ref count);
            AddPoint(pinky, ref sum, ref count);
            return count > 0 ? sum / count : Vector3.zero;
        }

        private static void AddPoint(Transform point, ref Vector3 sum, ref int count)
        {
            if (point == null)
                return;

            sum += point.position;
            count++;
        }

        private static Vector3 BuildDirectionToTarget(Transform source, Vector3 target, Vector3 fallback)
        {
            if (source == null)
                return fallback;

            Vector3 direction = target - source.position;
            if (direction.sqrMagnitude > 1e-8f)
                return direction.normalized;

            return fallback;
        }

        private static float EstimatePalmOutsideOffset(
            Transform index,
            Transform middle,
            Transform ring,
            Transform pinky)
        {
            float maxDistance = 0f;
            AccumulateMaxDistance(index, middle, ref maxDistance);
            AccumulateMaxDistance(index, ring, ref maxDistance);
            AccumulateMaxDistance(index, pinky, ref maxDistance);
            AccumulateMaxDistance(middle, pinky, ref maxDistance);

            return Mathf.Max(maxDistance * 0.35f, 0.025f);
        }

        private static void AccumulateMaxDistance(Transform a, Transform b, ref float maxDistance)
        {
            if (a == null || b == null)
                return;

            maxDistance = Mathf.Max(maxDistance, Vector3.Distance(a.position, b.position));
        }

        private static Vector3 ComputeCurlAxisLocal(Transform bone, Transform child, Transform parent, Vector3 palmCurlDirection)
        {
            if (bone == null)
                return Vector3.right;

            Vector3 forward = Vector3.zero;
            if (child != null)
                forward = child.position - bone.position;
            else if (parent != null)
                forward = bone.position - parent.position;

            if (forward.sqrMagnitude <= 1e-8f)
                return Vector3.right;

            // Curl toward the palm side of the hand, not sideways toward the palm center.
            Vector3 target = Vector3.ProjectOnPlane(palmCurlDirection, forward);
            if (target.sqrMagnitude <= 1e-8f)
            {
                target = Vector3.ProjectOnPlane(Vector3.down, forward);
                if (target.sqrMagnitude <= 1e-8f)
                    return Vector3.right;
            }

            Vector3 axisWorld = Vector3.Cross(forward.normalized, target.normalized);
            return axisWorld.sqrMagnitude > 1e-8f
                ? bone.InverseTransformDirection(axisWorld.normalized)
                : Vector3.right;
        }

        private static void CopyFingerCurls(float[] source, float[] destination)
        {
            if (source == null || destination == null)
                return;

            int count = Mathf.Min(source.Length, destination.Length);
            for (int i = 0; i < count; i++)
                destination[i] = source[i];
        }

        private static void SmoothFingerPose(
            float[] targetCurls,
            float targetWeight,
            float[] smoothedCurls,
            ref float smoothedWeight,
            float alpha)
        {
            if (targetCurls == null || smoothedCurls == null)
                return;

            int count = Mathf.Min(targetCurls.Length, smoothedCurls.Length);
            if (targetWeight > 0.001f && smoothedWeight <= 0.001f)
            {
                for (int i = 0; i < count; i++)
                    smoothedCurls[i] = targetCurls[i];
            }
            else
            {
                for (int i = 0; i < count; i++)
                    smoothedCurls[i] = Mathf.Lerp(smoothedCurls[i], targetCurls[i], alpha);
            }

            smoothedWeight = Mathf.Lerp(smoothedWeight, targetWeight, alpha);
        }

        private static void SmoothArmPose(
            Vector3 targetShoulder,
            Vector3 targetElbow,
            Vector3 targetWrist,
            float targetWeight,
            ref Vector3 smoothedShoulder,
            ref Vector3 smoothedElbow,
            ref Vector3 smoothedWrist,
            ref float smoothedWeight,
            float alpha)
        {
            if (targetWeight > 0.001f)
            {
                if (smoothedWeight <= 0.001f)
                {
                    smoothedShoulder = targetShoulder;
                    smoothedElbow = targetElbow;
                    smoothedWrist = targetWrist;
                }
                else
                {
                    smoothedShoulder = Vector3.Lerp(smoothedShoulder, targetShoulder, alpha);
                    smoothedElbow = Vector3.Lerp(smoothedElbow, targetElbow, alpha);
                    smoothedWrist = Vector3.Lerp(smoothedWrist, targetWrist, alpha);
                }
            }

            smoothedWeight = Mathf.Lerp(smoothedWeight, targetWeight, alpha);
        }

        private static void SmoothChain5(
            Vector3 t0, Vector3 t1, Vector3 t2, Vector3 t3, Vector3 t4,
            float targetWeight,
            ref Vector3 s0, ref Vector3 s1, ref Vector3 s2, ref Vector3 s3, ref Vector3 s4,
            ref float smoothedWeight,
            float alpha)
        {
            if (targetWeight > 0.001f)
            {
                if (smoothedWeight <= 0.001f)
                {
                    s0 = t0; s1 = t1; s2 = t2; s3 = t3; s4 = t4;
                }
                else
                {
                    s0 = Vector3.Lerp(s0, t0, alpha);
                    s1 = Vector3.Lerp(s1, t1, alpha);
                    s2 = Vector3.Lerp(s2, t2, alpha);
                    s3 = Vector3.Lerp(s3, t3, alpha);
                    s4 = Vector3.Lerp(s4, t4, alpha);
                }
            }

            smoothedWeight = Mathf.Lerp(smoothedWeight, targetWeight, alpha);
        }

        private static void SmoothLegPose(
            Vector3 targetUpper, Vector3 targetLower, Vector3 targetFoot,
            float targetWeight,
            ref Vector3 smoothedUpper, ref Vector3 smoothedLower, ref Vector3 smoothedFoot,
            ref float smoothedWeight,
            float alpha)
        {
            if (targetWeight > 0.001f)
            {
                if (smoothedWeight <= 0.001f)
                {
                    smoothedUpper = targetUpper;
                    smoothedLower = targetLower;
                    smoothedFoot = targetFoot;
                }
                else
                {
                    smoothedUpper = Vector3.Lerp(smoothedUpper, targetUpper, alpha);
                    smoothedLower = Vector3.Lerp(smoothedLower, targetLower, alpha);
                    smoothedFoot = Vector3.Lerp(smoothedFoot, targetFoot, alpha);
                }
            }

            smoothedWeight = Mathf.Lerp(smoothedWeight, targetWeight, alpha);
        }

        private static void SmoothHand(
            Vector3 targetPosition,
            Quaternion targetRotation,
            float targetWeight,
            ref Vector3 smoothedPosition,
            ref Quaternion smoothedRotation,
            ref float smoothedWeight,
            float alpha)
        {
            if (targetWeight > 0.001f)
            {
                if (smoothedWeight <= 0.001f)
                {
                    smoothedPosition = targetPosition;
                    smoothedRotation = targetRotation;
                }
                else
                {
                    smoothedPosition = Vector3.Lerp(smoothedPosition, targetPosition, alpha);
                    smoothedRotation = Quaternion.Slerp(smoothedRotation, targetRotation, alpha);
                }
            }

            smoothedWeight = Mathf.Lerp(smoothedWeight, targetWeight, alpha);
        }

        private Vector3 BuildLookDirection()
        {
            Quaternion yaw = Quaternion.AngleAxis(_smoothedYawDeg, Vector3.up);
            Vector3 yawedForward = (_bodyWorldRotation * yaw) * Vector3.forward;
            Vector3 yawedRight = (_bodyWorldRotation * yaw) * Vector3.right;

            // Sender convention: positive pitch means looking up. Around Unity's right axis,
            // a negative angle rotates forward upward.
            Vector3 pitched = Quaternion.AngleAxis(-_smoothedPitchDeg, yawedRight) * yawedForward;
            return pitched.sqrMagnitude > 1e-8f ? pitched.normalized : transform.forward;
        }

        private readonly struct FingerChain
        {
            public readonly Transform Proximal;
            public readonly Transform Intermediate;
            public readonly Transform Distal;
            public readonly Quaternion ProximalRest;
            public readonly Quaternion IntermediateRest;
            public readonly Quaternion DistalRest;
            public readonly Vector3 ProximalCurlAxisLocal;
            public readonly Vector3 IntermediateCurlAxisLocal;
            public readonly Vector3 DistalCurlAxisLocal;

            public bool IsValid => Proximal != null && Intermediate != null && Distal != null;

            public FingerChain(Transform proximal, Transform intermediate, Transform distal, FingerCurlDirections curlDirections)
            {
                Proximal = proximal;
                Intermediate = intermediate;
                Distal = distal;
                ProximalRest = proximal != null ? proximal.localRotation : Quaternion.identity;
                IntermediateRest = intermediate != null ? intermediate.localRotation : Quaternion.identity;
                DistalRest = distal != null ? distal.localRotation : Quaternion.identity;
                ProximalCurlAxisLocal = ComputeCurlAxisLocal(proximal, intermediate, null, curlDirections.Proximal);
                IntermediateCurlAxisLocal = ComputeCurlAxisLocal(intermediate, distal, proximal, curlDirections.Intermediate);
                DistalCurlAxisLocal = ComputeCurlAxisLocal(distal, null, intermediate, curlDirections.Distal);
            }
        }

        private readonly struct FingerCurlDirections
        {
            public readonly Vector3 Proximal;
            public readonly Vector3 Intermediate;
            public readonly Vector3 Distal;

            public FingerCurlDirections(Vector3 proximal, Vector3 intermediate, Vector3 distal)
            {
                Proximal = proximal;
                Intermediate = intermediate;
                Distal = distal;
            }

            public static FingerCurlDirections Uniform(Vector3 direction)
            {
                return new FingerCurlDirections(direction, direction, direction);
            }
        }
    }
}

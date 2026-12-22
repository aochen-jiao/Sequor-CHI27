#if SEQUOR_SDK
// Adapted from QuestArUcoMarkerTracking, Copyright (c) 2025 Takashi Yoshinaga. See THIRD_PARTY_NOTICES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using IntentPrediction;
using Meta.XR.Samples;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using Meta.XR;

namespace TryAR.MarkerTracking
{
    /// <summary>
    /// Coordinates ChArUco marker tracking with automatic stability-based calibration,
    /// head tracking data recording, and ArUco obstacle inspection.
    ///
    /// Calibration is fully automatic:
    ///   - Point the headset at the ChArUco board and hold still
    ///   - When the detected pose is stable for the configured duration,
    ///     the average pose is locked as the world origin
    ///   - After calibration, ChArUco marker tracking stops to save resources
    ///
    /// Button Mapping (right controller) — after calibration:
    ///   B = start / stop obstacle inspection mode (ArUco markers)
    ///   A = start / stop formal motion capture after valid inspection targets exist
    ///       (pressing one automatically stops the other)
    ///
    /// Button Mapping — before calibration:
    ///   A = toggle debug view
    ///   B = reset stability buffer
    /// </summary>
    [MetaCodeSample("PassthroughCameraApiSamples-MarkerTracking")]
    public class ChArUcoTrackingAppCoordinator : MonoBehaviour
    {
        [Header("Passthrough Camera")]
        [SerializeField] private PassthroughCameraAccess m_passthroughCameraAccess;

        [Header("ChArUco Marker Tracking")]
        [SerializeField] private ChArUcoMarkerTracking m_charucoMarkerTracking;
        [SerializeField] private GameObject _arObject;
        [SerializeField] private MeshRenderer m_debugRenderer;

        [Header("ArUco Obstacle Tracking")]
        [Tooltip("Assign the ArUcoMarkerTracking component for obstacle inspection.")]
        [SerializeField] private ArUcoMarkerTracking m_arucoMarkerTracking;

        [Header("Intent Prediction")]
        [Tooltip("Whitelist of ArUco marker IDs that are allowed to become intent targets.")]
        [SerializeField] private List<int> _markerWhitelist = new List<int> { 0, 1, 2, 3, 4, 5 };
        [Tooltip("Inspection marker ID reserved for the floor reference. This marker is excluded from intent targets.")]
        [SerializeField] private int _floorReferenceMarkerId = 5;
        [Tooltip("Weights JSON file name in StreamingAssets, without extension.")]
        [SerializeField] private string _intentWeightsFileName = "intent_model_weights";
        [Tooltip("Persistent room-setting JSON file name stored in Application.persistentDataPath.")]
        [SerializeField] private string _roomSettingFileName = "RoomSetting.json";
        [Tooltip("Automatically start formal motion capture after a successful inspection.")]
        [SerializeField] private bool _autoStartRecordingAfterInspection = false;
        [Tooltip("How often to print the latest intent prediction to the console while recording.")]
        [SerializeField] private float _intentLogIntervalSeconds = 1.0f;
        [Tooltip("Show the floating intent probability panel while recording. Data logging and network payloads still include intent when this is off.")]
        [SerializeField] private bool _showIntentPredictionOverlay = false;
        [Tooltip("Distance of the floating prediction window in front of the user while recording.")]
        [SerializeField] private float _intentOverlayDistance = 0.75f;
        [Tooltip("Vertical offset of the floating prediction window relative to the center of view.")]
        [SerializeField] private float _intentOverlayVerticalOffset = -0.08f;
        [Tooltip("How often the floating prediction window refreshes while recording.")]
        [SerializeField] private float _intentOverlayRefreshIntervalSeconds = 0.1f;

        [Header("Inspection Debug View")]
        [Tooltip("Make the ArUco debug camera image transparent so MR anchors remain visible behind it.")]
        [SerializeField] private bool _useTransparentInspectionDebugView = true;
        [Range(0.05f, 1f)]
        [SerializeField] private float _inspectionDebugViewAlpha = 0.45f;

        [Header("Semantic Targets")]
        [Tooltip("Marker ID used as the first chair semantic target.")]
        [SerializeField] private int _chairMarkerId = 0;
        [Tooltip("Semantic descriptions for whitelisted markers. Sizes are in meters in the marker plane.")]
        [SerializeField]
        private List<MarkerSemanticDefinition> _markerSemantics = new List<MarkerSemanticDefinition>
        {
            new MarkerSemanticDefinition
            {
                markerId = 0,
                semanticKind = MarkerSemanticKind.Chair,
                description = "Chair"
            },
            new MarkerSemanticDefinition
            {
                markerId = 1,
                semanticKind = MarkerSemanticKind.Chair,
                description = "Chair"
            },
            new MarkerSemanticDefinition
            {
                markerId = 2,
                semanticKind = MarkerSemanticKind.RoundTable,
                sizeMeters = new Vector2(0.55f, 0.55f),
                markerAtTopCenter = true,
                description = "Round table, 55 cm diameter, marker at tabletop center"
            },
            new MarkerSemanticDefinition
            {
                markerId = 3,
                semanticKind = MarkerSemanticKind.RectangularTrashBin,
                sizeMeters = new Vector2(0.53f, 0.30f),
                markerAtTopCenter = true,
                localLengthAxis = Vector3.right,
                localWidthAxis = Vector3.up,
                description = "Rectangular trash bin, 53 cm by 30 cm, marker at opening center"
            },
            new MarkerSemanticDefinition
            {
                markerId = 5,
                semanticKind = MarkerSemanticKind.Floor,
                description = "Floor reference"
            }
        };
        [Tooltip("Local marker axis that points toward the chair back. Default matches the current ArUco pose convention for marker top edge.")]
        [SerializeField] private Vector3 _chairBackAxisLocal = Vector3.down;
        [Tooltip("Optional seat-anchor offset along the chair-back direction, in meters.")]
        [SerializeField] private float _chairSeatBackOffsetMeters = 0.0f;
        [Tooltip("Optional seat-anchor vertical offset, in meters.")]
        [SerializeField] private float _chairSeatVerticalOffsetMeters = 0.0f;
        [Tooltip("Show a runtime sphere and forward arrow for the inferred chair seat anchor.")]
        [SerializeField] private bool _showSeatAnchorVisualization = true;
        [Tooltip("Seconds to keep the chair sitting direction visualization visible after room settings are applied. Set <= 0 to hide immediately.")]
        [SerializeField] private float _seatAnchorVisualizationLifetimeSeconds = 5f;
        [SerializeField] private float _seatAnchorSphereScale = 0.08f;
        [SerializeField] private float _seatAnchorForwardArrowLength = 0.35f;

        [Header("Auto-Calibration Settings")]
        [Tooltip("How many seconds the pose must remain stable before calibration triggers.")]
        [SerializeField] private float _stabilityWindowSeconds = 3f;

        [Tooltip("Maximum allowed position deviation from mean (meters). 0.003 = 3 mm.")]
        [SerializeField] private float _positionThresholdMeters = 0.003f;

        [Tooltip("Maximum allowed rotation deviation from mean (degrees).")]
        [SerializeField] private float _rotationThresholdDegrees = 1f;

        [Tooltip("Minimum number of pose samples required within the stability window.")]
        [SerializeField] private int _minStabilitySamples = 90;

        // ---------- internal state ----------
        private bool m_showRecogResult = false;
        private Texture2D m_resultTexture;
        private Texture2D m_arucoResultTexture;
        private Transform m_cameraAnchor;
        private Material _debugRendererOriginalMaterial;
        private Material _inspectionDebugMaterial;

        // calibration
        private bool _isCalibrated = false;
        private bool _calibrationInvalidated = false;
        private Pose _charucoOriginPose;

        // stability buffer: stores timestamped pose samples
        private readonly List<PoseSample> _stabilityBuffer = new List<PoseSample>();

        [Serializable]
        private class RoomSettingData
        {
            public string updatedAt;
            public RoomSettingMarkerEntry[] markers;
            public RoomSettingMarkerEntry floorMarker;
        }

        private enum MarkerSemanticKind
        {
            Generic = 0,
            Chair = 1,
            RoundTable = 2,
            RectangularTrashBin = 3,
            Floor = 4,
        }

        [Serializable]
        private class MarkerSemanticDefinition
        {
            public int markerId;
            public MarkerSemanticKind semanticKind = MarkerSemanticKind.Generic;
            public Vector2 sizeMeters = Vector2.zero;
            public bool markerAtTopCenter;
            public Vector3 localLengthAxis = Vector3.right;
            public Vector3 localWidthAxis = Vector3.up;
            public string description;
        }

        [Serializable]
        private class RoomSettingMarkerEntry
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

        private struct PoseSample
        {
            public float time;
            public Vector3 position;
            public Quaternion rotation;
        }

        // head tracking recording
        private bool _isRecording = false;
        private StreamWriter _csvWriter;
        private string _currentFilePath;

        // obstacle inspection
        private bool _isInspecting = false;
        private Dictionary<int, List<Pose>> _inspectionObservations = new Dictionary<int, List<Pose>>();
        private readonly List<int> _intentTargetMarkerIds = new List<int>();
        private readonly List<Transform> _intentTargetTransforms = new List<Transform>();
        private IntentPredictionManager _intentPredictionManager;
        private IntentPredictionResult _latestIntentResult;
        private Transform _intentTargetRoot;
        private Transform _floorReferenceTransform;
        private Transform _semanticAnchorRoot;
        private readonly Dictionary<int, Transform> _chairSeatAnchorsByMarkerId = new Dictionary<int, Transform>();
        private bool _hasInspectionTargets = false;
        private GameObject _intentOverlayRoot;
        private Text _intentOverlayText;
        private GameObject _calibrationWarningRoot;
        private Text _calibrationWarningText;
        private readonly List<XRInputSubsystem> _xrInputSubsystems = new List<XRInputSubsystem>();

        // haptic cooldown so we don't spam vibrations every frame
        private float _lastProgressHapticTime = 0f;
        private float _lastIntentLogTime = float.NegativeInfinity;
        private float _lastIntentOverlayUpdateTime = float.NegativeInfinity;

        // ==================== Lifecycle ====================

        private IEnumerator Start()
        {
            if (m_passthroughCameraAccess == null)
            {
                Debug.LogError("PassthroughCameraAccess reference is missing.");
                yield break;
            }

            CreateCameraAnchor();
            yield return InitializeCamera();
            InitializeMarkerTracking();
            EnsureIntentPredictionManager();

            if (m_debugRenderer != null)
            {
                _debugRendererOriginalMaterial = m_debugRenderer.sharedMaterial;
                m_debugRenderer.gameObject.SetActive(m_showRecogResult);
            }

            SetMarkerObjectsVisibility(true);
            RegisterTrackingOriginListeners();
            SetCalibrationWarningVisible(false, string.Empty);

            Debug.Log("<<< ChArUco Auto-Calibration Active >>>");
            Debug.Log($"<<< Hold the board steady for {_stabilityWindowSeconds}s to calibrate. >>>");
        }

        private void Update()
        {
            if (m_passthroughCameraAccess == null ||
                !m_passthroughCameraAccess.IsPlaying ||
                !m_charucoMarkerTracking.IsReady)
                return;

            // --- ChArUco marker tracking only runs when NOT calibrated ---
            if (!_isCalibrated)
            {
                UpdateCameraPoses();
                ProcessMarkerTracking();
                UpdateStabilityBuffer();
            }

            // --- Button input (always active) ---
            HandleInput();

            // --- Head tracking recording ---
            if (_isRecording)
            {
                FeedIntentPrediction();
                RecordData();
            }

            // --- Obstacle inspection ---
            // Only inspect markers when the ArUco tracker is assigned and ready.
            if (_isInspecting && m_arucoMarkerTracking != null && m_arucoMarkerTracking.IsReady)
            {
                UpdateCameraPoses();
                ProcessObstacleInspection();
            }
        }

        // ==================== Auto-Calibration ====================

        private void UpdateStabilityBuffer()
        {
            float now = Time.time;

            if (!m_charucoMarkerTracking.IsBoardDetected)
            {
                if (_stabilityBuffer.Count > 0)
                {
                    _stabilityBuffer.Clear();
                    Debug.Log("<<< Board lost — stability buffer reset. >>>");
                }
                return;
            }

            if (_stabilityBuffer.Count == 0)
            {
                OVRInput.SetControllerVibration(0.1f, 0.1f, OVRInput.Controller.RTouch);
            }

            _stabilityBuffer.Add(new PoseSample
            {
                time = now,
                position = _arObject.transform.position,
                rotation = _arObject.transform.rotation
            });

            float cutoff = now - _stabilityWindowSeconds;
            while (_stabilityBuffer.Count > 0 && _stabilityBuffer[0].time < cutoff)
            {
                _stabilityBuffer.RemoveAt(0);
            }

            if (_stabilityBuffer.Count < _minStabilitySamples)
                return;

            float bufferSpan = _stabilityBuffer[_stabilityBuffer.Count - 1].time - _stabilityBuffer[0].time;
            if (bufferSpan < _stabilityWindowSeconds * 0.9f)
                return;

            // --- Compute mean position ---
            Vector3 meanPos = Vector3.zero;
            foreach (var s in _stabilityBuffer)
                meanPos += s.position;
            meanPos /= _stabilityBuffer.Count;

            // --- Compute mean rotation ---
            Vector4 quatAccum = Vector4.zero;
            Quaternion refRot = _stabilityBuffer[0].rotation;
            foreach (var s in _stabilityBuffer)
            {
                Quaternion q = s.rotation;
                if (Quaternion.Dot(refRot, q) < 0f)
                    q = new Quaternion(-q.x, -q.y, -q.z, -q.w);

                quatAccum.x += q.x;
                quatAccum.y += q.y;
                quatAccum.z += q.z;
                quatAccum.w += q.w;
            }
            quatAccum /= _stabilityBuffer.Count;
            quatAccum.Normalize();
            Quaternion meanRot = new Quaternion(quatAccum.x, quatAccum.y, quatAccum.z, quatAccum.w);

            // --- Check position stability ---
            float maxPosDev = 0f;
            foreach (var s in _stabilityBuffer)
            {
                float dist = Vector3.Distance(s.position, meanPos);
                if (dist > maxPosDev) maxPosDev = dist;
            }

            // --- Check rotation stability ---
            float maxRotDev = 0f;
            foreach (var s in _stabilityBuffer)
            {
                float angle = Quaternion.Angle(s.rotation, meanRot);
                if (angle > maxRotDev) maxRotDev = angle;
            }

            // --- Periodic haptic progress feedback ---
            if (now - _lastProgressHapticTime > 0.5f)
            {
                OVRInput.SetControllerVibration(0.15f, 0.1f, OVRInput.Controller.RTouch);
                _lastProgressHapticTime = now;
            }

            // --- Decide ---
            if (maxPosDev <= _positionThresholdMeters && maxRotDev <= _rotationThresholdDegrees)
            {
                // Stable — lock the average pose as origin
                _charucoOriginPose = new Pose(meanPos, meanRot);
                _isCalibrated = true;
                _calibrationInvalidated = false;
                _stabilityBuffer.Clear();
                SetCalibrationWarningVisible(false, string.Empty);

                // Strong haptic confirmation
                OVRInput.SetControllerVibration(0.8f, 1.0f, OVRInput.Controller.RTouch);

                // --- Stop all tracking visuals ---
                SetMarkerObjectsVisibility(false);
                if (m_debugRenderer != null)
                    m_debugRenderer.gameObject.SetActive(false);

                Debug.Log("<<< AUTO-CALIBRATION COMPLETE >>>");
                Debug.Log($"<<< Origin Position : {meanPos} >>>");
                Debug.Log($"<<< Origin Rotation : {meanRot.eulerAngles} >>>");
                Debug.Log($"<<< Stability stats — maxPosDev: {maxPosDev * 1000f:F2} mm, maxRotDev: {maxRotDev:F2}° >>>");
                TryLoadPersistedRoomSetting();
                Debug.Log("<<< Marker tracking STOPPED. Press B to inspect obstacles and define intent targets. >>>");
            }
            else
            {
                if (Time.frameCount % 60 == 0)
                {
                    Debug.Log($"<<< Stabilizing... posDev: {maxPosDev * 1000f:F2} mm (need <{_positionThresholdMeters * 1000f:F1} mm), " +
                              $"rotDev: {maxRotDev:F2}° (need <{_rotationThresholdDegrees:F1}°), " +
                              $"samples: {_stabilityBuffer.Count} >>>");
                }
            }
        }

        // ==================== Input ====================

        private void HandleInput()
        {
            // A Button
            if (OVRInput.GetDown(OVRInput.Button.One))
            {
                if (_isCalibrated)
                {
                    // Stop inspection first if active (mutually exclusive)
                    if (_isInspecting)
                    {
                        StopInspection(false);
                    }

                    if (_isRecording)
                        StopRecording();
                    else if (_hasInspectionTargets)
                        StartRecording();
                    else
                        Debug.LogWarning("<<< No inspection targets available yet. Run obstacle inspection first. >>>");
                }
                else
                {
                    ToggleDebugView();
                }
            }

            // B Button
            if (OVRInput.GetDown(OVRInput.Button.Two))
            {
                if (_isCalibrated)
                {
                    // Stop recording first if active (mutually exclusive)
                    if (_isRecording)
                    {
                        StopRecording();
                    }

                    if (_isInspecting)
                        StopInspection();
                    else
                        StartInspection();
                }
                else
                {
                    // Before calibration: reset stability buffer
                    _stabilityBuffer.Clear();
                    OVRInput.SetControllerVibration(0.4f, 0.5f, OVRInput.Controller.RTouch);
                    Debug.Log("<<< Stability buffer cleared. >>>");
                }
            }
        }

        // ==================== Debug View ====================

        private void ToggleDebugView()
        {
            if (m_debugRenderer == null) return;
            m_showRecogResult = !m_showRecogResult;
            ApplyDebugRendererTexture(m_resultTexture, false);
            m_debugRenderer.gameObject.SetActive(m_showRecogResult);
            SetMarkerObjectsVisibility(!m_showRecogResult);
        }

        private void ApplyDebugRendererTexture(Texture texture, bool transparent)
        {
            if (m_debugRenderer == null)
                return;

            Material material = transparent
                ? GetOrCreateInspectionDebugMaterial()
                : GetOriginalDebugMaterial();

            if (material == null)
                return;

            if (material.HasProperty("_BaseMap"))
                material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex"))
                material.SetTexture("_MainTex", texture);

            if (transparent)
                ApplyDebugMaterialAlpha(material, _inspectionDebugViewAlpha);

            m_debugRenderer.sharedMaterial = material;
        }

        private Material GetOriginalDebugMaterial()
        {
            if (_debugRendererOriginalMaterial == null && m_debugRenderer != null)
                _debugRendererOriginalMaterial = m_debugRenderer.sharedMaterial;
            return _debugRendererOriginalMaterial;
        }

        private Material GetOrCreateInspectionDebugMaterial()
        {
            if (_inspectionDebugMaterial != null)
                return _inspectionDebugMaterial;

            Material original = GetOriginalDebugMaterial();
            if (original == null)
                return null;

            _inspectionDebugMaterial = new Material(original)
            {
                name = $"{original.name}_InspectionTransparent"
            };
            ConfigureTransparentMaterial(_inspectionDebugMaterial);
            return _inspectionDebugMaterial;
        }

        private static void ConfigureTransparentMaterial(Material material)
        {
            if (material == null)
                return;

            if (material.HasProperty("_Surface"))
                material.SetFloat("_Surface", 1f);
            if (material.HasProperty("_SrcBlend"))
                material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (material.HasProperty("_DstBlend"))
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (material.HasProperty("_ZWrite"))
                material.SetFloat("_ZWrite", 0f);

            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }

        private static void ApplyDebugMaterialAlpha(Material material, float alpha)
        {
            Color color = Color.white;
            if (material.HasProperty("_BaseColor"))
                color = material.GetColor("_BaseColor");
            else if (material.HasProperty("_Color"))
                color = material.GetColor("_Color");

            color.a = Mathf.Clamp01(alpha);

            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);
        }

        // ==================== Head Tracking Recording ====================

        private void StartRecording()
        {
            if (!_hasInspectionTargets || _intentTargetMarkerIds.Count == 0)
            {
                Debug.LogWarning("<<< Cannot start formal motion capture before inspection defines at least one valid target. >>>");
                return;
            }

            _isRecording = true;
            _lastIntentLogTime = float.NegativeInfinity;
            _lastIntentOverlayUpdateTime = float.NegativeInfinity;

            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string fileName = $"HeadTrackingData_{timestamp}.csv";
            _currentFilePath = Path.Combine(Application.persistentDataPath, fileName);

            _csvWriter = new StreamWriter(_currentFilePath, false);
            WriteRecordingMetadataHeader();
            _csvWriter.WriteLine(BuildRecordingHeader());
            SetIntentOverlayVisible(true);
            UpdateIntentOverlayText(null);

            Debug.Log($"<<< Started HEAD RECORDING to: {_currentFilePath} >>>");
            Debug.Log($"<<< Intent prediction active with {_intentTargetMarkerIds.Count} targets: {string.Join(", ", _intentTargetMarkerIds)} >>>");
            StartCoroutine(ShortVibration(1f, 0.5f, 0.1f));
        }

        private IEnumerator ShortVibration(float frequency, float amplitude, float duration)
        {
            yield return null;

            OVRInput.SetControllerVibration(frequency, amplitude, OVRInput.Controller.RTouch);
            yield return new WaitForSecondsRealtime(duration);
            OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
        }

        private IEnumerator DoubleShortVibration(float frequency, float amplitude, float duration, float gap)
        {
            yield return null;

            OVRInput.SetControllerVibration(frequency, amplitude, OVRInput.Controller.RTouch);
            yield return new WaitForSecondsRealtime(duration);
            OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);

            yield return new WaitForSecondsRealtime(gap);

            OVRInput.SetControllerVibration(frequency, amplitude, OVRInput.Controller.RTouch);
            yield return new WaitForSecondsRealtime(duration);
            OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
        }

        private void RecordData()
        {
            if (_csvWriter == null)
                return;

            string currentTimestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");

            Transform headTransform = Camera.main.transform;
            Vector3 worldPos = headTransform.position;
            Quaternion worldRot = headTransform.rotation;

            Vector3 relativePos = Quaternion.Inverse(_charucoOriginPose.rotation) * (worldPos - _charucoOriginPose.position);
            Quaternion relativeRot = Quaternion.Inverse(_charucoOriginPose.rotation) * worldRot;

            InputDevice headDevice = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            Vector3 rawVelocity = Vector3.zero;
            Vector3 rawAngularVelocity = Vector3.zero;
            headDevice.TryGetFeatureValue(CommonUsages.deviceVelocity, out rawVelocity);
            headDevice.TryGetFeatureValue(CommonUsages.deviceAngularVelocity, out rawAngularVelocity);

            Vector3 relativeVel = Quaternion.Inverse(_charucoOriginPose.rotation) * rawVelocity;
            Vector3 relativeAngVel = Quaternion.Inverse(_charucoOriginPose.rotation) * rawAngularVelocity;

            var line = new StringBuilder();
            line.Append(currentTimestamp).Append(',')
                .AppendFormat("{0:F6},{1:F6},{2:F6},", relativePos.x, relativePos.y, relativePos.z)
                .AppendFormat("{0:F6},{1:F6},{2:F6},{3:F6},", relativeRot.x, relativeRot.y, relativeRot.z, relativeRot.w)
                .AppendFormat("{0:F6},{1:F6},{2:F6},", relativeVel.x, relativeVel.y, relativeVel.z)
                .AppendFormat("{0:F6},{1:F6},{2:F6}", relativeAngVel.x, relativeAngVel.y, relativeAngVel.z);

            AppendIntentPredictionColumns(line, _latestIntentResult);
            _csvWriter.WriteLine(line.ToString());
        }

        private void StopRecording()
        {
            _isRecording = false;

            if (_csvWriter != null)
            {
                _csvWriter.Flush();
                _csvWriter.Close();
                _csvWriter = null;
            }

            Debug.Log($"<<< Stopped HEAD RECORDING. Saved to: {_currentFilePath} >>>");
            SetIntentOverlayVisible(false);
            StartCoroutine(DoubleShortVibration(1f, 0.5f, 0.1f, 0.1f));
        }

        private string BuildRecordingHeader()
        {
            var header = new StringBuilder(
                "Timestamp,PosX,PosY,PosZ,RotQx,RotQy,RotQz,RotQw," +
                "VelX,VelY,VelZ,AngVelX,AngVelY,AngVelZ");

            header.Append(",IdleProb,Confidence,Directedness,TargetEntropy,TopTargetMarkerId");
            foreach (int markerId in _intentTargetMarkerIds)
            {
                header.Append($",Marker{markerId}Prob");
            }

            return header.ToString();
        }

        private void WriteRecordingMetadataHeader()
        {
            _csvWriter.WriteLine($"# IntentRecording TargetCount={_intentTargetMarkerIds.Count} MarkerWhitelist={string.Join("|", _markerWhitelist)}");
            _csvWriter.WriteLine(
                $"# CalibrationOrigin Pos={FormatVector3(_charucoOriginPose.position)} Rot={FormatQuaternion(_charucoOriginPose.rotation)}");

            for (int i = 0; i < _intentTargetMarkerIds.Count && i < _intentTargetTransforms.Count; i++)
            {
                Transform targetTransform = _intentTargetTransforms[i];
                _csvWriter.WriteLine(
                    $"# Marker ID={_intentTargetMarkerIds[i]} Pos={FormatVector3(targetTransform.localPosition)} Rot={FormatQuaternion(targetTransform.localRotation)}");
            }
        }

        private void AppendIntentPredictionColumns(StringBuilder line, IntentPredictionResult result)
        {
            bool hasResult =
                result != null &&
                result.TargetProbs != null &&
                result.TargetProbs.Length == _intentTargetMarkerIds.Count;

            if (hasResult)
            {
                int topIndex = result.TopTargetIndex();
                int topMarkerId = (topIndex >= 0 && topIndex < _intentTargetMarkerIds.Count)
                    ? _intentTargetMarkerIds[topIndex]
                    : -1;
                line.AppendFormat(
                    ",{0:F6},{1:F6},{2:F6},{3:F6},{4}",
                    result.IdleProb,
                    result.Confidence,
                    result.Directedness,
                    result.TargetEntropy,
                    topMarkerId);

                for (int i = 0; i < result.TargetProbs.Length; i++)
                {
                    line.AppendFormat(",{0:F6}", result.TargetProbs[i]);
                }
            }
            else
            {
                line.Append(",,,,,-1");
                for (int i = 0; i < _intentTargetMarkerIds.Count; i++)
                {
                    line.Append(',');
                }
            }
        }

        private string FormatVector3(Vector3 value)
        {
            return $"({value.x:F6},{value.y:F6},{value.z:F6})";
        }

        private string FormatQuaternion(Quaternion value)
        {
            return $"({value.x:F6},{value.y:F6},{value.z:F6},{value.w:F6})";
        }

        private void FeedIntentPrediction()
        {
            if (_intentPredictionManager == null || !_hasInspectionTargets || Camera.main == null)
                return;

            Transform headTransform = Camera.main.transform;
            Quaternion originInverseRotation = Quaternion.Inverse(_charucoOriginPose.rotation);

            InputDevice headDevice = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            Vector3 rawVelocity = Vector3.zero;
            Vector3 rawAngularVelocity = Vector3.zero;

            headDevice.TryGetFeatureValue(CommonUsages.deviceVelocity, out rawVelocity);
            headDevice.TryGetFeatureValue(CommonUsages.deviceAngularVelocity, out rawAngularVelocity);

            Vector3 relativePosition = originInverseRotation * (headTransform.position - _charucoOriginPose.position);
            Quaternion relativeRotation = originInverseRotation * headTransform.rotation;
            Vector3 relativeVelocity = originInverseRotation * rawVelocity;
            Vector3 relativeAngularVelocity = originInverseRotation * rawAngularVelocity;

            _intentPredictionManager.AddSensorFrame(
                relativePosition,
                relativeRotation,
                relativeVelocity,
                relativeAngularVelocity);
        }

        private void HandleIntentPredictionResult(IntentPredictionResult result)
        {
            _latestIntentResult = result;
            if (_showIntentPredictionOverlay &&
                _isRecording &&
                Time.time - _lastIntentOverlayUpdateTime >= _intentOverlayRefreshIntervalSeconds)
            {
                _lastIntentOverlayUpdateTime = Time.time;
                UpdateIntentOverlayText(result);
            }

            if (!_isRecording || result == null || _intentTargetMarkerIds.Count == 0)
                return;

            if (Time.time - _lastIntentLogTime < _intentLogIntervalSeconds)
                return;

            _lastIntentLogTime = Time.time;

            var summary = new StringBuilder();
            for (int i = 0; i < _intentTargetMarkerIds.Count && i < result.TargetProbs.Length; i++)
            {
                if (i > 0)
                    summary.Append(", ");

                summary.Append(_intentTargetMarkerIds[i])
                    .Append(':')
                    .Append(result.TargetProbs[i].ToString("F3"));
            }

            int topIndex = result.TopTargetIndex();
            int topMarkerId = (topIndex >= 0 && topIndex < _intentTargetMarkerIds.Count)
                ? _intentTargetMarkerIds[topIndex]
                : -1;

            Debug.Log(
                $"<<< Intent Prediction — topMarker: {topMarkerId}, idle: {result.IdleProb:F3}, " +
                $"confidence: {result.Confidence:F3}, directedness: {result.Directedness:F3}, probs: [{summary}] >>>");
        }

        private void SetIntentOverlayVisible(bool isVisible)
        {
            isVisible = isVisible && _showIntentPredictionOverlay;
            if (!isVisible && _intentOverlayRoot == null)
                return;

            EnsureIntentOverlay();

            if (_intentOverlayRoot != null)
                _intentOverlayRoot.SetActive(isVisible);
        }

        private void RegisterTrackingOriginListeners()
        {
            UnregisterTrackingOriginListeners();
            SubsystemManager.GetSubsystems(_xrInputSubsystems);
            for (int i = 0; i < _xrInputSubsystems.Count; i++)
            {
                if (_xrInputSubsystems[i] != null)
                    _xrInputSubsystems[i].trackingOriginUpdated += HandleTrackingOriginUpdated;
            }
        }

        private void UnregisterTrackingOriginListeners()
        {
            for (int i = 0; i < _xrInputSubsystems.Count; i++)
            {
                if (_xrInputSubsystems[i] != null)
                    _xrInputSubsystems[i].trackingOriginUpdated -= HandleTrackingOriginUpdated;
            }

            _xrInputSubsystems.Clear();
        }

        private void HandleTrackingOriginUpdated(XRInputSubsystem subsystem)
        {
            if (!_isCalibrated)
                return;

            InvalidateCalibration(
                "Calibration invalidated.\nTracking origin changed.\nPlease look at the ChArUco board and recalibrate.");
        }

        private void InvalidateCalibration(string message)
        {
            if (!_isCalibrated && _calibrationInvalidated)
                return;

            if (_isRecording)
                StopRecording();

            if (_isInspecting)
            {
                _isInspecting = false;
                _inspectionObservations.Clear();
            }

            _isCalibrated = false;
            _calibrationInvalidated = true;
            _stabilityBuffer.Clear();
            _latestIntentResult = null;
            ResetIntentTargets();
            SetIntentOverlayVisible(false);

            SetMarkerObjectsVisibility(true);
            if (m_debugRenderer != null)
            {
                ApplyDebugRendererTexture(m_resultTexture, false);
                m_debugRenderer.gameObject.SetActive(true);
            }

            SetCalibrationWarningVisible(true, message);
            OVRInput.SetControllerVibration(1f, 0.8f, OVRInput.Controller.RTouch);
            Debug.LogWarning("<<< Calibration invalidated because XR tracking origin changed. Please recalibrate. >>>");
        }

        private void EnsureIntentOverlay()
        {
            if (_intentOverlayRoot != null)
            {
                AttachIntentOverlayToCamera();
                return;
            }

            _intentOverlayRoot = new GameObject("IntentPredictionOverlay");

            Canvas canvas = _intentOverlayRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 500;
            _intentOverlayRoot.AddComponent<CanvasScaler>();
            _intentOverlayRoot.AddComponent<GraphicRaycaster>();

            RectTransform canvasRect = canvas.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(280f, 170f);
            canvasRect.localScale = Vector3.one * 0.001f;

            GameObject panelObject = new GameObject("Panel");
            panelObject.transform.SetParent(_intentOverlayRoot.transform, false);
            Image panelImage = panelObject.AddComponent<Image>();
            panelImage.color = new Color(0.05f, 0.08f, 0.12f, 0.72f);

            RectTransform panelRect = panelObject.GetComponent<RectTransform>();
            panelRect.anchorMin = Vector2.zero;
            panelRect.anchorMax = Vector2.one;
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;

            GameObject textObject = new GameObject("Text");
            textObject.transform.SetParent(panelObject.transform, false);
            _intentOverlayText = textObject.AddComponent<Text>();
            _intentOverlayText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _intentOverlayText.fontSize = 20;
            _intentOverlayText.alignment = TextAnchor.UpperLeft;
            _intentOverlayText.color = new Color(0.92f, 0.97f, 1f, 1f);
            _intentOverlayText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _intentOverlayText.verticalOverflow = VerticalWrapMode.Overflow;
            _intentOverlayText.supportRichText = false;

            RectTransform textRect = textObject.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(14f, 12f);
            textRect.offsetMax = new Vector2(-14f, -12f);

            AttachIntentOverlayToCamera();
            _intentOverlayRoot.SetActive(false);
        }

        private void EnsureCalibrationWarningOverlay()
        {
            if (_calibrationWarningRoot != null)
            {
                AttachCalibrationWarningToCamera();
                return;
            }

            _calibrationWarningRoot = new GameObject("CalibrationWarningOverlay");

            Canvas canvas = _calibrationWarningRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 650;
            _calibrationWarningRoot.AddComponent<CanvasScaler>();
            _calibrationWarningRoot.AddComponent<GraphicRaycaster>();

            RectTransform canvasRect = canvas.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(420f, 140f);
            canvasRect.localScale = Vector3.one * 0.001f;

            GameObject panelObject = new GameObject("Panel");
            panelObject.transform.SetParent(_calibrationWarningRoot.transform, false);
            Image panelImage = panelObject.AddComponent<Image>();
            panelImage.color = new Color(0.34f, 0.08f, 0.08f, 0.88f);

            RectTransform panelRect = panelObject.GetComponent<RectTransform>();
            panelRect.anchorMin = Vector2.zero;
            panelRect.anchorMax = Vector2.one;
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;

            GameObject textObject = new GameObject("Text");
            textObject.transform.SetParent(panelObject.transform, false);
            _calibrationWarningText = textObject.AddComponent<Text>();
            _calibrationWarningText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _calibrationWarningText.fontSize = 24;
            _calibrationWarningText.alignment = TextAnchor.MiddleCenter;
            _calibrationWarningText.color = new Color(1f, 0.96f, 0.96f, 1f);
            _calibrationWarningText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _calibrationWarningText.verticalOverflow = VerticalWrapMode.Overflow;
            _calibrationWarningText.supportRichText = false;

            RectTransform textRect = textObject.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(16f, 12f);
            textRect.offsetMax = new Vector2(-16f, -12f);

            AttachCalibrationWarningToCamera();
            _calibrationWarningRoot.SetActive(false);
        }

        private void AttachCalibrationWarningToCamera()
        {
            if (_calibrationWarningRoot == null || Camera.main == null)
                return;

            Transform overlayTransform = _calibrationWarningRoot.transform;
            overlayTransform.SetParent(Camera.main.transform, false);
            overlayTransform.localPosition = new Vector3(0f, 0.08f, 0.7f);
            overlayTransform.localRotation = Quaternion.identity;
        }

        private void SetCalibrationWarningVisible(bool isVisible, string message)
        {
            EnsureCalibrationWarningOverlay();

            if (_calibrationWarningText != null)
                _calibrationWarningText.text = isVisible ? message : string.Empty;

            if (_calibrationWarningRoot != null)
                _calibrationWarningRoot.SetActive(isVisible);
        }

        private void AttachIntentOverlayToCamera()
        {
            if (_intentOverlayRoot == null || Camera.main == null)
                return;

            Transform overlayTransform = _intentOverlayRoot.transform;
            overlayTransform.SetParent(Camera.main.transform, false);
            overlayTransform.localPosition = new Vector3(0f, _intentOverlayVerticalOffset, _intentOverlayDistance);
            overlayTransform.localRotation = Quaternion.identity;
        }

        private void UpdateIntentOverlayText(IntentPredictionResult result)
        {
            if (!_showIntentPredictionOverlay)
                return;

            EnsureIntentOverlay();
            if (_intentOverlayText == null)
                return;

            if (!_isRecording)
            {
                _intentOverlayText.text = string.Empty;
                return;
            }

            var builder = new StringBuilder();
            builder.AppendLine("Intent Inference");

            if (result == null || result.TargetProbs == null || result.TargetProbs.Length == 0)
            {
                builder.AppendLine("warming up...");
                builder.Append("waiting for prediction");
                _intentOverlayText.text = builder.ToString();
                return;
            }

            int topIndex = result.TopTargetIndex();
            int topMarkerId = (topIndex >= 0 && topIndex < _intentTargetMarkerIds.Count)
                ? _intentTargetMarkerIds[topIndex]
                : -1;

            builder.Append("Top: ").Append(topMarkerId).AppendLine();
            builder.Append("Conf: ").Append(result.Confidence.ToString("F2"))
                .Append("  Dir: ").Append(result.Directedness.ToString("F2")).AppendLine();
            builder.Append("Idle: ").Append(result.IdleProb.ToString("F2"))
                .Append("  Ent: ").Append(result.TargetEntropy.ToString("F2")).AppendLine();
            builder.AppendLine("Probs:");

            for (int i = 0; i < _intentTargetMarkerIds.Count && i < result.TargetProbs.Length; i++)
            {
                builder.Append(_intentTargetMarkerIds[i])
                    .Append(": ")
                    .Append(result.TargetProbs[i].ToString("F2"));

                if (i < _intentTargetMarkerIds.Count - 1 && i < result.TargetProbs.Length - 1)
                    builder.AppendLine();
            }

            _intentOverlayText.text = builder.ToString();
        }

        // ==================== Obstacle Inspection ====================

        private void StartInspection()
        {
            if (m_arucoMarkerTracking == null)
            {
                Debug.LogError("<<< ArUcoMarkerTracking is not assigned! Cannot start inspection. >>>");
                return;
            }

            if (!m_arucoMarkerTracking.IsReady)
            {
                Debug.LogError("<<< ArUcoMarkerTracking is not initialized! >>>");
                return;
            }

            _isInspecting = true;
            _inspectionObservations.Clear();
            ResetIntentTargets();
            _latestIntentResult = null;

            // Show debug view with ArUco detection results so user can see what's being detected
            if (m_debugRenderer != null)
            {
                ApplyDebugRendererTexture(m_arucoResultTexture, _useTransparentInspectionDebugView);
                m_debugRenderer.gameObject.SetActive(true);
            }

            OVRInput.SetControllerVibration(1f, 0.3f, OVRInput.Controller.RTouch);
            Debug.Log("<<< OBSTACLE INSPECTION STARTED >>>");
            Debug.Log("<<< Walk around and look at whitelisted ArUco markers (0-5). Press B again to stop and save. >>>");
        }

        private void ProcessObstacleInspection()
        {
            // Detect ArUco markers in current camera frame
            m_arucoMarkerTracking.DetectMarker(m_passthroughCameraAccess.GetTexture(), m_arucoResultTexture);

            // Get world-space poses for all detected markers
            var detectedPoses = m_arucoMarkerTracking.GetAllDetectedMarkerPoses(m_cameraAnchor);

            foreach (var (markerId, worldPose) in detectedPoses)
            {
                if (!IsMarkerWhitelisted(markerId))
                    continue;

                // Transform from world space to calibrated-origin coordinate system
                Vector3 relativePos = Quaternion.Inverse(_charucoOriginPose.rotation) *
                                      (worldPose.position - _charucoOriginPose.position);
                Quaternion relativeRot = Quaternion.Inverse(_charucoOriginPose.rotation) * worldPose.rotation;
                Pose relativePose = new Pose(relativePos, relativeRot);

                // First time seeing this marker — haptic notification
                if (!_inspectionObservations.ContainsKey(markerId))
                {
                    _inspectionObservations[markerId] = new List<Pose>();
                    OVRInput.SetControllerVibration(0.5f, 0.3f, OVRInput.Controller.RTouch);
                    Debug.Log($"<<< New marker detected: ID {markerId} — position: {relativePos} >>>");
                }

                _inspectionObservations[markerId].Add(relativePose);
            }
        }

        private void StopInspection(bool startCaptureAfterwards = true)
        {
            _isInspecting = false;

            bool targetsConfigured = BuildIntentTargetsFromInspection();

            if (targetsConfigured)
            {
                SaveRoomSettingJson();
            }
            else
            {
                TryLoadPersistedRoomSetting();
            }

            // Restore debug renderer state
            if (m_debugRenderer != null)
            {
                ApplyDebugRendererTexture(m_resultTexture, false);
                m_debugRenderer.gameObject.SetActive(false);
            }

            _inspectionObservations.Clear();

            OVRInput.SetControllerVibration(1f, 0.3f, OVRInput.Controller.RTouch);
            Debug.Log("<<< OBSTACLE INSPECTION STOPPED >>>");

            if (targetsConfigured && startCaptureAfterwards && _autoStartRecordingAfterInspection)
            {
                Debug.Log("<<< Inspection complete. Starting formal motion capture with intent prediction. >>>");
                StartRecording();
            }
        }

        private void SaveRoomSettingJson()
        {
            bool hasFloorMarker = _floorReferenceTransform != null;
            if ((!_hasInspectionTargets || _intentTargetMarkerIds.Count == 0) && !hasFloorMarker)
            {
                Debug.LogWarning("<<< No active room setting to save. >>>");
                return;
            }

            var data = new RoomSettingData
            {
                updatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                markers = new RoomSettingMarkerEntry[_intentTargetMarkerIds.Count]
            };

            if (hasFloorMarker)
            {
                int floorObservationCount = _inspectionObservations.TryGetValue(_floorReferenceMarkerId, out List<Pose> floorObservations)
                    ? floorObservations.Count
                    : 0;

                data.floorMarker = new RoomSettingMarkerEntry
                {
                    markerId = _floorReferenceMarkerId,
                    relativePosition = _floorReferenceTransform.localPosition,
                    relativeRotation = _floorReferenceTransform.localRotation,
                    numObservations = floorObservationCount
                };
                ApplySemanticMetadata(data.floorMarker);
            }

            for (int i = 0; i < _intentTargetMarkerIds.Count; i++)
            {
                int markerId = _intentTargetMarkerIds[i];
                Transform targetTransform = _intentTargetTransforms[i];
                int numObservations = _inspectionObservations.TryGetValue(markerId, out List<Pose> observations)
                    ? observations.Count
                    : 0;

                data.markers[i] = new RoomSettingMarkerEntry
                {
                    markerId = markerId,
                    relativePosition = targetTransform.localPosition,
                    relativeRotation = targetTransform.localRotation,
                    numObservations = numObservations
                };
                ApplySemanticMetadata(data.markers[i]);
            }

            string json = JsonUtility.ToJson(data, true);
            string localFilePath = GetLocalRoomSettingFilePath();
            File.WriteAllText(localFilePath, json);

            Debug.Log($"<<< Room setting JSON updated: {localFilePath} >>>");

            Debug.Log($"<<< Total active targets: {data.markers.Length}, floor marker present: {hasFloorMarker} >>>");
        }

        private bool BuildIntentTargetsFromInspection()
        {
            if (_inspectionObservations.Count == 0)
            {
                Debug.LogWarning("<<< Inspection finished without any whitelisted markers. Intent prediction targets were not created. >>>");
                _hasInspectionTargets = false;
                return false;
            }

            EnsureIntentPredictionManager();

            if (_intentTargetRoot != null)
            {
                ClearSemanticAnchors();
                Destroy(_intentTargetRoot.gameObject);
            }

            GameObject rootObject = new GameObject("IntentTargetsRoot");
            _intentTargetRoot = rootObject.transform;
            _intentTargetRoot.SetPositionAndRotation(_charucoOriginPose.position, _charucoOriginPose.rotation);

            _intentTargetMarkerIds.Clear();
            _intentTargetTransforms.Clear();

            if (_inspectionObservations.TryGetValue(_floorReferenceMarkerId, out List<Pose> floorObservations) &&
                floorObservations != null &&
                floorObservations.Count > 0)
            {
                Pose averagedFloorPose = AveragePose(floorObservations);
                SetFloorReferenceMarkerPose(averagedFloorPose);
                Debug.Log(
                    $"<<< Floor reference configured — marker {_floorReferenceMarkerId}, relativePos: {averagedFloorPose.position}, " +
                    $"worldPos: {_floorReferenceTransform.position}, observations: {floorObservations.Count} >>>");
            }
            else
            {
                ClearFloorReferenceMarker();
                Debug.LogWarning($"<<< Floor reference marker {_floorReferenceMarkerId} was not observed during inspection. >>>");
            }

            List<int> sortedMarkerIds = new List<int>(_inspectionObservations.Keys);
            sortedMarkerIds.Sort();

            foreach (int markerId in sortedMarkerIds)
            {
                if (markerId == _floorReferenceMarkerId)
                    continue;

                List<Pose> observations = _inspectionObservations[markerId];
                if (observations == null || observations.Count == 0)
                    continue;

                Pose averagedRelativePose = AveragePose(observations);
                GameObject targetObject = new GameObject($"IntentTarget_{markerId}");
                Transform targetTransform = targetObject.transform;
                targetTransform.SetParent(_intentTargetRoot, false);
                targetTransform.localPosition = averagedRelativePose.position;
                targetTransform.localRotation = averagedRelativePose.rotation;

                _intentTargetMarkerIds.Add(markerId);
                _intentTargetTransforms.Add(targetTransform);

                Debug.Log(
                    $"<<< Intent target configured — marker {markerId}, relativePos: {averagedRelativePose.position}, " +
                    $"worldPos: {targetTransform.position}, observations: {observations.Count} >>>");
            }

            _hasInspectionTargets = _intentTargetTransforms.Count > 0;
            if (!_hasInspectionTargets)
            {
                Debug.LogWarning("<<< No valid intent targets remained after averaging inspection observations. >>>");
                return false;
            }

            _intentPredictionManager.weightsFileName = _intentWeightsFileName;
            _intentPredictionManager.SetTargets(_intentTargetTransforms.ToArray());
            RebuildSemanticAnchors();

            return true;
        }

        private bool TryLoadPersistedRoomSetting()
        {
            if (!_isCalibrated)
                return false;

            List<string> filePaths = GetRoomSettingLoadFilePaths();
            for (int i = 0; i < filePaths.Count; i++)
            {
                string filePath = filePaths[i];
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                    continue;

                try
                {
                    string json = File.ReadAllText(filePath);
                    RoomSettingData data = JsonUtility.FromJson<RoomSettingData>(json);
                    if (data == null || data.markers == null || data.markers.Length == 0)
                    {
                        Debug.LogWarning($"<<< Room setting JSON exists but contains no markers: {filePath} >>>");
                        continue;
                    }

                    ApplyRoomSettingData(data);
                    Debug.Log($"<<< Loaded persisted room setting JSON: {filePath} >>>");
                    return true;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"<<< Failed to load room setting JSON '{filePath}': {ex.Message} >>>");
                }
            }

            return false;
        }

        private void ApplyRoomSettingData(RoomSettingData data)
        {
            EnsureIntentPredictionManager();

            if (_intentTargetRoot != null)
            {
                ClearSemanticAnchors();
                Destroy(_intentTargetRoot.gameObject);
            }

            GameObject rootObject = new GameObject("IntentTargetsRoot");
            _intentTargetRoot = rootObject.transform;
            _intentTargetRoot.SetPositionAndRotation(_charucoOriginPose.position, _charucoOriginPose.rotation);

            _intentTargetMarkerIds.Clear();
            _intentTargetTransforms.Clear();

            if (data.floorMarker != null)
                SetFloorReferenceMarkerPose(new Pose(data.floorMarker.relativePosition, data.floorMarker.relativeRotation));
            else
                ClearFloorReferenceMarker();

            foreach (RoomSettingMarkerEntry marker in data.markers)
            {
                if (marker == null)
                    continue;

                if (marker.markerId == _floorReferenceMarkerId)
                {
                    SetFloorReferenceMarkerPose(new Pose(marker.relativePosition, marker.relativeRotation));
                    continue;
                }

                GameObject targetObject = new GameObject($"IntentTarget_{marker.markerId}");
                Transform targetTransform = targetObject.transform;
                targetTransform.SetParent(_intentTargetRoot, false);
                targetTransform.localPosition = marker.relativePosition;
                targetTransform.localRotation = marker.relativeRotation;

                _intentTargetMarkerIds.Add(marker.markerId);
                _intentTargetTransforms.Add(targetTransform);
            }

            _hasInspectionTargets = _intentTargetTransforms.Count > 0;
            if (_hasInspectionTargets)
            {
                _intentPredictionManager.weightsFileName = _intentWeightsFileName;
                _intentPredictionManager.SetTargets(_intentTargetTransforms.ToArray());
            }

            RebuildSemanticAnchors();
        }

        private List<string> GetRoomSettingLoadFilePaths()
        {
            return new List<string> { GetLocalRoomSettingFilePath() };
        }

        private string GetLocalRoomSettingFilePath()
        {
            return Path.Combine(Application.persistentDataPath, _roomSettingFileName);
        }

        private Pose AveragePose(List<Pose> observations)
        {
            Vector3 avgPos = Vector3.zero;
            foreach (var pose in observations)
                avgPos += pose.position;
            avgPos /= observations.Count;

            Vector4 quatAccum = Vector4.zero;
            Quaternion refRot = observations[0].rotation;
            foreach (var pose in observations)
            {
                Quaternion q = pose.rotation;
                if (Quaternion.Dot(refRot, q) < 0f)
                    q = new Quaternion(-q.x, -q.y, -q.z, -q.w);

                quatAccum.x += q.x;
                quatAccum.y += q.y;
                quatAccum.z += q.z;
                quatAccum.w += q.w;
            }

            quatAccum /= observations.Count;
            quatAccum.Normalize();
            Quaternion avgRot = new Quaternion(quatAccum.x, quatAccum.y, quatAccum.z, quatAccum.w);

            return new Pose(avgPos, avgRot);
        }

        private bool IsMarkerWhitelisted(int markerId)
        {
            return _markerWhitelist.Contains(markerId);
        }

        private void ResetIntentTargets()
        {
            _hasInspectionTargets = false;
            _intentTargetMarkerIds.Clear();
            _intentTargetTransforms.Clear();
            ClearFloorReferenceMarker();
            ClearSemanticAnchors();

            if (_intentTargetRoot != null)
            {
                Destroy(_intentTargetRoot.gameObject);
                _intentTargetRoot = null;
            }
        }

        private void SetFloorReferenceMarkerPose(Pose relativePose)
        {
            if (_intentTargetRoot == null)
                return;

            if (_floorReferenceTransform == null)
            {
                GameObject floorMarkerObject = new GameObject($"FloorReference_{_floorReferenceMarkerId}");
                _floorReferenceTransform = floorMarkerObject.transform;
                _floorReferenceTransform.SetParent(_intentTargetRoot, false);
            }

            _floorReferenceTransform.localPosition = relativePose.position;
            _floorReferenceTransform.localRotation = relativePose.rotation;
        }

        private void ClearFloorReferenceMarker()
        {
            if (_floorReferenceTransform == null)
                return;

            Destroy(_floorReferenceTransform.gameObject);
            _floorReferenceTransform = null;
        }

        private void ApplySemanticMetadata(RoomSettingMarkerEntry entry)
        {
            if (entry == null)
                return;

            MarkerSemanticDefinition definition = GetSemanticDefinition(entry.markerId);
            entry.semanticKind = (int)definition.semanticKind;
            entry.semanticLabel = definition.semanticKind.ToString();
            entry.sizeMeters = definition.sizeMeters;
            entry.markerAtTopCenter = definition.markerAtTopCenter;
            entry.localLengthAxis = definition.localLengthAxis;
            entry.localWidthAxis = definition.localWidthAxis;
            entry.semanticDescription = definition.description;
        }

        private MarkerSemanticDefinition GetSemanticDefinition(int markerId)
        {
            if (_markerSemantics != null)
            {
                for (int i = 0; i < _markerSemantics.Count; i++)
                {
                    MarkerSemanticDefinition definition = _markerSemantics[i];
                    if (definition != null && definition.markerId == markerId)
                        return NormalizeSemanticDefinition(definition, markerId);
                }
            }

            if (markerId == _floorReferenceMarkerId)
            {
                return new MarkerSemanticDefinition
                {
                    markerId = markerId,
                    semanticKind = MarkerSemanticKind.Floor,
                    description = "Floor reference"
                };
            }

            if (markerId == _chairMarkerId)
            {
                return new MarkerSemanticDefinition
                {
                    markerId = markerId,
                    semanticKind = MarkerSemanticKind.Chair,
                    description = "Chair"
                };
            }

            return new MarkerSemanticDefinition
            {
                markerId = markerId,
                semanticKind = MarkerSemanticKind.Generic,
                description = "Generic target"
            };
        }

        private static MarkerSemanticDefinition NormalizeSemanticDefinition(MarkerSemanticDefinition source, int markerId)
        {
            return new MarkerSemanticDefinition
            {
                markerId = markerId,
                semanticKind = source.semanticKind,
                sizeMeters = source.sizeMeters,
                markerAtTopCenter = source.markerAtTopCenter,
                localLengthAxis = source.localLengthAxis.sqrMagnitude > 1e-8f ? source.localLengthAxis : Vector3.right,
                localWidthAxis = source.localWidthAxis.sqrMagnitude > 1e-8f ? source.localWidthAxis : Vector3.up,
                description = source.description
            };
        }

        public bool IsChairMarker(int markerId)
        {
            return GetSemanticDefinition(markerId).semanticKind == MarkerSemanticKind.Chair;
        }

        public bool IsFloorMarker(int markerId)
        {
            return markerId == _floorReferenceMarkerId ||
                   GetSemanticDefinition(markerId).semanticKind == MarkerSemanticKind.Floor;
        }

        public bool TryGetMarkerSemanticInfo(
            int markerId,
            out string semanticLabel,
            out Vector2 sizeMeters,
            out bool markerAtTopCenter,
            out Vector3 localLengthAxis,
            out Vector3 localWidthAxis,
            out string description)
        {
            MarkerSemanticDefinition definition = GetSemanticDefinition(markerId);
            semanticLabel = definition.semanticKind.ToString();
            sizeMeters = definition.sizeMeters;
            markerAtTopCenter = definition.markerAtTopCenter;
            localLengthAxis = definition.localLengthAxis;
            localWidthAxis = definition.localWidthAxis;
            description = definition.description;
            return definition.semanticKind != MarkerSemanticKind.Generic;
        }

        private void RebuildSemanticAnchors()
        {
            ClearSemanticAnchors();

            if (_intentTargetRoot == null)
                return;

            bool createdAnyChairAnchor = false;
            for (int i = 0; i < _intentTargetMarkerIds.Count; i++)
            {
                int markerId = _intentTargetMarkerIds[i];
                if (!IsChairMarker(markerId))
                    continue;

                Transform chairMarker = FindIntentTargetTransform(markerId);
                if (chairMarker == null)
                    continue;

                EnsureSemanticAnchorRoot();
                CreateChairSeatAnchor(markerId, chairMarker);
                createdAnyChairAnchor = true;
            }

            if (!createdAnyChairAnchor)
                Debug.Log("<<< No semantic chair markers are part of the current intent targets. No seat anchors created. >>>");
        }

        private Transform FindIntentTargetTransform(int markerId)
        {
            for (int i = 0; i < _intentTargetMarkerIds.Count && i < _intentTargetTransforms.Count; i++)
            {
                if (_intentTargetMarkerIds[i] == markerId)
                    return _intentTargetTransforms[i];
            }

            return null;
        }

        private void EnsureSemanticAnchorRoot()
        {
            if (_semanticAnchorRoot != null)
                return;

            GameObject rootObject = new GameObject("SemanticAnchorsRoot");
            _semanticAnchorRoot = rootObject.transform;
            _semanticAnchorRoot.SetParent(_intentTargetRoot, false);
        }

        private void CreateChairSeatAnchor(int markerId, Transform chairMarker)
        {
            Vector3 chairBackDirection = ResolveChairBackDirection(chairMarker);
            Vector3 avatarFaceDirection = -chairBackDirection;
            Vector3 seatPosition =
                chairMarker.position +
                chairBackDirection * _chairSeatBackOffsetMeters +
                Vector3.up * _chairSeatVerticalOffsetMeters;
            Quaternion seatRotation = Quaternion.LookRotation(avatarFaceDirection, Vector3.up);

            GameObject anchorObject = new GameObject($"SeatAnchor_{markerId}");
            Transform seatAnchor = anchorObject.transform;
            seatAnchor.SetParent(_semanticAnchorRoot, true);
            seatAnchor.SetPositionAndRotation(seatPosition, seatRotation);
            _chairSeatAnchorsByMarkerId[markerId] = seatAnchor;

            if (_showSeatAnchorVisualization)
                CreateSeatAnchorVisualization(seatAnchor);

            Debug.Log(
                $"<<< Semantic chair configured — marker {markerId}, markerWorldPos: {FormatVector3(chairMarker.position)}, " +
                $"chairBackDir: {FormatVector3(chairBackDirection)}, avatarFaceDir: {FormatVector3(avatarFaceDirection)}, " +
                $"seatAnchorPos: {FormatVector3(seatAnchor.position)}, seatAnchorYaw: {seatAnchor.eulerAngles.y:F1} >>>");
        }

        private Vector3 ResolveChairBackDirection(Transform chairMarker)
        {
            Vector3 localAxis = _chairBackAxisLocal.sqrMagnitude > 1e-8f
                ? _chairBackAxisLocal.normalized
                : Vector3.up;
            Vector3 backDirection = ProjectOntoGround(chairMarker.TransformDirection(localAxis));
            if (backDirection.sqrMagnitude > 1e-8f)
                return backDirection.normalized;

            backDirection = ProjectOntoGround(chairMarker.up);
            if (backDirection.sqrMagnitude > 1e-8f)
                return backDirection.normalized;

            backDirection = ProjectOntoGround(chairMarker.forward);
            if (backDirection.sqrMagnitude > 1e-8f)
                return backDirection.normalized;

            return Vector3.forward;
        }

        private void CreateSeatAnchorVisualization(Transform seatAnchor)
        {
            GameObject visualRoot = new GameObject("SeatAnchorVisualization");
            visualRoot.transform.SetParent(seatAnchor, false);
            visualRoot.transform.localPosition = Vector3.zero;
            visualRoot.transform.localRotation = Quaternion.identity;
            visualRoot.transform.localScale = Vector3.one;

            GameObject center = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            center.name = "SeatAnchorCenter";
            center.transform.SetParent(visualRoot.transform, false);
            center.transform.localPosition = Vector3.zero;
            center.transform.localRotation = Quaternion.identity;
            center.transform.localScale = Vector3.one * Mathf.Max(_seatAnchorSphereScale, 0.01f);
            RemoveCollider(center);
            ApplySemanticColor(center, new Color(0.1f, 0.95f, 0.45f, 0.9f));

            float arrowLength = Mathf.Max(_seatAnchorForwardArrowLength, 0.05f);
            GameObject arrow = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            arrow.name = "AvatarFacingDirection";
            arrow.transform.SetParent(visualRoot.transform, false);
            arrow.transform.localPosition = new Vector3(0f, 0f, arrowLength * 0.5f);
            arrow.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            arrow.transform.localScale = new Vector3(0.015f, arrowLength * 0.5f, 0.015f);
            RemoveCollider(arrow);
            ApplySemanticColor(arrow, new Color(0.1f, 0.55f, 1.0f, 0.9f));

            GameObject tip = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            tip.name = "AvatarFacingTip";
            tip.transform.SetParent(visualRoot.transform, false);
            tip.transform.localPosition = new Vector3(0f, 0f, arrowLength);
            tip.transform.localRotation = Quaternion.identity;
            tip.transform.localScale = Vector3.one * Mathf.Max(_seatAnchorSphereScale * 0.55f, 0.01f);
            RemoveCollider(tip);
            ApplySemanticColor(tip, new Color(0.1f, 0.55f, 1.0f, 0.9f));

            StartCoroutine(HideSeatAnchorVisualizationAfterDelay(visualRoot));
        }

        private IEnumerator HideSeatAnchorVisualizationAfterDelay(GameObject visualRoot)
        {
            float delay = Mathf.Max(_seatAnchorVisualizationLifetimeSeconds, 0f);
            if (delay > 0f)
                yield return new WaitForSeconds(delay);

            if (visualRoot != null)
                visualRoot.SetActive(false);
        }

        private void ClearSemanticAnchors()
        {
            _chairSeatAnchorsByMarkerId.Clear();

            if (_semanticAnchorRoot == null)
                return;

            Destroy(_semanticAnchorRoot.gameObject);
            _semanticAnchorRoot = null;
        }

        private static Vector3 ProjectOntoGround(Vector3 value)
        {
            value.y = 0f;
            return value;
        }

        private static void RemoveCollider(GameObject gameObject)
        {
            Collider collider = gameObject.GetComponent<Collider>();
            if (collider != null)
                UnityEngine.Object.Destroy(collider);
        }

        private static void ApplySemanticColor(GameObject gameObject, Color color)
        {
            Renderer renderer = gameObject.GetComponent<Renderer>();
            if (renderer == null)
                return;

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");
            if (shader == null)
                shader = Shader.Find("Standard");

            Material material = new Material(shader);
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);
            renderer.sharedMaterial = material;
        }

        private void EnsureIntentPredictionManager()
        {
            if (_intentPredictionManager == null)
            {
                _intentPredictionManager = GetComponent<IntentPredictionManager>();
                if (_intentPredictionManager == null)
                    _intentPredictionManager = gameObject.AddComponent<IntentPredictionManager>();
            }

            _intentPredictionManager.weightsFileName = _intentWeightsFileName;
            _intentPredictionManager.useLocalTargetPositions = true;
            _intentPredictionManager.OnNewResult -= HandleIntentPredictionResult;
            _intentPredictionManager.OnNewResult += HandleIntentPredictionResult;
        }

        // ==================== ChArUco Marker Tracking ====================

        private void ProcessMarkerTracking()
        {
            m_charucoMarkerTracking.DetectMarker(m_passthroughCameraAccess.GetTexture(), m_resultTexture);
            m_charucoMarkerTracking.EstimatePose(_arObject, m_cameraAnchor);
        }

        private void SetMarkerObjectsVisibility(bool isVisible)
        {
            if (_arObject != null)
            {
                var rendererList = _arObject.GetComponentsInChildren<Renderer>(true);
                foreach (var meshRenderer in rendererList)
                {
                    meshRenderer.enabled = isVisible;
                }
            }
        }

        // ==================== Initialization ====================

        private void CreateCameraAnchor()
        {
            GameObject anchorObject = new GameObject("CameraAnchor");
            m_cameraAnchor = anchorObject.transform;
        }

        private IEnumerator InitializeCamera()
        {
            while (!m_passthroughCameraAccess.IsPlaying)
                yield return null;
            yield return null;
        }

        private void InitializeMarkerTracking()
        {
            var intrinsics = m_passthroughCameraAccess.Intrinsics;
            var cx = intrinsics.PrincipalPoint.x;
            var cy = intrinsics.PrincipalPoint.y;
            var fx = intrinsics.FocalLength.x;
            var fy = intrinsics.FocalLength.y;
            var width = intrinsics.SensorResolution.x;
            var height = intrinsics.SensorResolution.y;

            var currentResolution = m_passthroughCameraAccess.CurrentResolution;
            Debug.Log($"Camera Intrinsics - fx: {fx}, fy: {fy}, cx: {cx}, cy: {cy}, width: {width}, height: {height}");
            Debug.Log($"Current Camera Resolution - width: {currentResolution.x}, height: {currentResolution.y}");

            if (currentResolution.x != width || currentResolution.y != height)
            {
                float scaleX = (float)currentResolution.x / width;
                float scaleY = (float)currentResolution.y / height;
                fx *= scaleX;
                fy *= scaleY;
                cx *= scaleX;
                cy *= scaleY;
                width = currentResolution.x;
                height = currentResolution.y;
            }

            // Initialize ChArUco tracker
            m_charucoMarkerTracking.Initialize(width, height, cx, cy, fx, fy);
            ConfigureResultTexture(width, height);

            // Initialize ArUco tracker with the same camera parameters
            if (m_arucoMarkerTracking != null)
            {
                m_arucoMarkerTracking.Initialize(width, height, cx, cy, fx, fy);

                int arucoDivideNumber = m_arucoMarkerTracking.DivideNumber;
                m_arucoResultTexture = new Texture2D(
                    width / arucoDivideNumber,
                    height / arucoDivideNumber,
                    TextureFormat.RGB24, false);

                Debug.Log($"<<< ArUco tracker initialized. DivideNumber: {arucoDivideNumber} >>>");
            }
            else
            {
                Debug.LogWarning("<<< ArUcoMarkerTracking not assigned. Obstacle inspection will be unavailable. >>>");
            }
        }

        private void ConfigureResultTexture(int width, int height)
        {
            int divideNumber = m_charucoMarkerTracking.DivideNumber;
            m_resultTexture = new Texture2D(width / divideNumber, height / divideNumber, TextureFormat.RGB24, false);
            if (m_debugRenderer != null)
                ApplyDebugRendererTexture(m_resultTexture, false);
        }

        private void UpdateCameraPoses()
        {
            var cameraPose = m_passthroughCameraAccess.GetCameraPose();
            m_cameraAnchor.position = cameraPose.position;
            m_cameraAnchor.rotation = cameraPose.rotation;
        }

        // ==================== Cleanup ====================

        private void OnDisable()
        {
            UnregisterTrackingOriginListeners();
            if (_isRecording) StopRecording();
            if (_isInspecting) StopInspection(false);
        }

        private void OnDestroy()
        {
            UnregisterTrackingOriginListeners();
            if (_isRecording) StopRecording();
            if (_isInspecting) StopInspection(false);

            if (_intentPredictionManager != null)
                _intentPredictionManager.OnNewResult -= HandleIntentPredictionResult;

            if (_intentTargetRoot != null)
                Destroy(_intentTargetRoot.gameObject);

            if (_intentOverlayRoot != null)
                Destroy(_intentOverlayRoot);

            if (_calibrationWarningRoot != null)
                Destroy(_calibrationWarningRoot);
        }

        // ==================== Public API for Network Layer ====================
        // Expose calibration and tracking state through read-only properties.

        /// <summary>True once the ChArUco board pose has stabilized and calibration is complete.</summary>
        public bool IsCalibrated => _isCalibrated;

        /// <summary>
        /// The origin pose in world space, fixed at the end of calibration.
        /// All relative positions and rotations use this reference frame.
        /// </summary>
        public Pose CalibrationOriginPose => _charucoOriginPose;

        /// <summary>True while recording head tracking data. Press A to toggle recording.</summary>
        public bool IsRecording => _isRecording;

        /// <summary>True if room inspection produced valid targets for intent prediction.</summary>
        public bool HasInspectionTargets => _hasInspectionTargets;

        /// <summary>
        /// Read-only list of ArUco marker IDs for the current intent targets,
        /// in the same order as IntentPredictionResult.TargetProbs.
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<int> IntentTargetMarkerIds =>
            _intentTargetMarkerIds.AsReadOnly();

        /// <summary>
        /// Read-only list of current target transforms,
        /// in the same order as IntentTargetMarkerIds.
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<Transform> IntentTargetTransforms =>
            _intentTargetTransforms.AsReadOnly();

        public int FloorReferenceMarkerId => _floorReferenceMarkerId;

        public bool HasFloorReferenceMarker => _floorReferenceTransform != null;

        public bool TryGetFloorReferenceWorldPose(out Pose pose)
        {
            if (_floorReferenceTransform != null)
            {
                pose = new Pose(_floorReferenceTransform.position, _floorReferenceTransform.rotation);
                return true;
            }

            pose = default;
            return false;
        }

        public int ChairMarkerId => _chairMarkerId;

        public bool TryGetChairSeatAnchorWorldPose(int markerId, out Pose pose)
        {
            if (_chairSeatAnchorsByMarkerId.TryGetValue(markerId, out Transform seatAnchor) && seatAnchor != null)
            {
                pose = new Pose(seatAnchor.position, seatAnchor.rotation);
                return true;
            }

            pose = default;
            return false;
        }

        /// <summary>
        /// The intent prediction manager.
        /// Read LatestResult directly or subscribe to OnNewResult.
        /// </summary>
        public IntentPredictionManager IntentPredictionManagerRef => _intentPredictionManager;
    }
}
#endif

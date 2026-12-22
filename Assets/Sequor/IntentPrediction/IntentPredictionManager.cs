// IntentPredictionManager.cs
//
// MonoBehaviour that drives intent prediction on a DEDICATED BACKGROUND THREAD.
// The Unity render loop and MR passthrough are never blocked.
//
// ── Threading model ──────────────────────────────────────────────────────────
//   Main thread  : calls AddSensorFrame() each Update; reads LatestResult.
//   Infer thread : waits for new frames via SemaphoreSlim, runs pure math,
//                  stores result under a lock.
//   All Unity API access (Transform, Time, Application) is confined to the
//   main thread.  The background thread only touches plain C# data structs.
// ─────────────────────────────────────────────────────────────────────────────
//
// Usage:
//   1. Attach to a persistent GameObject.
//   2. Assign targetTransforms in the order used for the output probabilities.
//   3. Each frame call AddSensorFrame() with head-tracking data.
//   4. Read LatestResult or subscribe to OnNewResult.

using System;
using System.Collections;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.Networking;

namespace IntentPrediction
{
    public sealed class IntentPredictionManager : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────────
        [Tooltip("JSON file name WITHOUT extension, placed in Assets/StreamingAssets/")]
        public string weightsFileName = "intent_model_weights";

        [Tooltip("Navigation targets in the same order as the output probabilities.")]
        public Transform[] targetTransforms;

        [Tooltip("When enabled, uses target local positions instead of world positions for inference.")]
        public bool useLocalTargetPositions = false;

        // ── Public output (safe to read from main thread) ─────────────────────
        /// <summary>Most recent prediction. Updated each inference step. Never null after init.</summary>
        public IntentPredictionResult LatestResult { get; private set; }

        /// <summary>
        /// Fired on the MAIN THREAD (via Update) when a new prediction is ready.
        /// Safe to access Unity objects inside this callback.
        /// </summary>
        public event Action<IntentPredictionResult> OnNewResult;

        /// <summary>True once the background thread has loaded weights and is ready.</summary>
        public bool IsReady { get; private set; }

        // ── Dynamic target reconfiguration ───────────────────────────────────
        // Pending reinit request (main thread → bg thread)
        private Transform[] _pendingTargets;
        private volatile bool _reinitRequested;
        private readonly object _reinitLock = new object();

        /// <summary>
        /// Assign targets on the main thread. Once inference starts, keep the
        /// target count and ordering fixed. Replacing transforms does not resize
        /// the shared buffer or reset the belief for new marker identities.
        /// </summary>
        public void SetTargets(Transform[] newTargets)
        {
            if (newTargets == null || newTargets.Length == 0)
            {
                Debug.LogWarning("[IntentPrediction] SetTargets called with empty array — ignored.");
                return;
            }

            if (!_threadStarted)
            {
                targetTransforms = newTargets;
                _targetPosCache = new Vector3[targetTransforms.Length];
                _startThreadWhenWeightsReady = true;
                BeginWeightsLoadIfNeeded();
                TryStartThreadIfReady();
                return;
            }

            lock (_reinitLock)
            {
                _pendingTargets  = newTargets;
                _reinitRequested = true;
            }
            // Wake the bg thread so it picks up the reinit immediately
            if (_frameSem.CurrentCount == 0)
                try { _frameSem.Release(); } catch { }
        }

        // ── Internal sensor frame ─────────────────────────────────────────────
        private struct SensorFrame
        {
            public Vector3    Position;
            public Quaternion Rotation;
            public Vector3    Velocity;
            public Vector3    AngularVelocity;
            public double     Timestamp;
        }

        // Single-slot mailbox: main thread writes, background thread reads.
        // Only the latest frame is kept — old unprocessed frames are overwritten.
        private SensorFrame _pendingFrame;
        private bool        _frameReady;
        private readonly object _frameLock = new object();
        private readonly SemaphoreSlim _frameSem = new SemaphoreSlim(0, 1);

        // Target position cache: written by main thread (Update), read by bg thread.
        private Vector3[]    _targetPosCache;
        private readonly object _targetPosLock = new object();

        // Result mailbox: written by bg thread, flushed to LatestResult in Update.
        private IntentPredictionResult _bgResult;
        private bool _resultPending;
        private readonly object _resultLock = new object();

        // ── Background thread ─────────────────────────────────────────────────
        private Thread _thread;
        private volatile bool _running;
        private bool _threadStarted;
        private string _weightsJsonCache;
        private bool _weightsLoadStarted;
        private bool _weightsLoadCompleted;
        private bool _weightsLoadFailed;
        private bool _startThreadWhenWeightsReady;

        // ── MonoBehaviour lifecycle ───────────────────────────────────────────

        private void Awake()
        {
            _targetPosCache = new Vector3[targetTransforms?.Length ?? 0];
        }

        private void Start()
        {
            BeginWeightsLoadIfNeeded();

            if (targetTransforms != null && targetTransforms.Length > 0)
            {
                _startThreadWhenWeightsReady = true;
                TryStartThreadIfReady();
            }
            else
            {
                Debug.Log("[IntentPrediction] Waiting for runtime targets before starting inference.");
            }
        }

        private void Update()
        {
            // ── apply pending reinit (swap target array on main thread) ────────
            lock (_reinitLock)
            {
                if (_reinitRequested)
                {
                    targetTransforms = _pendingTargets;
                    _targetPosCache  = new Vector3[targetTransforms.Length];
                    _reinitRequested = false;
                }
            }

            if (!_threadStarted || targetTransforms == null || targetTransforms.Length == 0)
                return;

            // ── snapshot target positions for the bg thread ───────────────────
            for (int i = 0; i < targetTransforms.Length; i++)
                if (targetTransforms[i] != null)
                    _targetPosCache[i] = useLocalTargetPositions
                        ? targetTransforms[i].localPosition
                        : targetTransforms[i].position;
            lock (_targetPosLock)
                Array.Copy(_targetPosCache, GetSharedTargetPosBuffer(), targetTransforms.Length);

            // ── flush bg result to main-thread properties ─────────────────────
            IntentPredictionResult pending = null;
            lock (_resultLock)
            {
                if (_resultPending) { pending = _bgResult; _resultPending = false; }
            }
            if (pending != null)
            {
                LatestResult = pending;
                OnNewResult?.Invoke(pending);
            }
        }

        private void OnDestroy()
        {
            if (!_threadStarted)
                return;

            _running = false;
            try { _frameSem.Release(); } catch { }
            _thread?.Join(500);
        }

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>
        /// Call once per Update() from your head-tracking / avatar controller.
        /// position, velocity : world-space, metres.
        /// rotation           : head orientation.
        /// angularVelocity    : rad/s (e.g. OVRCameraRig's angular velocity).
        /// </summary>
        public void AddSensorFrame(
            Vector3 position, Quaternion rotation,
            Vector3 velocity, Vector3 angularVelocity)
        {
            lock (_frameLock)
            {
                _pendingFrame = new SensorFrame
                {
                    Position        = position,
                    Rotation        = rotation,
                    Velocity        = velocity,
                    AngularVelocity = angularVelocity,
                    Timestamp       = Time.timeAsDouble,
                };
                _frameReady = true;
            }
            // Signal the bg thread; if it's already awake (semaphore > 0) skip.
            if (_frameSem.CurrentCount == 0)
                try { _frameSem.Release(); } catch { }
        }

        // ── Background inference loop ─────────────────────────────────────────

        private void InferenceLoop()
        {
            // All weight loading / allocation happens here — off the main thread.
            ModelWeights weights = TryLoadWeights();
            if (weights == null) return;

            int nTargets = targetTransforms.Length;
            var extractor = new OnlineFeatureExtractor();
            var engine    = new IntentInferenceEngine();
            engine.LoadWeights(weights);
            engine.Initialize(nTargets);

            float[]   ptFeatures = new float[nTargets * 10];
            float[]   glFeatures = new float[8];
            Vector3[] targetPos  = new Vector3[nTargets];

            // shared buffer used for target-position exchange
            _sharedTargetPosBuffer = new Vector3[nTargets];

            IsReady = true;

            while (_running)
            {
                _frameSem.Wait();   // block until main thread delivers a frame
                if (!_running) break;

                // ── handle dynamic target reconfiguration ─────────────────────
                if (_reinitRequested)
                {
                    // Wait for Update() to apply the swap (it clears _reinitRequested)
                    // then re-read nTargets from the shared buffer size
                    System.Threading.Thread.Sleep(1);
                }
                // Re-read nTargets in case SetTargets() was called
                int newN;
                lock (_targetPosLock) newN = _sharedTargetPosBuffer?.Length ?? nTargets;
                if (newN != nTargets)
                {
                    nTargets  = newN;
                    targetPos = new Vector3[nTargets];
                    ptFeatures = new float[nTargets * 10];
                    extractor = new OnlineFeatureExtractor();   // reset history
                    engine.Initialize(nTargets);                // reset HMM state
                    Debug.Log($"[IntentPrediction] Re-initialised for {nTargets} targets.");
                }

                // Drain mailbox — take the latest frame only
                SensorFrame frame;
                bool hasFrame;
                lock (_frameLock)
                {
                    hasFrame    = _frameReady;
                    frame       = _pendingFrame;
                    _frameReady = false;
                }
                if (!hasFrame) continue;

                // Copy target positions (written by main thread in Update)
                lock (_targetPosLock)
                    Array.Copy(_sharedTargetPosBuffer, targetPos, nTargets);

                // Push sensor data into rolling feature buffer
                extractor.Push(
                    frame.Position, frame.Rotation,
                    frame.Velocity, frame.AngularVelocity,
                    frame.Timestamp);

                if (extractor.Count < 2) continue;  // need ≥2 frames for derivatives

                // Compute features
                extractor.ComputeFeatures(targetPos, ptFeatures, glFeatures);

                // Run inference (pure math — no Unity API calls)
                IntentPredictionResult result = engine.Step(
                    ptFeatures, glFeatures, frame.Velocity, frame.Timestamp);

                // Post result to main thread
                lock (_resultLock)
                {
                    _bgResult      = result;
                    _resultPending = true;
                }
            }
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        // Shared buffer for target positions (allocated on bg thread after nTargets is known)
        private Vector3[] _sharedTargetPosBuffer;
        private Vector3[] GetSharedTargetPosBuffer()
        {
            // Safe: _sharedTargetPosBuffer is assigned once before it's first read under lock.
            return _sharedTargetPosBuffer ?? _targetPosCache;
        }

        private void StartInferenceThread()
        {
            if (_threadStarted)
                return;

            if (targetTransforms == null || targetTransforms.Length == 0)
            {
                Debug.LogWarning("[IntentPrediction] Cannot start inference thread without targets.");
                return;
            }

            _running = true;
            _threadStarted = true;
            _thread  = new Thread(InferenceLoop)
            {
                Name        = "IntentPredictionThread",
                IsBackground = true,
                // BelowNormal keeps Quest 3 render/compositor threads undisturbed
                Priority    = System.Threading.ThreadPriority.BelowNormal,
            };
            _thread.Start();
        }

        private ModelWeights TryLoadWeights()
        {
            string path = Path.Combine(Application.streamingAssetsPath, weightsFileName + ".json");
            try
            {
                string json = !string.IsNullOrEmpty(_weightsJsonCache)
                    ? _weightsJsonCache
                    : File.ReadAllText(path);
                var w = JsonUtility.FromJson<ModelWeights>(json);
                if (w?.emission == null || w.gate_model == null)
                    throw new Exception("JSON parsed but required fields are null.");
                Debug.Log($"[IntentPrediction] Loaded weights — gate input_dim={w.gate_model.w1_rows}  hidden={w.gate_model.w1_cols}");
                return w;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[IntentPrediction] Failed to load '{path}': {ex.Message}");
                return null;
            }
        }

        private void BeginWeightsLoadIfNeeded()
        {
            if (_weightsLoadStarted)
                return;

            _weightsLoadStarted = true;
            StartCoroutine(LoadWeightsJsonCoroutine());
        }

        private IEnumerator LoadWeightsJsonCoroutine()
        {
            string path = Path.Combine(Application.streamingAssetsPath, weightsFileName + ".json");

#if UNITY_ANDROID && !UNITY_EDITOR
            using (UnityWebRequest request = UnityWebRequest.Get(path))
            {
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    _weightsLoadFailed = true;
                    Debug.LogError($"[IntentPrediction] Failed to load weights from '{path}': {request.error}");
                    yield break;
                }

                _weightsJsonCache = request.downloadHandler.text;
            }
#else
            try
            {
                _weightsJsonCache = File.ReadAllText(path);
            }
            catch (Exception ex)
            {
                _weightsLoadFailed = true;
                Debug.LogError($"[IntentPrediction] Failed to load weights from '{path}': {ex.Message}");
                yield break;
            }

            yield return null;
#endif

            _weightsLoadCompleted = true;
            Debug.Log($"[IntentPrediction] Weights JSON cached from: {path}");
            TryStartThreadIfReady();
        }

        private void TryStartThreadIfReady()
        {
            if (_threadStarted || !_startThreadWhenWeightsReady || !_weightsLoadCompleted || _weightsLoadFailed)
                return;

            if (targetTransforms == null || targetTransforms.Length == 0)
                return;

            StartInferenceThread();
        }
    }
}

// IntentInferenceEngine.cs
// Pure-math inference: NavGateModel (MLP) + EmissionModel + HMM ForwardFilter.
// NOT thread-safe — use exclusively from the inference background thread.
using UnityEngine;

namespace IntentPrediction
{
    internal sealed class IntentInferenceEngine
    {
        // ── loaded weights ────────────────────────────────────────────────────
        private ModelWeights _w;

        // ── HMM state ─────────────────────────────────────────────────────────
        private int     _nTargets, _nStates;
        private float[] _belief;       // (n_states,)
        private float[] _smoothed;     // EMA-smoothed belief
        private float[,] _trans;       // transition matrix (n_states × n_states)
        private float   _emaAlpha;
        private float   _tempLikelihood;

        // Intent history for temporal-stability metric (~1.0 s window)
        private const float StabilityWindowS = 1.0f;
        private int _histLen;
        private float[][] _histProbs;  // circular buffer of target-only probs
        private int _histHead, _histCount;

        // ── pre-allocated scratch ─────────────────────────────────────────────
        private float[] _navRaw;       // (n_targets,)
        private float[] _logScores;    // (n_states,)
        private float[] _predicted;    // (n_states,) HMM predict step
        private float[] _likelihood;   // (n_states,)
        private float[] _gateRaw;      // gate feature vector (unnormalised)
        private float[] _gateNorm;     // gate feature vector (normalised)
        private float[] _h1;           // hidden layer (hidden_dim,)
        private float[] _softmaxTmp;   // (n_targets,)

        // ── walking-release gate ──────────────────────────────────────────────
        // Only expose full target predictions once the user has entered a
        // sustained, normal walking regime. This protects against low-speed
        // drift / head orientation being misread as strong intent.
        //
        // Tuned to be asymmetric:
        //   - easier to open on short, decisive motion
        //   - slower to close so brief pauses near a target do not immediately
        //     collapse the signal back to idle before the receiver can react
        private const float WalkOpenMinSpeed = 0.12f;
        private const float WalkOpenMinTowardSpeed = 0.07f;
        private const float WalkOpenMaxStationary = 0.5f;
        private const float WalkOpenMinMotionCommitment = 0.28f;
        private const float WalkOpenMinDirectedness = 0.08f;
        private const float WalkOpenMaxIdleProb = 0.68f;

        private const float WalkCloseMaxSpeed = 0.03f;
        private const float WalkCloseMaxTowardSpeed = 0.02f;
        private const float WalkCloseMinMotionCommitment = 0.12f;
        private const float WalkCloseMinDirectedness = 0.05f;
        private const float WalkCloseMinIdleProb = 0.72f;
        private const float WalkOpenHoldSeconds = 0.22f;
        private const float WalkCloseHoldSeconds = 0.85f;
        private const float WalkReleaseNearTargetDistance = 0.45f;
        private const float WalkReleaseFarTargetDistance = 0.90f;
        private const float WalkReleaseMinTopProb = 0.55f;
        private const float WalkReleaseMinTemporalStability = 0.55f;
        private const float WalkReleaseIdleCap = 0.52f;
        private const float WalkReleaseMinDirectedness = 0.10f;
        private const float WalkReleaseConfidenceCap = 0.60f;

        private bool _walkGateOpen;
        private int  _walkOpenCounter;
        private int  _walkCloseCounter;
        private int  _walkOpenFrames;
        private int  _walkCloseFrames;

        // ── public API ────────────────────────────────────────────────────────

        public void LoadWeights(ModelWeights w) => _w = w;

        public void Initialize(int nTargets, float sampleHz = 72f)
        {
            _nTargets = nTargets;
            _nStates  = nTargets + 1;
            _emaAlpha       = _w.inference.ema_alpha;
            _tempLikelihood = _w.inference.likelihood_temperature;

            _belief   = new float[_nStates];
            _smoothed = new float[_nStates];
            float init = 1f / _nStates;
            for (int i = 0; i < _nStates; i++) _belief[i] = _smoothed[i] = init;

            BuildTransitionMatrix();

            _histLen = Mathf.Max(2, Mathf.RoundToInt(StabilityWindowS * sampleHz));
            _histProbs = new float[_histLen][];
            for (int i = 0; i < _histLen; i++) _histProbs[i] = new float[nTargets];
            _histHead = _histCount = 0;

            int gF = _w.gate_model.w1_rows;
            int nH = _w.gate_model.w1_cols;
            _navRaw      = new float[nTargets];
            _logScores   = new float[_nStates];
            _predicted   = new float[_nStates];
            _likelihood  = new float[_nStates];
            _gateRaw     = new float[gF];
            _gateNorm    = new float[gF];
            _h1          = new float[nH];
            _softmaxTmp  = new float[nTargets];

            _walkGateOpen     = false;
            _walkOpenCounter  = 0;
            _walkCloseCounter = 0;
            _walkOpenFrames   = Mathf.Max(2, Mathf.RoundToInt(WalkOpenHoldSeconds * sampleHz));
            _walkCloseFrames  = Mathf.Max(2, Mathf.RoundToInt(WalkCloseHoldSeconds * sampleHz));
        }

        /// <summary>
        /// Run one inference step.
        /// perTargetFeatures : float[nTargets * 10]
        /// globalFeatures    : float[8]
        /// Returns a new IntentPredictionResult.
        /// </summary>
        public IntentPredictionResult Step(
            float[] perTargetFeatures, float[] globalFeatures,
            Vector3 currentVel, double timestamp)
        {
            // 1. Emission scores
            ComputeLogScores(perTargetFeatures, globalFeatures);

            // 2. HMM forward update
            HmmUpdate();

            // 3. Save history for temporal stability
            SaveHistory();

            // 4. Build result
            return BuildResult(perTargetFeatures, globalFeatures, currentVel, timestamp);
        }

        // ── emission ──────────────────────────────────────────────────────────

        private float RawNavScore(float[] feat, int targetOffset)
        {
            var em = _w.emission;
            float s = 0f;
            for (int f = 0; f < 10; f++)
            {
                float x    = feat[targetOffset + f];
                float zInt = (x - em.intended_mean[f]) / (em.intended_std[f] + 1e-8f);
                float zOth = (x - em.other_mean[f])    / (em.other_std[f]    + 1e-8f);
                s += em.feature_dprime[f] * 0.5f * (zOth * zOth - zInt * zInt);
            }
            return s;
        }

        private void Softmax(float[] scores, int n, float[] outProbs, float temp)
        {
            float maxS = float.NegativeInfinity;
            for (int i = 0; i < n; i++) if (scores[i] > maxS) maxS = scores[i];
            float denom = 1e-10f;
            for (int i = 0; i < n; i++)
            {
                outProbs[i] = Mathf.Exp((scores[i] - maxS) / temp);
                denom += outProbs[i];
            }
            for (int i = 0; i < n; i++) outProbs[i] /= denom;
        }

        private void BuildGateFeatures(float[] perTargetFeatures, float[] globalFeatures)
        {
            int n = Mathf.Max(_nTargets, 1);
            float targetTemp = Mathf.Max(_w.emission.target_temperature, 1e-6f);

            // softmax of nav scores for probability-level features
            Softmax(_navRaw, _nTargets, _softmaxTmp, targetTemp);

            // ── 6 summary features ────────────────────────────────────────────
            float maxScore = float.NegativeInfinity, secMax = float.NegativeInfinity;
            float sumScore = 0f, posFrac = 0f;
            for (int j = 0; j < _nTargets; j++)
            {
                float s = _navRaw[j];
                sumScore += s;
                if (s > maxScore) { secMax = maxScore; maxScore = s; }
                else if (s > secMax) secMax = s;
                if (s > 0f) posFrac++;
            }
            if (_nTargets == 1) secMax = maxScore;
            float meanScore = sumScore / n;
            float varScore  = 0f;
            for (int j = 0; j < _nTargets; j++) { float d = _navRaw[j] - meanScore; varScore += d * d; }
            float stdScore = Mathf.Sqrt(varScore / n);
            posFrac /= n;

            float ent = 0f;
            for (int j = 0; j < _nTargets; j++)
                if (_softmaxTmp[j] > 1e-10f) ent -= _softmaxTmp[j] * Mathf.Log(_softmaxTmp[j]);
            ent /= Mathf.Log(Mathf.Max(_nTargets, 2));

            // ── 11 concentration features ─────────────────────────────────────
            float top1p = float.NegativeInfinity, top2p = float.NegativeInfinity;
            for (int j = 0; j < _nTargets; j++)
            {
                if (_softmaxTmp[j] > top1p) { top2p = top1p; top1p = _softmaxTmp[j]; }
                else if (_softmaxTmp[j] > top2p) top2p = _softmaxTmp[j];
            }
            if (_nTargets == 1) top2p = top1p;
            float top2Mass  = top1p + top2p;
            float probMargin = top1p - top2p;
            float u1 = 1f / n, u2 = 2f / n;
            float top1excess = Mathf.Clamp((top1p    - u1) / Mathf.Max(1f - u1, 1e-8f), 0f, 1f);
            float top2excess = Mathf.Clamp((top2Mass - u2) / Mathf.Max(1f - u2, 1e-8f), 0f, 1f);

            // best per-target feature values
            float bestHdg = float.NegativeInfinity, bestVelAlign = float.NegativeInfinity;
            float bestApp = float.NegativeInfinity, bestInvDist  = float.NegativeInfinity;
            float minBCR = float.PositiveInfinity;
            float hdgCons = 0f, velCons = 0f, closeTargFrac = 0f;
            for (int j = 0; j < _nTargets; j++)
            {
                float h  = perTargetFeatures[j * 10 + 1];
                float va = perTargetFeatures[j * 10 + 2];
                float ap = perTargetFeatures[j * 10 + 4];
                float id = perTargetFeatures[j * 10 + 6];
                float bc = perTargetFeatures[j * 10 + 9];
                if (h  > bestHdg)     bestHdg     = h;
                if (va > bestVelAlign) bestVelAlign = va;
                if (ap > bestApp)     bestApp     = ap;
                if (id > bestInvDist) bestInvDist = id;
                if (bc < minBCR)      minBCR      = bc;
                if (h  > 0.5f) hdgCons++;
                if (va > 0.2f) velCons++;
                if (id > 0.7f) closeTargFrac++;
            }
            hdgCons       /= n; velCons /= n; closeTargFrac /= n;

            // ── 7 global features ─────────────────────────────────────────────
            // assemble into _gateRaw
            int fi = 0;
            _gateRaw[fi++] = maxScore;
            _gateRaw[fi++] = maxScore - secMax;   // margin
            _gateRaw[fi++] = meanScore;
            _gateRaw[fi++] = stdScore;
            _gateRaw[fi++] = posFrac;
            _gateRaw[fi++] = ent;
            _gateRaw[fi++] = top1excess;
            _gateRaw[fi++] = top2excess;
            _gateRaw[fi++] = probMargin;
            _gateRaw[fi++] = bestHdg;
            _gateRaw[fi++] = bestVelAlign;
            _gateRaw[fi++] = bestApp;
            _gateRaw[fi++] = bestInvDist;
            _gateRaw[fi++] = minBCR;
            _gateRaw[fi++] = hdgCons;
            _gateRaw[fi++] = velCons;
            _gateRaw[fi++] = closeTargFrac;
            _gateRaw[fi++] = globalFeatures[0];           // speed
            _gateRaw[fi++] = globalFeatures[1];           // angular velocity
            _gateRaw[fi++] = Mathf.Abs(globalFeatures[2]); // accel magnitude
            _gateRaw[fi++] = globalFeatures[4];           // stationary
            _gateRaw[fi++] = globalFeatures[5];           // straightness
            _gateRaw[fi++] = globalFeatures[6];           // speed consistency
            _gateRaw[fi++] = globalFeatures[7];           // heading consistency
            // zero-fill any remaining (shouldn't happen if nF == 24)
            for (; fi < _gateRaw.Length; fi++) _gateRaw[fi] = 0f;
        }

        private float NavGatePredict()
        {
            var gm = _w.gate_model;
            int nF = gm.w1_rows, nH = gm.w1_cols;

            // Normalise input → _gateNorm
            for (int i = 0; i < nF; i++)
            {
                float v = _gateRaw[i];
                v = float.IsNaN(v) ? 0f : (float.IsInfinity(v) ? Mathf.Sign(v) * 20f : v);
                v = (v - gm.feature_mean[i]) / (gm.feature_std[i] + 1e-8f);
                _gateNorm[i] = Mathf.Clamp(v, -6f, 6f);
            }

            // Layer 1: z1 = gateNorm @ w1 + b1, h1 = ReLU(z1)
            for (int h = 0; h < nH; h++)
            {
                float z = gm.b1[h];
                for (int f = 0; f < nF; f++) z += _gateNorm[f] * gm.w1[f * nH + h];
                _h1[h] = Mathf.Max(0f, Mathf.Clamp(z, -20f, 20f));
            }

            // Layer 2: logit = h1 @ w2 + b2
            float logit = gm.b2_val;
            for (int h = 0; h < nH; h++) logit += _h1[h] * gm.w2[h];
            logit = Mathf.Clamp(logit, -30f, 30f);

            return 1f / (1f + Mathf.Exp(-logit));
        }

        private void ComputeLogScores(float[] perTargetFeatures, float[] globalFeatures)
        {
            for (int j = 0; j < _nTargets; j++)
                _navRaw[j] = RawNavScore(perTargetFeatures, j * 10);

            BuildGateFeatures(perTargetFeatures, globalFeatures);
            float pNav = Mathf.Clamp(NavGatePredict(), 1e-6f, 1f - 1e-6f);

            float logPNav  = Mathf.Log(pNav);
            float logPIdle = Mathf.Log(1f - pNav);

            float targetTemp = Mathf.Max(_w.emission.target_temperature, 1e-6f);
            Softmax(_navRaw, _nTargets, _softmaxTmp, targetTemp);

            for (int j = 0; j < _nTargets; j++)
                _logScores[j] = logPNav + Mathf.Log(Mathf.Max(_softmaxTmp[j], 1e-10f));
            _logScores[_nTargets] = logPIdle;
        }

        // ── HMM forward filter ────────────────────────────────────────────────

        private void BuildTransitionMatrix()
        {
            var t  = _w.transition;
            _trans = new float[_nStates, _nStates];
            float pEO = t.p_nav_to_other / Mathf.Max(_nTargets - 1, 1);
            float pEN = t.p_idle_to_nav  / Mathf.Max(_nTargets, 1);

            for (int i = 0; i < _nTargets; i++)
            {
                _trans[i, i]        = t.p_stay;
                _trans[i, _nTargets] = t.p_nav_to_idle;
                for (int j = 0; j < _nTargets; j++)
                    if (j != i) _trans[i, j] = pEO;
            }
            _trans[_nTargets, _nTargets] = t.p_idle_stay;
            for (int j = 0; j < _nTargets; j++) _trans[_nTargets, j] = pEN;

            // normalise rows
            for (int i = 0; i < _nStates; i++)
            {
                float rowSum = 1e-10f;
                for (int j = 0; j < _nStates; j++) rowSum += _trans[i, j];
                for (int j = 0; j < _nStates; j++) _trans[i, j] /= rowSum;
            }
        }

        private void HmmUpdate()
        {
            // predict: predicted[s] = sum_prev T[prev,s] * belief[prev]
            for (int s = 0; s < _nStates; s++)
            {
                float val = 0f;
                for (int p = 0; p < _nStates; p++) val += _trans[p, s] * _belief[p];
                _predicted[s] = val;
            }

            // scale scores by likelihood temperature and exponentiate
            float maxL = float.NegativeInfinity;
            for (int s = 0; s < _nStates; s++) if (_logScores[s] > maxL) maxL = _logScores[s];

            float total = 0f;
            for (int s = 0; s < _nStates; s++)
            {
                _likelihood[s] = Mathf.Exp((_logScores[s] - maxL) / _tempLikelihood);
                _belief[s]     = _predicted[s] * _likelihood[s];
                total         += _belief[s];
            }
            if (total < 1e-300f) { for (int s = 0; s < _nStates; s++) _belief[s] = 1f / _nStates; }
            else                 { for (int s = 0; s < _nStates; s++) _belief[s] /= total; }

            // EMA smooth
            float sTotal = 1e-10f;
            for (int s = 0; s < _nStates; s++)
            {
                _smoothed[s] = _emaAlpha * _belief[s] + (1f - _emaAlpha) * _smoothed[s];
                sTotal      += _smoothed[s];
            }
            for (int s = 0; s < _nStates; s++) _smoothed[s] /= sTotal;
        }

        // ── history & temporal stability ──────────────────────────────────────

        private void SaveHistory()
        {
            float[] h    = _histProbs[_histHead];
            float targSum = 0f;
            for (int j = 0; j < _nTargets; j++) targSum += _smoothed[j];
            for (int j = 0; j < _nTargets; j++) h[j] = _smoothed[j] / (targSum + 1e-10f);
            _histHead = (_histHead + 1) % _histLen;
            if (_histCount < _histLen) _histCount++;
        }

        private float TemporalStability(float[] targetProbs, int topIdx)
        {
            if (_histCount == 0) return 0f;
            float matchCount = 0f, supportSum = 0f;
            for (int h = 0; h < _histCount; h++)
            {
                int hi   = (_histHead - 1 - h + _histLen) % _histLen;
                float[] hist = _histProbs[hi];
                float histTop = -1f; int histTopIdx = 0;
                for (int j = 0; j < _nTargets; j++) if (hist[j] > histTop) { histTop = hist[j]; histTopIdx = j; }
                if (histTopIdx == topIdx) matchCount++;
                supportSum += hist[topIdx];
            }
            return 0.5f * (matchCount / _histCount) + 0.5f * (supportSum / _histCount);
        }

        private bool UpdateWalkGate(
            float speed,
            float bestTowardSpeed,
            float stationary,
            float motionCommitment,
            float directedness,
            float idleProb)
        {
            bool openCondition =
                speed >= WalkOpenMinSpeed &&
                bestTowardSpeed >= WalkOpenMinTowardSpeed &&
                stationary < WalkOpenMaxStationary &&
                motionCommitment >= WalkOpenMinMotionCommitment &&
                directedness >= WalkOpenMinDirectedness &&
                idleProb <= WalkOpenMaxIdleProb;

            // Closing is intentionally more conservative than opening.
            // We only shut the gate when locomotion evidence has largely
            // disappeared, or when the signal looks both stationary and idle.
            bool closeCondition =
                (speed < WalkCloseMaxSpeed &&
                 bestTowardSpeed < WalkCloseMaxTowardSpeed &&
                 motionCommitment < WalkCloseMinMotionCommitment) ||
                (stationary >= WalkOpenMaxStationary &&
                 directedness < WalkCloseMinDirectedness &&
                 idleProb > WalkCloseMinIdleProb);

            if (openCondition)
            {
                _walkOpenCounter++;
                _walkCloseCounter = 0;
            }
            else if (closeCondition)
            {
                _walkCloseCounter++;
                _walkOpenCounter = Mathf.Max(0, _walkOpenCounter - 1);
            }
            else
            {
                _walkOpenCounter = Mathf.Max(0, _walkOpenCounter - 1);
                _walkCloseCounter = Mathf.Max(0, _walkCloseCounter - 1);
            }

            if (!_walkGateOpen && _walkOpenCounter >= _walkOpenFrames)
                _walkGateOpen = true;
            else if (_walkGateOpen && _walkCloseCounter >= _walkCloseFrames)
                _walkGateOpen = false;

            return _walkGateOpen;
        }

        // ── result assembly ───────────────────────────────────────────────────

        private IntentPredictionResult BuildResult(
            float[] perTargetFeatures, float[] globalFeatures,
            Vector3 currentVel, double timestamp)
        {
            float idleProb = _smoothed[_nTargets];
            var targetProbs = new float[_nTargets];
            float targSum = 0f;
            for (int j = 0; j < _nTargets; j++) targSum += _smoothed[j];
            if (targSum < 1e-10f)
                for (int j = 0; j < _nTargets; j++) targetProbs[j] = 1f / Mathf.Max(_nTargets, 1);
            else
                for (int j = 0; j < _nTargets; j++) targetProbs[j] = _smoothed[j] / (targSum + 1e-10f);

            // top-1 / top-2
            float top1 = 0f, top2 = 0f; int topIdx = 0;
            for (int j = 0; j < _nTargets; j++)
            {
                if (targetProbs[j] > top1) { top2 = top1; top1 = targetProbs[j]; topIdx = j; }
                else if (targetProbs[j] > top2) top2 = targetProbs[j];
            }
            float probMargin = top1 - top2;

            // normalised entropy
            float normEnt = 0f;
            if (_nTargets > 1)
            {
                float ent = 0f;
                for (int j = 0; j < _nTargets; j++)
                    if (targetProbs[j] > 1e-10f) ent -= targetProbs[j] * Mathf.Log(targetProbs[j]);
                normEnt = ent / Mathf.Log(_nTargets);
            }

            float confidence = Mathf.Clamp(0.7f * top1 + 0.3f * (1f - normEnt), 0f, 1f);

            // directedness
            float navSpeedRef   = Mathf.Max(_w.inference.nav_speed_mean, 0.3f);
            float spd           = Mathf.Sqrt(currentVel.x * currentVel.x + currentVel.z * currentVel.z);
            float speedNorm     = Mathf.Clamp(spd / navSpeedRef, 0f, 1f);
            float bestVelAlign  = 0f;
            float bestTowardSpeed = 0f;
            for (int j = 0; j < _nTargets; j++)
            {
                bestVelAlign = Mathf.Max(bestVelAlign, (perTargetFeatures[j * 10 + 2] + 1f) / 2f);
                bestTowardSpeed = Mathf.Max(bestTowardSpeed, perTargetFeatures[j * 10 + 7]);
            }
            float stationary    = Mathf.Clamp(globalFeatures[4], 0f, 1f);
            float hdgConsistency= Mathf.Clamp(globalFeatures[7], 0f, 1f);

            float targetConc = Mathf.Clamp(
                0.5f * (1f - normEnt) + 0.3f * top1 + 0.2f * probMargin, 0f, 1f);
            float motionComm = Mathf.Clamp(
                0.4f * speedNorm + 0.3f * bestVelAlign + 0.2f * hdgConsistency + 0.1f * (1f - stationary),
                0f, 1f);
            float tempStab = TemporalStability(targetProbs, topIdx);
            float directedness = Mathf.Clamp(
                (1f - idleProb) * (0.45f * targetConc + 0.35f * motionComm + 0.20f * tempStab),
                0f, 1f);
            float topTargetInvDistance = Mathf.Max(perTargetFeatures[topIdx * 10 + 6], 1e-6f);
            float topTargetDistance = Mathf.Max(0f, (1f / topTargetInvDistance) - 0.1f);

            bool walkGateOpen = UpdateWalkGate(
                spd, bestTowardSpeed, stationary, motionComm, directedness, idleProb);
            if (!walkGateOpen)
            {
                // Balance two cases:
                //  1) If the user stops mid-route, collapse quickly to idle so the
                //     remote avatar does not keep charging toward the old target.
                //  2) If the user has already reached a close, high-confidence
                //     target, retain a small amount of actionable signal so the
                //     receiver can finish the handoff instead of skipping it.
                float proximityHold = Mathf.InverseLerp(
                    WalkReleaseFarTargetDistance,
                    WalkReleaseNearTargetDistance,
                    topTargetDistance);
                float certaintyHold =
                    (top1 >= WalkReleaseMinTopProb && tempStab >= WalkReleaseMinTemporalStability)
                        ? Mathf.Clamp01(0.5f * top1 + 0.5f * tempStab)
                        : 0f;
                float releaseHold = proximityHold * certaintyHold;

                if (releaseHold > 0f)
                {
                    idleProb = Mathf.Lerp(1.0f, Mathf.Min(idleProb, WalkReleaseIdleCap), releaseHold);
                    confidence = Mathf.Lerp(
                        Mathf.Min(confidence, 0.25f),
                        Mathf.Min(confidence, WalkReleaseConfidenceCap),
                        releaseHold);
                    directedness = Mathf.Lerp(
                        0f,
                        Mathf.Max(directedness, WalkReleaseMinDirectedness),
                        releaseHold);
                }
                else
                {
                    idleProb = 1.0f;
                    confidence = Mathf.Min(confidence, 0.25f);
                    directedness = 0f;
                }
            }

            return new IntentPredictionResult(
                targetProbs, idleProb, confidence, directedness, walkGateOpen, normEnt, timestamp);
        }
    }
}

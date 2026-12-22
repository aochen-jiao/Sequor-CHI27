// OnlineFeatureExtractor.cs
// Circular buffer of sensor frames + online feature computation matching features.py.
// NOT thread-safe — use exclusively from the inference background thread.
using UnityEngine;

namespace IntentPrediction
{
    /// <summary>
    /// Maintains a circular buffer of sensor history and computes:
    ///   perTargetFeatures : float[N * 10]  — 10 relative features per target
    ///   globalFeatures    : float[8]       — motion features independent of targets
    ///
    /// Feature indices match extract_per_target_features() / extract_global_features()
    /// in features.py exactly (using causal/online approximations for smoothed derivatives).
    ///
    /// All smoothing windows are specified in SECONDS and converted to frame
    /// counts at runtime, so feature distributions are identical regardless of
    /// whether the sensor runs at 10 Hz or 72 Hz.
    /// </summary>
    internal sealed class OnlineFeatureExtractor
    {
        // ── circular buffer ──────────────────────────────────────────────────────
        // 160 frames ≈ 2.2 s at 72 Hz — enough for the longest window (2 s).
        private const int Cap = 160;
        private const float Eps = 1e-8f;

        // ── temporal window durations (seconds) — must match features.py ─────────
        private const float WinDDistS     = 1.0f;   // Feature 3
        private const float WinApproachS  = 1.0f;   // Feature 4
        private const float WinHdgTrendS  = 0.5f;   // Feature 5 (inner & outer)
        private const float WinObstacleS  = 0.5f;   // Feature 8
        private const float WinBearingS   = 0.5f;   // Feature 9
        private const float WinAccelS     = 0.5f;   // Global 2/3
        private const float WinStraightS  = 2.0f;   // Global 5
        private const float WinSpeedCvS   = 2.0f;   // Global 6
        private const float WinHdgChgS    = 2.0f;   // Global 7

        private readonly float[]  _posX = new float[Cap];
        private readonly float[]  _posZ = new float[Cap];
        private readonly float[]  _velX = new float[Cap];
        private readonly float[]  _velZ = new float[Cap];
        private readonly float[]  _fwdX = new float[Cap];   // normalised forward in XZ
        private readonly float[]  _fwdZ = new float[Cap];
        private readonly float[]  _angVelAbsY = new float[Cap];
        private readonly float[]  _speed = new float[Cap];
        private readonly float[]  _hdgAngle = new float[Cap]; // atan2(fwdX, fwdZ)
        private readonly double[] _ts    = new double[Cap];

        private int _head  = 0;   // next-write slot
        private int _count = 0;   // valid frames stored
        private float _medianDt = 0.014f;  // running estimate of frame interval

        public int Count => _count;

        // ── public API ───────────────────────────────────────────────────────────

        /// <summary>Push one sensor frame (main-thread values already copied).</summary>
        public void Push(Vector3 pos, Quaternion rot, Vector3 vel, Vector3 angVel, double ts)
        {
            Vector3 fwd = rot * Vector3.forward;
            float fx = fwd.x, fz = fwd.z;
            float fn = Mathf.Sqrt(fx * fx + fz * fz) + Eps;
            fx /= fn; fz /= fn;

            _posX[_head]       = pos.x;
            _posZ[_head]       = pos.z;
            _velX[_head]       = vel.x;
            _velZ[_head]       = vel.z;
            _fwdX[_head]       = fx;
            _fwdZ[_head]       = fz;
            _angVelAbsY[_head] = Mathf.Abs(angVel.y);
            _speed[_head]      = Mathf.Sqrt(vel.x * vel.x + vel.z * vel.z);
            _hdgAngle[_head]   = Mathf.Atan2(fx, fz);
            _ts[_head]         = ts;

            // Update median dt estimate (simple exponential moving average)
            if (_count > 0)
            {
                float dt = (float)(_ts[_head] - _ts[(_head - 1 + Cap) % Cap]);
                if (dt > 0f)
                    _medianDt = 0.9f * _medianDt + 0.1f * dt;
            }

            _head = (_head + 1) % Cap;
            if (_count < Cap) _count++;
        }

        /// <summary>
        /// Compute all features for the current (newest) frame.
        /// targetPositions : N Vector3s (must be captured on the main thread before calling).
        /// perTargetOut    : caller-allocated float[N * 10].
        /// globalOut       : caller-allocated float[8].
        /// </summary>
        public void ComputeFeatures(Vector3[] targetPositions,
                                    float[]   perTargetOut,
                                    float[]   globalOut)
        {
            if (_count < 1) return;

            int N  = targetPositions.Length;
            int i0 = BufIdx(0);
            float px0 = _posX[i0], pz0 = _posZ[i0];
            float vx0 = _velX[i0], vz0 = _velZ[i0];
            float spd0 = _speed[i0];

            // Convert time-based windows to frame counts
            int wDDist    = SecondsToFrames(WinDDistS);
            int wApproach = SecondsToFrames(WinApproachS);
            int wHtrend   = SecondsToFrames(WinHdgTrendS);
            int wObs      = SecondsToFrames(WinObstacleS);
            int wBearing  = SecondsToFrames(WinBearingS);
            int wAccel    = SecondsToFrames(WinAccelS);
            int wStraight = SecondsToFrames(WinStraightS);
            int wSpeedCv  = SecondsToFrames(WinSpeedCvS);
            int wHdgChg   = SecondsToFrames(WinHdgChgS);

            // ── per-target features ───────────────────────────────────────────
            for (int j = 0; j < N; j++)
            {
                float tx = targetPositions[j].x;
                float tz = targetPositions[j].z;

                float dx = tx - px0, dz = tz - pz0;
                float dist0 = Mathf.Sqrt(dx * dx + dz * dz) + Eps;
                float dirX  = dx / dist0, dirZ = dz / dist0;

                // 0: log distance
                perTargetOut[j * 10 + 0] = Mathf.Log(dist0 - Eps + 0.01f);

                // 1: heading alignment
                perTargetOut[j * 10 + 1] = _fwdX[i0] * dirX + _fwdZ[i0] * dirZ;

                // 2: velocity alignment
                perTargetOut[j * 10 + 2] = (vx0 * dirX + vz0 * dirZ) / (spd0 + Eps);

                // 3: rate of dist change — causal grad then box-smooth
                perTargetOut[j * 10 + 3] = SmoothedDDist(j, tx, tz, window: wDDist);

                // 4: approach consistency
                perTargetOut[j * 10 + 4] = ApproachConsistency(tx, tz, window: wApproach);

                // 5: heading alignment trend — smooth(d/dt(smooth(heading_align)))
                perTargetOut[j * 10 + 5] = HeadingAlignTrend(tx, tz, wHtrend);

                // 6: inverse distance
                perTargetOut[j * 10 + 6] = 1f / (dist0 - Eps + 0.1f);

                // 7: raw velocity toward target
                perTargetOut[j * 10 + 7] = vx0 * dirX + vz0 * dirZ;

                // 8: obstacle blocking (binary, box-smooth)
                perTargetOut[j * 10 + 8] = ObstacleSmoothed(j, tx, tz, targetPositions, window: wObs);

                // 9: bearing change rate (abs d_bearing, box-smooth)
                perTargetOut[j * 10 + 9] = BearingChangeRate(tx, tz, window: wBearing);
            }

            // ── global features ───────────────────────────────────────────────

            // 0: horizontal speed
            globalOut[0] = spd0;

            // 1: angular velocity magnitude Y
            globalOut[1] = _angVelAbsY[i0];

            // 2: acceleration (smoothed causal d/dt speed)
            globalOut[2] = SmoothedDerivative(_speed, window: wAccel);

            // 3: angular acceleration (smoothed causal d/dt angVelY)
            globalOut[3] = SmoothedDerivative(_angVelAbsY, window: wAccel);

            // 4: is stationary
            globalOut[4] = (spd0 < 0.1f) ? 1f : 0f;

            // 5: path straightness
            globalOut[5] = PathStraightness(window: wStraight);

            // 6: speed consistency CV
            globalOut[6] = SpeedConsistency(window: wSpeedCv);

            // 7: heading change consistency (std of smoothed |d_hdg|)
            globalOut[7] = HeadingChangeConsistency(window: wHdgChg, smoothWindow: wAccel);
        }

        // ── helpers ──────────────────────────────────────────────────────────────

        /// <summary>Convert a duration in seconds to a frame count, clamped to available history.</summary>
        private int SecondsToFrames(float seconds)
        {
            int frames = Mathf.Max(2, Mathf.RoundToInt(seconds / _medianDt));
            return Mathf.Min(frames, _count);
        }

        /// <summary>Index into circular buffer. age 0 = newest.</summary>
        private int BufIdx(int age) => (_head - 1 - age + Cap * 2) % Cap;

        private float Dt(int ageNewer, int ageOlder)
        {
            double d = _ts[BufIdx(ageNewer)] - _ts[BufIdx(ageOlder)];
            return d > 0.0 ? (float)d : 1e-6f;
        }

        private float DistAt(int age, float tx, float tz)
        {
            int i = BufIdx(age);
            float dx = tx - _posX[i], dz = tz - _posZ[i];
            return Mathf.Sqrt(dx * dx + dz * dz) + Eps;
        }

        private float HeadingAlignAt(int age, float tx, float tz)
        {
            int i = BufIdx(age);
            float dx = tx - _posX[i], dz = tz - _posZ[i];
            float d = Mathf.Sqrt(dx * dx + dz * dz) + Eps;
            return _fwdX[i] * (dx / d) + _fwdZ[i] * (dz / d);
        }

        // Feature 3: mean of causal d_dist over last `window` pairs
        private float SmoothedDDist(int targetIdx, float tx, float tz, int window)
        {
            int n = Mathf.Min(window, _count);
            if (n < 2) return 0f;
            float sum = 0f;
            int pairs = 0;
            for (int k = 0; k < n - 1; k++)
            {
                float dt = Dt(k, k + 1);
                sum += (DistAt(k, tx, tz) - DistAt(k + 1, tx, tz)) / dt;
                pairs++;
            }
            return pairs > 0 ? sum / pairs : 0f;
        }

        // Feature 4: fraction of last `window` frames where dist is decreasing
        private float ApproachConsistency(float tx, float tz, int window)
        {
            int n = Mathf.Min(window, _count);
            if (n < 2) return 0f;
            float count = 0f;
            int pairs = 0;
            for (int k = 0; k < n - 1; k++)
            {
                float dt = Dt(k, k + 1);
                float dDist = (DistAt(k, tx, tz) - DistAt(k + 1, tx, tz)) / dt;
                if (dDist < -0.01f) count++;
                pairs++;
            }
            return pairs > 0 ? count / pairs : 0f;
        }

        // Feature 5: mean of d/dt(smooth(heading_align)) over last W steps
        // cos_smooth[t-k] = mean of HeadingAlign at ages k..k+W-1
        // d_cos[k] = (cos_smooth[k] - cos_smooth[k+1]) / dt
        // output = mean of d_cos[0..W-1]
        private float HeadingAlignTrend(float tx, float tz, int W)
        {
            float sum = 0f; int n = 0;
            for (int k = 0; k + 1 < _count && k < W; k++)
            {
                float csK  = MeanHeadingAlign(tx, tz, startAge: k,     count: W);
                float csK1 = MeanHeadingAlign(tx, tz, startAge: k + 1, count: W);
                float dt   = Dt(k, k + 1);
                sum += (csK - csK1) / dt;
                n++;
            }
            return n > 0 ? sum / n : 0f;
        }

        private float MeanHeadingAlign(float tx, float tz, int startAge, int count)
        {
            float s = 0f; int n = 0;
            for (int m = 0; m < count; m++)
            {
                if (startAge + m >= _count) break;
                s += HeadingAlignAt(startAge + m, tx, tz);
                n++;
            }
            return n > 0 ? s / n : 0f;
        }

        // Feature 8: fraction of last `window` frames where another target blocks
        private float ObstacleSmoothed(int selfJ, float tx, float tz,
                                        Vector3[] targets, int window)
        {
            int n = Mathf.Min(window, _count);
            float sum = 0f;
            for (int k = 0; k < n; k++)
            {
                int ik = BufIdx(k);
                float px = _posX[ik], pz = _posZ[ik];
                bool blocked = false;
                for (int o = 0; o < targets.Length && !blocked; o++)
                {
                    if (o == selfJ) continue;
                    blocked = IsObstacleBetween(px, pz, tx, tz, targets[o].x, targets[o].z);
                }
                sum += blocked ? 1f : 0f;
            }
            return sum / n;
        }

        // Feature 9: mean abs bearing change rate over last `window` frame pairs
        private float BearingChangeRate(float tx, float tz, int window)
        {
            int n = Mathf.Min(window, _count);
            if (n < 2) return 0f;
            float sum = 0f; int pairs = 0;
            for (int k = 0; k + 1 < n; k++)
            {
                int ik  = BufIdx(k);
                int ik1 = BufIdx(k + 1);
                float b0 = Mathf.Atan2(tx - _posX[ik],  tz - _posZ[ik]);
                float b1 = Mathf.Atan2(tx - _posX[ik1], tz - _posZ[ik1]);
                float dt = Dt(k, k + 1);
                sum += Mathf.Abs(b0 - b1) / dt;
                pairs++;
            }
            return pairs > 0 ? sum / pairs : 0f;
        }

        // Smoothed causal derivative of a scalar track (speed or angVelY)
        private float SmoothedDerivative(float[] track, int window)
        {
            int n = Mathf.Min(window, _count);
            if (n < 2) return 0f;
            float sum = 0f; int pairs = 0;
            for (int k = 0; k + 1 < n; k++)
            {
                float dt = Dt(k, k + 1);
                sum += (track[BufIdx(k)] - track[BufIdx(k + 1)]) / dt;
                pairs++;
            }
            return pairs > 0 ? sum / pairs : 0f;
        }

        private float PathStraightness(int window)
        {
            int n = Mathf.Min(window, _count);
            if (n < 2) return 1f;
            int iEnd   = BufIdx(0);
            int iStart = BufIdx(n - 1);
            float dX = _posX[iEnd] - _posX[iStart];
            float dZ = _posZ[iEnd] - _posZ[iStart];
            float displacement = Mathf.Sqrt(dX * dX + dZ * dZ);
            float pathLen = 0f;
            for (int k = 0; k < n - 1; k++)
            {
                int a = BufIdx(k), b = BufIdx(k + 1);
                float sX = _posX[a] - _posX[b], sZ = _posZ[a] - _posZ[b];
                pathLen += Mathf.Sqrt(sX * sX + sZ * sZ);
            }
            return displacement / (pathLen + 1e-6f);
        }

        private float SpeedConsistency(int window)
        {
            int n = Mathf.Min(window, _count);
            if (n < 2) return 2f;
            float sum = 0f, sum2 = 0f;
            for (int k = 0; k < n; k++) { float s = _speed[BufIdx(k)]; sum += s; sum2 += s * s; }
            float mean = sum / n;
            float std  = Mathf.Sqrt(Mathf.Max(0f, sum2 / n - mean * mean));
            return mean > 0.05f ? std / mean : 2f;
        }

        // Heading change consistency: std of smoothed |d_heading| over `window` frames.
        // The raw d_heading is first box-averaged over `smoothWindow` to suppress
        // sensor noise at high frame rates, matching features.py.
        private float HeadingChangeConsistency(int window, int smoothWindow)
        {
            int n = Mathf.Min(window, _count);
            if (n < 2) return 0f;

            // Compute smoothed |d_heading| for each age in [0, n-1].
            // smoothed[age] = mean of raw |d_hdg| over ages [age, age+smoothWindow-1].
            // We only need values at ages 0..n-1.
            float sum = 0f, sum2 = 0f;
            int count = 0;
            for (int age = 0; age < n; age++)
            {
                float s = 0f; int m = 0;
                for (int k = age; k < Mathf.Min(age + smoothWindow, _count - 1); k++)
                {
                    float dt   = Dt(k, k + 1);
                    float dHdg = Mathf.Abs((_hdgAngle[BufIdx(k)] - _hdgAngle[BufIdx(k + 1)]) / dt);
                    s += dHdg; m++;
                }
                if (m == 0) continue;
                float smoothed = s / m;
                sum += smoothed; sum2 += smoothed * smoothed; count++;
            }
            if (count < 2) return 0f;
            float mean = sum / count;
            return Mathf.Sqrt(Mathf.Max(0f, sum2 / count - mean * mean));
        }

        private static bool IsObstacleBetween(
            float px, float pz, float tx, float tz,
            float ox, float oz, float radius = 0.5f)
        {
            float toTX = tx - px, toTZ = tz - pz;
            float toOX = ox - px, toOZ = oz - pz;
            float distToTarget = Mathf.Sqrt(toTX * toTX + toTZ * toTZ) + Eps;
            if (distToTarget < 0.3f) return false;
            float t = (toOX * toTX + toOZ * toTZ) / (distToTarget * distToTarget);
            if (t < 0.05f || t > 0.95f) return false;
            float clX = px + t * toTX, clZ = pz + t * toTZ;
            float perp = Mathf.Sqrt((ox - clX) * (ox - clX) + (oz - clZ) * (oz - clZ));
            return perp < radius;
        }
    }
}

// IntentPredictionResult.cs
// Output from one inference step.  Immutable value written by the background thread,
// read by the main thread.  TargetProbs is freshly allocated per step — do not mutate it.
namespace IntentPrediction
{
    public sealed class IntentPredictionResult
    {
        /// <summary>Target probabilities normalized across destinations. IdleProb is reported separately.</summary>
        public readonly float[] TargetProbs;

        /// <summary>P(user is idle / not navigating toward any target).</summary>
        public readonly float IdleProb;

        /// <summary>How peaked the target distribution is: 0.7*top1 + 0.3*(1-entropy).  Range [0,1].</summary>
        public readonly float Confidence;

        /// <summary>How actionable the current intent signal looks. Range [0,1].</summary>
        public readonly float Directedness;

        /// <summary>Whether the sender-side walk gate was open for this prediction.</summary>
        public readonly bool WalkGateOpen;

        /// <summary>Normalised Shannon entropy over TargetProbs: 0 = certain, 1 = uniform.</summary>
        public readonly float TargetEntropy;

        /// <summary>Unity Time.timeAsDouble of the sensor frame that produced this result.</summary>
        public readonly double Timestamp;

        public IntentPredictionResult(
            float[] targetProbs, float idleProb,
            float confidence, float directedness, bool walkGateOpen,
            float targetEntropy, double timestamp)
        {
            TargetProbs   = targetProbs;
            IdleProb      = idleProb;
            Confidence    = confidence;
            Directedness  = directedness;
            WalkGateOpen  = walkGateOpen;
            TargetEntropy = targetEntropy;
            Timestamp     = timestamp;
        }

        /// <summary>Index of the most probable target, or -1 for an empty target set.</summary>
        public int TopTargetIndex()
        {
            if (TargetProbs == null || TargetProbs.Length == 0) return -1;
            int best = 0;
            for (int i = 1; i < TargetProbs.Length; i++)
                if (TargetProbs[i] > TargetProbs[best]) best = i;
            return best;
        }
    }
}

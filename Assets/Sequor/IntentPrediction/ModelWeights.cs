// ModelWeights.cs  —  Deserialized from StreamingAssets/intent_model_weights.json
// All arrays are 1-D / row-major to stay compatible with Unity's JsonUtility.
using System;

namespace IntentPrediction
{
    [Serializable]
    public class ModelWeights
    {
        public EmissionWeights  emission;
        public GateModelWeights gate_model;
        public TransitionWeights transition;
        public InferenceParams  inference;
    }

    [Serializable]
    public class EmissionWeights
    {
        public float[] intended_mean;    // (10,)
        public float[] intended_std;
        public float[] other_mean;
        public float[] other_std;
        public float[] feature_dprime;
        public float   target_temperature;
    }

    [Serializable]
    public class GateModelWeights
    {
        public float[] feature_mean;  // (n_gate_features,)
        public float[] feature_std;
        public float[] w1;            // row-major (w1_rows * w1_cols,)
        public int     w1_rows;       // n_gate_features
        public int     w1_cols;       // hidden_dim
        public float[] b1;            // (hidden_dim,)
        public float[] w2;            // (hidden_dim,)
        public float   b2_val;
    }

    [Serializable]
    public class TransitionWeights
    {
        public float p_stay;
        public float p_nav_to_idle;
        public float p_nav_to_other;
        public float p_idle_stay;
        public float p_idle_to_nav;
    }

    [Serializable]
    public class InferenceParams
    {
        public float ema_alpha;
        public float likelihood_temperature;
        public float ensemble_weight;
        public float nav_speed_mean;
    }
}

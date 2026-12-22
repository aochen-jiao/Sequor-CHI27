using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using IntentPrediction;
using UnityEngine;

const int hz = 72;
var path = Path.Combine(AppContext.BaseDirectory, "intent_model_weights.json");
var weights = JsonSerializer.Deserialize<ModelWeights>(
    File.ReadAllText(path), new JsonSerializerOptions { IncludeFields = true });

foreach (int count in new[] { 1, 2, 4, 5, 16 })
{
    // Put the destination directly ahead. Vary its index to check ordering.
    int destination = count / 2;
    var targets = new Vector3[count];
    for (int i = 0; i < count; i++)
    {
        float angle = 2 * MathF.PI * (i - destination) / count;
        targets[i] = new Vector3(4 * MathF.Sin(angle), 0, 4 * MathF.Cos(angle));
    }

    var engine = new IntentInferenceEngine();
    engine.LoadWeights(weights);
    engine.Initialize(count, hz);
    var extractor = new OnlineFeatureExtractor();
    var perTarget = new float[count * 10];
    var global = new float[8];
    float z = 0;

    // Stand for one second, walk forward for three, then stop for two.
    for (int frame = 0; frame < 6 * hz; frame++)
    {
        double time = frame / (double)hz;
        var velocity = new Vector3(0, 0, time >= 1 && time < 4 ? 1 : 0);
        z += velocity.z / hz;
        extractor.Push(new Vector3(0, 1.6f, z), Quaternion.identity, velocity, Vector3.zero, time);
        if (extractor.Count < 2)
            continue;

        extractor.ComputeFeatures(targets, perTarget, global);
        var result = engine.Step(perTarget, global, velocity, time);
        var scores = result.TargetProbs.Concat(new[] { result.IdleProb, result.Confidence, result.Directedness });
        if (result.TargetProbs.Length != count || MathF.Abs(result.TargetProbs.Sum() - 1) > 0.0001f ||
            scores.Any(p => !float.IsFinite(p) || p < 0 || p > 1.0001f))
            throw new Exception($"Invalid probabilities for {count} targets at frame {frame}.");

        if (frame == hz - 1 && result.IdleProb < 0.5f)
            throw new Exception($"Expected idle at rest for {count} targets.");
        if (frame == 4 * hz - 1 && (result.TopTargetIndex() != destination || result.IdleProb >= 0.5f))
            throw new Exception($"Expected movement toward index {destination} for {count} targets.");
    }

    Console.WriteLine($"PASS  {count} targets, destination index {destination}");
}

using System.Text.Json;

namespace BlazorVision;

public static class PredictionAnalyzer
{
    private const float ConfidenceThreshold = 0.75F;

    public static PredictionAnalysis Analyze(string response)
    {
        try
        {
            var predictions = JsonSerializer.Deserialize<Predictions>(response);
            var topPredictions = predictions?.predictions?
                .OfType<Prediction>()
                .OrderByDescending(prediction => prediction.probability)
                .Take(3)
                .ToArray() ?? [];

            var mostLikely = topPredictions.FirstOrDefault();
            var state = mostLikely is not null && mostLikely.probability > ConfidenceThreshold
                ? ImageState.Done
                : ImageState.Failure;

            return new PredictionAnalysis(state, topPredictions);
        }
        catch (JsonException)
        {
            return new PredictionAnalysis(ImageState.Failure, []);
        }
    }
}

public readonly record struct PredictionAnalysis(ImageState State, IReadOnlyList<Prediction> Predictions)
{
    public Prediction? MostLikelyPrediction => Predictions?.FirstOrDefault();
}

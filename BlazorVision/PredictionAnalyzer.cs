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
            var mostLikely = predictions?.predictions?
                .OrderByDescending(prediction => prediction.probability)
                .FirstOrDefault();

            var state = mostLikely is not null && mostLikely.probability > ConfidenceThreshold
                ? ImageState.Done
                : ImageState.Failure;

            return new PredictionAnalysis(state, mostLikely);
        }
        catch (JsonException)
        {
            return new PredictionAnalysis(ImageState.Failure, null);
        }
    }
}

public readonly record struct PredictionAnalysis(ImageState State, Prediction? MostLikelyPrediction);

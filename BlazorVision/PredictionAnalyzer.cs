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

            if (topPredictions.Length == 0)
            {
                return new PredictionAnalysis(
                    ImageState.Failure,
                    [],
                    PredictionResponseStatus.NoPredictions);
            }

            var state = topPredictions[0].probability > ConfidenceThreshold
                ? ImageState.Done
                : ImageState.Failure;

            return new PredictionAnalysis(state, topPredictions, PredictionResponseStatus.Valid);
        }
        catch (JsonException)
        {
            return new PredictionAnalysis(
                ImageState.Failure,
                [],
                PredictionResponseStatus.Malformed);
        }
    }
}

public readonly record struct PredictionAnalysis
{
    private readonly IReadOnlyList<Prediction>? predictions;

    public PredictionAnalysis(
        ImageState state,
        IReadOnlyList<Prediction> predictions,
        PredictionResponseStatus responseStatus)
    {
        State = state;
        this.predictions = predictions;
        ResponseStatus = responseStatus;
    }

    public ImageState State { get; }
    public IReadOnlyList<Prediction> Predictions => predictions ?? [];
    public Prediction? MostLikelyPrediction => Predictions.FirstOrDefault();
    public PredictionResponseStatus ResponseStatus { get; }
}

public enum PredictionResponseStatus
{
    Unknown,
    Valid,
    NoPredictions,
    Malformed
}

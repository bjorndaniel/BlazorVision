using System.Text.Json;

namespace BlazorVision;

public static class PredictionAnalyzer
{
    private const float ConfidenceThreshold = 0.75F;

    public static PredictionAnalysis Analyze(string response)
    {
        try
        {
            var result = JsonSerializer.Deserialize<PredictionResponse>(response);
            var entries = result?.predictions;
            if (entries is null || entries.Length == 0)
            {
                return NoPredictions();
            }

            var predictions = new List<Prediction>(entries.Length);
            foreach (var entry in entries)
            {
                // Null array entries carry no prediction. Every actual entry must satisfy
                // the complete semantic schema or the response is rejected as a whole.
                if (entry is null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(entry.tagName) ||
                    entry.probability is not { } probability ||
                    !float.IsFinite(probability) ||
                    probability < 0F ||
                    probability > 1F)
                {
                    return Malformed();
                }

                predictions.Add(new Prediction
                {
                    probability = probability,
                    tagId = entry.tagId ?? string.Empty,
                    tagName = entry.tagName
                });
            }

            var topPredictions = predictions
                .OrderByDescending(prediction => prediction.probability)
                .Take(3)
                .ToArray();

            if (topPredictions.Length == 0)
            {
                return NoPredictions();
            }

            var state = topPredictions[0].probability > ConfidenceThreshold
                ? ImageState.Done
                : ImageState.Failure;

            return new PredictionAnalysis(state, topPredictions, PredictionResponseStatus.Valid);
        }
        catch (JsonException)
        {
            return Malformed();
        }
    }

    private static PredictionAnalysis NoPredictions() => new(
        ImageState.Failure,
        [],
        PredictionResponseStatus.NoPredictions);

    private static PredictionAnalysis Malformed() => new(
        ImageState.Failure,
        [],
        PredictionResponseStatus.Malformed);

    private sealed class PredictionResponse
    {
        public PredictionEntry?[]? predictions { get; set; }
    }

    private sealed class PredictionEntry
    {
        public float? probability { get; set; }
        public string? tagId { get; set; }
        public string? tagName { get; set; }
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

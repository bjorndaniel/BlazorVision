namespace BlazorVision.Tests;

[TestClass]
public sealed class PredictionAnalyzerTests
{
    [TestMethod]
    public void Analyze_SelectsPredictionWithHighestProbability()
    {
        const string response = """
            {
              "predictions": [
                { "probability": 0.80, "tagId": "first", "tagName": "Car" },
                { "probability": 0.95, "tagId": "highest", "tagName": "Airplane" },
                { "probability": 0.85, "tagId": "last", "tagName": "Train" }
              ]
            }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(ImageState.Done, analysis.State);
        Assert.IsNotNull(analysis.MostLikelyPrediction);
        Assert.AreEqual("highest", analysis.MostLikelyPrediction.tagId);
    }

    [TestMethod]
    [DataRow(0.749F, ImageState.Failure)]
    [DataRow(0.75F, ImageState.Failure)]
    [DataRow(0.751F, ImageState.Done)]
    public void Analyze_AppliesStrictConfidenceThreshold(float probability, ImageState expectedState)
    {
        var response = $$"""
            {
              "predictions": [
                { "probability": {{probability.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "tagId": "candidate", "tagName": "Train" }
              ]
            }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(expectedState, analysis.State);
        Assert.IsNotNull(analysis.MostLikelyPrediction);
    }

    [TestMethod]
    public void Analyze_ReturnsFailureForEmptyPredictionCollection()
    {
        const string response = """{ "predictions": [] }""";

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(ImageState.Failure, analysis.State);
        Assert.IsNull(analysis.MostLikelyPrediction);
    }

    [TestMethod]
    public void Analyze_ReturnsFailureForMalformedJson()
    {
        const string response = """{ "predictions": [""";

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(ImageState.Failure, analysis.State);
        Assert.IsNull(analysis.MostLikelyPrediction);
    }
}

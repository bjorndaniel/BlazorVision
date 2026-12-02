namespace BlazorVision.Tests;

[TestClass]
public sealed class PredictionAnalyzerTests
{
    [TestMethod]
    public void PredictionAnalysis_DefaultHasEmptyPredictions()
    {
        var analysis = default(PredictionAnalysis);

        Assert.IsNotNull(analysis.Predictions);
        Assert.IsEmpty(analysis.Predictions);
        Assert.IsNull(analysis.MostLikelyPrediction);
    }

    [TestMethod]
    public void Analyze_OrdersPredictionsByDescendingProbability()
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
        Assert.AreEqual(PredictionResponseStatus.Valid, analysis.ResponseStatus);
        CollectionAssert.AreEqual(
            new[] { "highest", "last", "first" },
            analysis.Predictions.Select(prediction => prediction.tagId).ToArray());
        Assert.IsNotNull(analysis.MostLikelyPrediction);
        Assert.AreSame(analysis.Predictions[0], analysis.MostLikelyPrediction);
    }

    [TestMethod]
    public void Analyze_PreservesSourceOrderForMathematicallyEqualProbabilities()
    {
        const string response = """
            {
              "predictions": [
                { "probability": 0.90, "tagId": "first", "tagName": "Airplane" },
                { "probability": 9e-1, "tagId": "second", "tagName": "Train" },
                { "probability": 0.9000, "tagId": "third", "tagName": "Car" }
              ]
            }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(PredictionResponseStatus.Valid, analysis.ResponseStatus);
        CollectionAssert.AreEqual(
            new[] { "first", "second", "third" },
            analysis.Predictions.Select(prediction => prediction.tagId).ToArray());
    }

    [TestMethod]
    public void Analyze_LimitsPredictionsToTopThree()
    {
        const string response = """
            {
              "predictions": [
                { "probability": 0.20, "tagId": "fifth", "tagName": "Other" },
                { "probability": 0.95, "tagId": "first", "tagName": "Airplane" },
                { "probability": 0.40, "tagId": "fourth", "tagName": "Other" },
                { "probability": 0.80, "tagId": "third", "tagName": "Car" },
                { "probability": 0.90, "tagId": "second", "tagName": "Train" }
              ]
            }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.HasCount(3, analysis.Predictions);
        CollectionAssert.AreEqual(
            new[] { "first", "second", "third" },
            analysis.Predictions.Select(prediction => prediction.tagId).ToArray());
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
    public void Analyze_RetainsPredictionsBelowConfidenceThreshold()
    {
        const string response = """
            {
              "predictions": [
                { "probability": 0.75, "tagId": "threshold", "tagName": "Train" },
                { "probability": 0.60, "tagId": "below", "tagName": "Car" }
              ]
            }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(ImageState.Failure, analysis.State);
        Assert.AreEqual(PredictionResponseStatus.Valid, analysis.ResponseStatus);
        CollectionAssert.AreEqual(
            new[] { "threshold", "below" },
            analysis.Predictions.Select(prediction => prediction.tagId).ToArray());
        Assert.AreSame(analysis.Predictions[0], analysis.MostLikelyPrediction);
    }

    [TestMethod]
    public void Analyze_FiltersNullPredictionEntries()
    {
        const string response = """
            {
              "predictions": [
                { "probability": 0.80, "tagId": "lower", "tagName": "Car" },
                null,
                { "probability": 0.90, "tagId": "higher", "tagName": "Train" }
              ]
            }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(ImageState.Done, analysis.State);
        CollectionAssert.AreEqual(
            new[] { "higher", "lower" },
            analysis.Predictions.Select(prediction => prediction.tagId).ToArray());
    }

    [TestMethod]
    public void Analyze_ReturnsFailureForOnlyNullPredictionEntries()
    {
        const string response = """{ "predictions": [null] }""";

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(ImageState.Failure, analysis.State);
        Assert.AreEqual(PredictionResponseStatus.NoPredictions, analysis.ResponseStatus);
        Assert.IsEmpty(analysis.Predictions);
        Assert.IsNull(analysis.MostLikelyPrediction);
    }

    [TestMethod]
    public void Analyze_ReturnsFailureForEmptyPredictionCollection()
    {
        const string response = """{ "predictions": [] }""";

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(ImageState.Failure, analysis.State);
        Assert.AreEqual(PredictionResponseStatus.NoPredictions, analysis.ResponseStatus);
        Assert.IsEmpty(analysis.Predictions);
        Assert.IsNull(analysis.MostLikelyPrediction);
    }

    [TestMethod]
    public void Analyze_ReturnsFailureForEmptyResponseBody()
    {
        var analysis = PredictionAnalyzer.Analyze(string.Empty);

        Assert.AreEqual(ImageState.Failure, analysis.State);
        Assert.AreEqual(PredictionResponseStatus.Malformed, analysis.ResponseStatus);
        Assert.IsEmpty(analysis.Predictions);
        Assert.IsNull(analysis.MostLikelyPrediction);
    }

    [TestMethod]
    public void Analyze_ReturnsFailureForMalformedJson()
    {
        const string response = """{ "predictions": [""";

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(ImageState.Failure, analysis.State);
        Assert.AreEqual(PredictionResponseStatus.Malformed, analysis.ResponseStatus);
        Assert.IsEmpty(analysis.Predictions);
        Assert.IsNull(analysis.MostLikelyPrediction);
    }

    [TestMethod]
    [DataRow("{ \"predictions\": [{ \"probability\": 0.8, \"tagName\": null }] }")]
    [DataRow("{ \"predictions\": [{ \"probability\": 0.8, \"tagName\": \"\" }] }")]
    [DataRow("{ \"predictions\": [{ \"probability\": 0.8, \"tagName\": \"   \" }] }")]
    public void Analyze_RejectsNullOrBlankTagNames(string response)
    {
        var analysis = PredictionAnalyzer.Analyze(response);

        AssertMalformed(analysis);
    }

    [TestMethod]
    [DataRow("{ \"predictions\": [{ \"probability\": -0.01, \"tagName\": \"Car\" }] }")]
    [DataRow("{ \"predictions\": [{ \"probability\": 1.01, \"tagName\": \"Car\" }] }")]
    [DataRow("{ \"predictions\": [{ \"probability\": 1e100, \"tagName\": \"Car\" }] }")]
    [DataRow("{ \"predictions\": [{ \"tagName\": \"Car\" }] }")]
    [DataRow("{ \"predictions\": [{ \"probability\": null, \"tagName\": \"Car\" }] }")]
    public void Analyze_RejectsMissingOrOutOfRangeProbabilities(string response)
    {
        var analysis = PredictionAnalyzer.Analyze(response);

        AssertMalformed(analysis);
    }

    [TestMethod]
    [DataRow("1.00000001")]
    [DataRow("-1e-50")]
    public void Analyze_RejectsValuesThatWouldRoundIntoFloatRange(string probability)
    {
        var response = $$"""
            { "predictions": [{ "probability": {{probability}}, "tagName": "Car" }] }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        AssertMalformed(analysis);
    }

    [TestMethod]
    [DataRow("0.75000000000000000000000000000000000000000000000001", ImageState.Done)]
    [DataRow("0.74999999999999999999999999999999999999999999999999", ImageState.Failure)]
    public void Analyze_ClassifiesThresholdAdjacentRawValuesExactly(
        string probability,
        ImageState expectedState)
    {
        var response = $$"""
            { "predictions": [{ "probability": {{probability}}, "tagName": "Train" }] }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(PredictionResponseStatus.Valid, analysis.ResponseStatus);
        Assert.AreEqual(expectedState, analysis.State);
        Assert.AreEqual(0.75F, analysis.MostLikelyPrediction!.probability);
    }

    [TestMethod]
    [DataRow("7.51e-1", ImageState.Done)]
    [DataRow("75e-2", ImageState.Failure)]
    [DataRow("0e+100", ImageState.Failure)]
    [DataRow("1E+0", ImageState.Done)]
    public void Analyze_AcceptsCommonExponentForms(string probability, ImageState expectedState)
    {
        var response = $$"""
            { "predictions": [{ "probability": {{probability}}, "tagName": "Airplane" }] }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(PredictionResponseStatus.Valid, analysis.ResponseStatus);
        Assert.AreEqual(expectedState, analysis.State);
        Assert.HasCount(1, analysis.Predictions);
    }

    [TestMethod]
    [DataRow("-0")]
    [DataRow("-0.0")]
    [DataRow("-0e100")]
    [DataRow("0e-100")]
    public void Analyze_CanonicalizesEveryExactZeroToPositiveFloatZero(string probability)
    {
        var response = $$"""
            { "predictions": [{ "probability": {{probability}}, "tagName": "Car" }] }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(PredictionResponseStatus.Valid, analysis.ResponseStatus);
        Assert.AreEqual(ImageState.Failure, analysis.State);
        Assert.AreEqual(0, BitConverter.SingleToInt32Bits(analysis.MostLikelyPrediction!.probability));
        Assert.AreEqual(0D, analysis.MostLikelyPrediction.Percent);
    }

    [TestMethod]
    public void Analyze_RejectsHugePositiveAndNegativeExponentsWithoutThrowing()
    {
        var exponentDigits = new string('9', 100);

        foreach (var probability in new[] { $"1e+{exponentDigits}", $"1e-{exponentDigits}" })
        {
            var response = $$"""
                { "predictions": [{ "probability": {{probability}}, "tagName": "Car" }] }
                """;

            AssertMalformed(PredictionAnalyzer.Analyze(response));
        }
    }

    [TestMethod]
    public void Analyze_RejectsHugeSignificandsWithoutThrowing()
    {
        foreach (var probability in new[]
        {
            $"0.{new string('1', 200)}",
            new string('9', 10_000)
        })
        {
            var response = $$"""
                { "predictions": [{ "probability": {{probability}}, "tagName": "Car" }] }
                """;

            AssertMalformed(PredictionAnalyzer.Analyze(response));
        }
    }

    [TestMethod]
    public void Analyze_OrdersValuesUsingRawPrecisionBeforeFloatConversion()
    {
        const string response = """
            {
              "predictions": [
                { "probability": 0.75000000000000000000000000000000000000000000000001, "tagId": "above", "tagName": "Train" },
                { "probability": 0.74999999999999999999999999999999999999999999999999, "tagId": "below", "tagName": "Car" }
              ]
            }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        Assert.AreEqual(ImageState.Done, analysis.State);
        CollectionAssert.AreEqual(
            new[] { "above", "below" },
            analysis.Predictions.Select(prediction => prediction.tagId).ToArray());
    }

    [TestMethod]
    public void Analyze_RejectsNonJsonNaNProbability()
    {
        const string response = """
            { "predictions": [{ "probability": NaN, "tagName": "Car" }] }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        AssertMalformed(analysis);
    }

    [TestMethod]
    public void Analyze_RejectsWholeResponseWhenAnyNonNullEntryIsInvalid()
    {
        const string response = """
            {
              "predictions": [
                { "probability": 0.95, "tagId": "valid", "tagName": "Airplane" },
                { "probability": 2, "tagId": "invalid", "tagName": "Car" }
              ]
            }
            """;

        var analysis = PredictionAnalyzer.Analyze(response);

        AssertMalformed(analysis);
    }

    private static void AssertMalformed(PredictionAnalysis analysis)
    {
        Assert.AreEqual(ImageState.Failure, analysis.State);
        Assert.AreEqual(PredictionResponseStatus.Malformed, analysis.ResponseStatus);
        Assert.IsEmpty(analysis.Predictions);
        Assert.IsNull(analysis.MostLikelyPrediction);
    }
}

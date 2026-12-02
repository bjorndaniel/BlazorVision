using System.Net;
using System.Text;

namespace BlazorVision.Tests;

[TestClass]
public sealed class ImageAnalysisSessionTests
{
    private const string PredictionUrl = "https://example.test/predict";
    private const string PredictionKey = "test-key";
    private const string ContentType = "application/octet-stream";
    private const string FirstImage = "data:image/png;base64,AQ==";
    private const string SecondImage = "data:image/png;base64,Ag==";

    [TestMethod]
    public async Task AnalyzeAsync_UnsuccessfulStatusEndsInTerminalFailure()
    {
        using var session = CreateSession((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.BadGateway)));
        var selectionId = session.BeginSelection();

        await session.AnalyzeAsync(selectionId, FirstImage);

        Assert.AreEqual(ImageState.Failure, session.State);
        Assert.AreEqual(ImageAnalysisSession.RequestFailedMessage, session.ErrorMessage);
        Assert.IsEmpty(session.Analysis.Predictions);
        Assert.AreEqual(FirstImage, session.PreviewImage);
    }

    [TestMethod]
    public async Task AnalyzeAsync_RequestExceptionEndsInTerminalFailure()
    {
        using var session = CreateSession((_, _) =>
            throw new HttpRequestException("Sensitive transport detail"));
        var selectionId = session.BeginSelection();

        await session.AnalyzeAsync(selectionId, FirstImage);

        Assert.AreEqual(ImageState.Failure, session.State);
        Assert.AreEqual(ImageAnalysisSession.ServiceUnavailableMessage, session.ErrorMessage);
        Assert.DoesNotContain("Sensitive", session.ErrorMessage!);
        Assert.IsEmpty(session.Analysis.Predictions);
    }

    [TestMethod]
    public async Task AnalyzeAsync_CurrentCancellationEndsInServiceFailure()
    {
        using var session = CreateSession((_, _) =>
            throw new OperationCanceledException("Sensitive cancellation detail"));
        var selectionId = session.BeginSelection();

        await session.AnalyzeAsync(selectionId, FirstImage);

        Assert.AreEqual(ImageState.Failure, session.State);
        Assert.AreEqual(ImageAnalysisSession.ServiceUnavailableMessage, session.ErrorMessage);
        Assert.DoesNotContain("Sensitive", session.ErrorMessage!);
    }

    [TestMethod]
    public async Task AnalyzeAsync_UnexpectedExceptionEndsInSafeFailure()
    {
        using var session = CreateSession((_, _) =>
            throw new InvalidOperationException("Sensitive implementation detail"));
        var selectionId = session.BeginSelection();

        await session.AnalyzeAsync(selectionId, FirstImage);

        Assert.AreEqual(ImageState.Failure, session.State);
        Assert.AreEqual(ImageAnalysisSession.UnexpectedErrorMessage, session.ErrorMessage);
        Assert.DoesNotContain("Sensitive", session.ErrorMessage!);
    }

    [TestMethod]
    [DataRow("{ \"predictions\": [] }", ImageAnalysisSession.EmptyResponseMessage)]
    [DataRow("{ \"predictions\": [", ImageAnalysisSession.MalformedResponseMessage)]
    public async Task AnalyzeAsync_MapsInvalidSuccessfulResponseToSafeFailure(
        string responseBody,
        string expectedMessage)
    {
        using var session = CreateSession((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
        }));
        var selectionId = session.BeginSelection();

        await session.AnalyzeAsync(selectionId, FirstImage);

        Assert.AreEqual(ImageState.Failure, session.State);
        Assert.AreEqual(expectedMessage, session.ErrorMessage);
        Assert.IsEmpty(session.Analysis.Predictions);
        Assert.AreEqual(FirstImage, session.PreviewImage);
    }

    [TestMethod]
    public async Task AnalyzeAsync_OversizedSuccessfulResponseStopsAtLimitAndReturnsSafeFailure()
    {
        var responseBytes = new byte[ImageAnalysisSession.MaximumResponseBodyBytes + 1024];
        var responseStream = new TrackingNonSeekableStream(responseBytes);
        var content = new StreamContent(responseStream);
        Assert.IsNull(content.Headers.ContentLength);

        using var session = CreateSession((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = content
        }));
        var selectionId = session.BeginSelection();

        await session.AnalyzeAsync(selectionId, FirstImage);

        Assert.AreEqual(ImageAnalysisSession.MaximumResponseBodyBytes + 1, responseStream.BytesRead);
        Assert.AreEqual(ImageState.Failure, session.State);
        Assert.AreEqual(ImageAnalysisSession.MalformedResponseMessage, session.ErrorMessage);
        Assert.IsEmpty(session.Analysis.Predictions);
    }

    [TestMethod]
    public async Task Dispose_CancelsOutstandingRequestAndPreventsCompletionFromApplying()
    {
        var requestStarted = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var session = CreateSession(async (_, cancellationToken) =>
        {
            requestStarted.SetResult(cancellationToken);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return ValidResponse("Airplane");
        });
        var selectionId = session.BeginSelection();
        var analysisTask = session.AnalyzeAsync(selectionId, FirstImage);
        var requestToken = await requestStarted.Task;

        session.Dispose();
        await analysisTask;

        Assert.IsTrue(requestToken.IsCancellationRequested);
        Assert.AreEqual(ImageState.Analyzing, session.State);
        Assert.IsNull(session.ErrorMessage);
        Assert.ThrowsExactly<ObjectDisposedException>(() => session.BeginSelection());
    }

    [TestMethod]
    public async Task AnalyzeAsync_AddsPredictionKeyOnlyToItsRequest()
    {
        string? observedKey = null;
        using var client = new HttpClient(new DelegateHandler((request, _) =>
        {
            observedKey = request.Headers.GetValues("Prediction-Key").Single();
            return Task.FromResult(ValidResponse("Train"));
        }));
        using var session = new ImageAnalysisSession(
            client,
            PredictionUrl,
            PredictionKey,
            ContentType);
        var selectionId = session.BeginSelection();

        await session.AnalyzeAsync(selectionId, FirstImage);

        Assert.AreEqual(PredictionKey, observedKey);
        Assert.IsFalse(client.DefaultRequestHeaders.Contains("Prediction-Key"));
        Assert.AreEqual(ImageState.Done, session.State);
    }

    [TestMethod]
    public async Task AnalyzeAsync_StaleSuccessfulRequestCannotOverwriteNewerSelection()
    {
        var firstResponse = new TaskCompletionSource<HttpResponseMessage>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var secondResponse = new TaskCompletionSource<HttpResponseMessage>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken firstRequestToken = default;

        using var session = CreateSession(async (request, cancellationToken) =>
        {
            var image = await request.Content!.ReadAsByteArrayAsync();
            if (image[0] == 1)
            {
                firstRequestToken = cancellationToken;
                return await firstResponse.Task;
            }

            return await secondResponse.Task;
        });

        var firstSelection = session.BeginSelection();
        var firstAnalysis = session.AnalyzeAsync(firstSelection, FirstImage);

        var secondSelection = session.BeginSelection();
        Assert.IsTrue(firstRequestToken.IsCancellationRequested);
        var secondAnalysis = session.AnalyzeAsync(secondSelection, SecondImage);
        secondResponse.SetResult(ValidResponse("Train"));
        await secondAnalysis;

        firstResponse.SetResult(ValidResponse("Airplane"));
        await firstAnalysis;

        Assert.AreEqual(SecondImage, session.PreviewImage);
        Assert.AreEqual(ImageState.Done, session.State);
        Assert.IsNull(session.ErrorMessage);
        Assert.AreEqual("Train", session.Analysis.MostLikelyPrediction?.tagName);
    }

    [TestMethod]
    public async Task OlderDecodeCompletionCannotChangeCurrentLoadingSelection()
    {
        using var session = CreateSession((_, _) => Task.FromResult(ValidResponse("Car")));
        var firstSelection = session.BeginSelection();
        var secondSelection = session.BeginSelection();

        var failureApplied = session.FailSelection(firstSelection);
        await session.AnalyzeAsync(firstSelection, FirstImage);

        Assert.IsFalse(failureApplied);
        Assert.AreEqual(ImageState.Loading, session.State);
        Assert.IsNull(session.ErrorMessage);
        Assert.IsNull(session.PreviewImage);

        Assert.IsTrue(session.FailSelection(secondSelection));
        Assert.AreEqual(ImageState.Failure, session.State);
    }

    [TestMethod]
    public async Task DecodeFailureKeepsLastSuccessfullyDecodedPreview()
    {
        using var session = CreateSession((_, _) => Task.FromResult(ValidResponse("Car")));
        var firstSelection = session.BeginSelection();
        await session.AnalyzeAsync(firstSelection, FirstImage);

        var failedSelection = session.BeginSelection();
        session.FailSelection(failedSelection);

        Assert.AreEqual(ImageState.Failure, session.State);
        Assert.AreEqual(ImageAnalysisSession.InvalidImageMessage, session.ErrorMessage);
        Assert.AreEqual(FirstImage, session.PreviewImage);
    }

    [TestMethod]
    public async Task AnalyzeAsync_ImageAtByteLimitIsAccepted()
    {
        var requestCount = 0;
        var observedImageLength = 0;
        using var session = CreateSession(async (request, _) =>
        {
            requestCount++;
            observedImageLength = (await request.Content!.ReadAsByteArrayAsync()).Length;
            return ValidResponse("Car");
        });
        var imageBytes = new byte[ImageAnalysisSession.MaximumImageBytes];
        var dataUrl = "data:image/png;base64," + Convert.ToBase64String(imageBytes);
        var selectionId = session.BeginSelection();

        await session.AnalyzeAsync(selectionId, dataUrl);

        Assert.AreEqual(1, requestCount);
        Assert.AreEqual(ImageAnalysisSession.MaximumImageBytes, observedImageLength);
        Assert.AreEqual(ImageState.Done, session.State);
        Assert.AreEqual(dataUrl, session.PreviewImage);
    }

    [TestMethod]
    public async Task AnalyzeAsync_OneByteOverLimitIsRejectedBeforeRequestAndPreservesPreview()
    {
        var requestCount = 0;
        using var session = CreateSession((_, _) =>
        {
            requestCount++;
            return Task.FromResult(ValidResponse("Car"));
        });
        var firstSelection = session.BeginSelection();
        await session.AnalyzeAsync(firstSelection, FirstImage);
        var overLimitBytes = new byte[ImageAnalysisSession.MaximumImageBytes + 1];
        var overLimitDataUrl = "data:image/png;base64," + Convert.ToBase64String(overLimitBytes);
        Assert.AreEqual(
            ImageAnalysisSession.MaximumImageBase64Characters,
            overLimitDataUrl.Length - "data:image/png;base64,".Length,
            "This case must pass the encoded-character bound and exercise the decoded-byte bound.");
        var overLimitSelection = session.BeginSelection();

        await session.AnalyzeAsync(overLimitSelection, overLimitDataUrl);

        Assert.AreEqual(1, requestCount);
        Assert.AreEqual(ImageState.Failure, session.State);
        Assert.AreEqual(ImageAnalysisSession.InvalidImageMessage, session.ErrorMessage);
        Assert.AreEqual(FirstImage, session.PreviewImage);
        Assert.IsEmpty(session.Analysis.Predictions);
    }

    [TestMethod]
    public async Task AnalyzeAsync_OverlongBase64IsRejectedBeforeRequest()
    {
        var requestCount = 0;
        using var session = CreateSession((_, _) =>
        {
            requestCount++;
            return Task.FromResult(ValidResponse("Car"));
        });
        var dataUrl = "data:image/png;base64," +
            new string('A', ImageAnalysisSession.MaximumImageBase64Characters + 4);
        var selectionId = session.BeginSelection();

        await session.AnalyzeAsync(selectionId, dataUrl);

        Assert.AreEqual(0, requestCount);
        Assert.AreEqual(ImageState.Failure, session.State);
        Assert.AreEqual(ImageAnalysisSession.InvalidImageMessage, session.ErrorMessage);
        Assert.IsNull(session.PreviewImage);
    }

    [TestMethod]
    [DataRow("data:image/webp;base64,AQ==")]
    [DataRow("data:image/png;charset=utf-8;base64,AQ==")]
    [DataRow("data:text/plain;base64,AQ==")]
    public async Task AnalyzeAsync_UnsupportedDataUrlMediaPrefixIsRejected(string dataUrl)
    {
        var requestCount = 0;
        using var session = CreateSession((_, _) =>
        {
            requestCount++;
            return Task.FromResult(ValidResponse("Car"));
        });
        var selectionId = session.BeginSelection();

        await session.AnalyzeAsync(selectionId, dataUrl);

        Assert.AreEqual(0, requestCount);
        Assert.AreEqual(ImageState.Failure, session.State);
        Assert.AreEqual(ImageAnalysisSession.InvalidImageMessage, session.ErrorMessage);
    }

    private static ImageAnalysisSession CreateSession(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> response) =>
        new(
            new HttpClient(new DelegateHandler(response)),
            PredictionUrl,
            PredictionKey,
            ContentType);

    private static HttpResponseMessage ValidResponse(string tagName) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            $$"""{ "predictions": [{ "probability": 0.9, "tagName": "{{tagName}}" }] }""",
            Encoding.UTF8,
            "application/json")
    };

    private sealed class DelegateHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> response)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => response(request, cancellationToken);
    }

    private sealed class TrackingNonSeekableStream(byte[] buffer) : MemoryStream(buffer)
    {
        public override bool CanSeek => false;

        public int BytesRead { get; private set; }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> destination,
            CancellationToken cancellationToken = default)
        {
            var bytesRead = await base.ReadAsync(destination, cancellationToken);
            BytesRead += bytesRead;
            return bytesRead;
        }
    }
}

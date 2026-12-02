using System.Net.Http.Headers;
using System.Text;

namespace BlazorVision;

public sealed class ImageAnalysisSession : IDisposable
{
    public const string InvalidImageMessage = "We couldn't read the selected image. Please choose another image and try again.";
    public const string ServiceUnavailableMessage = "We couldn't reach the prediction service. Check your connection and try again.";
    public const string RequestFailedMessage = "The prediction service couldn't analyze this image. Please try again later.";
    public const string MalformedResponseMessage = "We couldn't read the prediction results. Please try again with another image.";
    public const string EmptyResponseMessage = "The prediction service returned no matches for this image. Please try another image.";
    public const string UnexpectedErrorMessage = "We couldn't analyze this image. Please try again.";

    /// <summary>
    /// Maximum accepted prediction response size. One MiB comfortably exceeds normal Custom
    /// Vision JSON while bounding browser memory and parser work for hostile service responses.
    /// </summary>
    public const int MaximumResponseBodyBytes = 1024 * 1024;

    /// <summary>
    /// Maximum encoded image-file bytes accepted for a prediction. Four MiB covers normal
    /// Custom Vision browser-demo inputs while bounding data-URL and request allocations.
    /// </summary>
    public const int MaximumImageBytes = 4 * 1024 * 1024;

    /// <summary>
    /// Maximum base64 payload characters needed to represent <see cref="MaximumImageBytes"/>.
    /// </summary>
    public const int MaximumImageBase64Characters = ((MaximumImageBytes + 2) / 3) * 4;

    private const int ResponseReadBufferBytes = 8192;
    private static readonly string[] AcceptedImageDataUrlPrefixes =
    [
        "data:image/jpeg;base64,",
        "data:image/png;base64,",
        "data:image/gif;base64,",
        "data:image/bmp;base64,"
    ];
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly object gate = new();
    private readonly HttpClient httpClient;
    private readonly string predictionUrl;
    private readonly string predictionKey;
    private readonly string contentType;
    private long currentSelectionId;
    private CancellationTokenSource? requestCancellation;
    private bool disposed;
    private string? previewImage;
    private PredictionAnalysis analysis;
    private ImageState state;
    private string? errorMessage;

    public ImageAnalysisSession(
        HttpClient httpClient,
        string predictionUrl,
        string predictionKey,
        string contentType)
    {
        this.httpClient = httpClient;
        this.predictionUrl = predictionUrl;
        this.predictionKey = predictionKey;
        this.contentType = contentType;
    }

    public string? PreviewImage
    {
        get
        {
            lock (gate)
            {
                return previewImage;
            }
        }
    }

    public PredictionAnalysis Analysis
    {
        get
        {
            lock (gate)
            {
                return analysis;
            }
        }
    }

    public ImageState State
    {
        get
        {
            lock (gate)
            {
                return state;
            }
        }
    }

    public string? ErrorMessage
    {
        get
        {
            lock (gate)
            {
                return errorMessage;
            }
        }
    }

    public long BeginSelection()
    {
        CancellationTokenSource? previousCancellation;
        long selectionId;

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            selectionId = ++currentSelectionId;
            previousCancellation = requestCancellation;
            requestCancellation = null;
            analysis = default;
            errorMessage = null;
            state = ImageState.Loading;
        }

        Cancel(previousCancellation);
        return selectionId;
    }

    public bool IsCurrentSelection(long selectionId)
    {
        lock (gate)
        {
            return !disposed && selectionId == currentSelectionId;
        }
    }

    public bool FailSelection(long selectionId, string message = InvalidImageMessage)
    {
        lock (gate)
        {
            if (disposed || selectionId != currentSelectionId)
            {
                return false;
            }

            SetFailure(message);
            return true;
        }
    }

    public async Task AnalyzeAsync(long selectionId, string imageDataUrl)
    {
        byte[] imageBytes;

        try
        {
            imageBytes = DecodeImageDataUrl(imageDataUrl);
        }
        catch (FormatException)
        {
            FailSelection(selectionId, InvalidImageMessage);
            return;
        }

        CancellationTokenSource cancellation;
        lock (gate)
        {
            if (disposed || selectionId != currentSelectionId)
            {
                return;
            }

            previewImage = imageDataUrl;
            analysis = default;
            errorMessage = null;
            state = ImageState.Analyzing;
            cancellation = new CancellationTokenSource();
            requestCancellation = cancellation;
        }

        var cancellationToken = cancellation.Token;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, predictionUrl);
            request.Headers.Add("Prediction-Key", predictionKey);
            request.Content = new ByteArrayContent(imageBytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);

            using var response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                FailSelection(selectionId, RequestFailedMessage);
                return;
            }

            var result = await ReadResponseBodyAsync(response.Content, cancellationToken);
            if (result is null)
            {
                FailSelection(selectionId, MalformedResponseMessage);
                return;
            }

            ApplyAnalysis(selectionId, PredictionAnalyzer.Analyze(result));
        }
        catch (HttpRequestException)
        {
            FailSelection(selectionId, ServiceUnavailableMessage);
        }
        catch (OperationCanceledException)
        {
            if (IsCurrentSelection(selectionId))
            {
                FailSelection(selectionId, ServiceUnavailableMessage);
            }
        }
        catch (Exception)
        {
            FailSelection(selectionId, UnexpectedErrorMessage);
        }
        finally
        {
            lock (gate)
            {
                if (!disposed &&
                    selectionId == currentSelectionId &&
                    state == ImageState.Analyzing)
                {
                    SetFailure(UnexpectedErrorMessage);
                }

                if (ReferenceEquals(requestCancellation, cancellation))
                {
                    requestCancellation = null;
                }
            }

            cancellation.Dispose();
        }
    }

    public void Dispose()
    {
        CancellationTokenSource? cancellation;

        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            currentSelectionId++;
            cancellation = requestCancellation;
            requestCancellation = null;
        }

        Cancel(cancellation);
    }

    private static async Task<string?> ReadResponseBodyAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        var declaredLength = content.Headers.ContentLength;
        if (declaredLength > MaximumResponseBodyBytes)
        {
            return null;
        }

        await using var responseStream = await content.ReadAsStreamAsync(cancellationToken);
        var initialCapacity = declaredLength is >= 0
            ? (int)declaredLength.Value
            : 0;
        using var body = new MemoryStream(initialCapacity);
        var buffer = new byte[ResponseReadBufferBytes];

        while (true)
        {
            var bytesRemaining = MaximumResponseBodyBytes - (int)body.Length;
            var bytesRead = await responseStream.ReadAsync(
                buffer.AsMemory(0, Math.Min(buffer.Length, bytesRemaining + 1)),
                cancellationToken);
            if (bytesRead == 0)
            {
                break;
            }

            if (bytesRead > bytesRemaining)
            {
                return null;
            }

            body.Write(buffer, 0, bytesRead);
        }

        try
        {
            return StrictUtf8.GetString(body.GetBuffer(), 0, (int)body.Length);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static byte[] DecodeImageDataUrl(string imageDataUrl)
    {
        if (string.IsNullOrEmpty(imageDataUrl))
        {
            throw new FormatException();
        }

        var payloadStart = -1;
        foreach (var prefix in AcceptedImageDataUrlPrefixes)
        {
            if (imageDataUrl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                payloadStart = prefix.Length;
                break;
            }
        }

        if (payloadStart < 0)
        {
            throw new FormatException();
        }

        var payload = imageDataUrl.AsSpan(payloadStart);
        if (payload.Length == 0 ||
            payload.Length > MaximumImageBase64Characters ||
            payload.Length % 4 != 0)
        {
            throw new FormatException();
        }

        var padding = payload[^1] == '='
            ? payload[^2] == '=' ? 2 : 1
            : 0;
        var contentLength = payload.Length - padding;
        for (var index = 0; index < contentLength; index++)
        {
            var character = payload[index];
            if (!((character >= 'A' && character <= 'Z') ||
                  (character >= 'a' && character <= 'z') ||
                  (character >= '0' && character <= '9') ||
                  character is '+' or '/'))
            {
                throw new FormatException();
            }
        }

        var decodedLength = (payload.Length / 4 * 3) - padding;
        if (decodedLength <= 0 || decodedLength > MaximumImageBytes)
        {
            throw new FormatException();
        }

        var bytes = new byte[decodedLength];
        if (!Convert.TryFromBase64Chars(payload, bytes, out var bytesWritten) ||
            bytesWritten != decodedLength ||
            bytesWritten > MaximumImageBytes)
        {
            throw new FormatException();
        }

        return bytes;
    }

    private void ApplyAnalysis(long selectionId, PredictionAnalysis newAnalysis)
    {
        lock (gate)
        {
            if (disposed || selectionId != currentSelectionId)
            {
                return;
            }

            analysis = newAnalysis;
            state = newAnalysis.State;
            errorMessage = newAnalysis.ResponseStatus switch
            {
                PredictionResponseStatus.Valid => null,
                PredictionResponseStatus.NoPredictions => EmptyResponseMessage,
                PredictionResponseStatus.Malformed => MalformedResponseMessage,
                _ => UnexpectedErrorMessage
            };
        }
    }

    private void SetFailure(string message)
    {
        analysis = default;
        errorMessage = message;
        state = ImageState.Failure;
    }

    private static void Cancel(CancellationTokenSource? cancellation)
    {
        if (cancellation is null)
        {
            return;
        }

        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The request completion owns disposal and may have won the race.
        }
    }
}

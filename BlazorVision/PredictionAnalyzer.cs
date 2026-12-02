using System.Globalization;
using System.Text;
using System.Text.Json;

namespace BlazorVision;

public static class PredictionAnalyzer
{
    private static readonly ExactJsonNumber ConfidenceThreshold = ExactJsonNumber.Parse("0.75");
    private static readonly ExactJsonNumber MaximumProbability = ExactJsonNumber.Parse("1");

    public static PredictionAnalysis Analyze(string response)
    {
        try
        {
            using var document = JsonDocument.Parse(response);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("predictions", out var predictionsElement))
            {
                return document.RootElement.ValueKind == JsonValueKind.Object
                    ? NoPredictions()
                    : Malformed();
            }

            if (predictionsElement.ValueKind == JsonValueKind.Null)
            {
                return NoPredictions();
            }

            if (predictionsElement.ValueKind != JsonValueKind.Array)
            {
                return Malformed();
            }

            var predictions = new List<ValidatedPrediction>(predictionsElement.GetArrayLength());
            foreach (var entry in predictionsElement.EnumerateArray())
            {
                // Null array entries carry no prediction. Every actual entry must satisfy
                // the complete semantic schema or the response is rejected as a whole.
                if (entry.ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                if (entry.ValueKind != JsonValueKind.Object ||
                    !entry.TryGetProperty("tagName", out var tagNameElement) ||
                    tagNameElement.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(tagNameElement.GetString()) ||
                    !entry.TryGetProperty("probability", out var probabilityElement) ||
                    probabilityElement.ValueKind != JsonValueKind.Number ||
                    !ExactJsonNumber.TryParse(probabilityElement.GetRawText(), out var exactProbability) ||
                    (exactProbability.IsNegative && !exactProbability.IsZero) ||
                    exactProbability.CompareTo(MaximumProbability) > 0)
                {
                    return Malformed();
                }

                var tagId = string.Empty;
                if (entry.TryGetProperty("tagId", out var tagIdElement))
                {
                    if (tagIdElement.ValueKind == JsonValueKind.String)
                    {
                        tagId = tagIdElement.GetString() ?? string.Empty;
                    }
                    else if (tagIdElement.ValueKind != JsonValueKind.Null)
                    {
                        return Malformed();
                    }
                }

                // Conversion happens only after the raw JSON number has been checked exactly.
                // The exact value remains alongside the display model for ordering and thresholding.
                predictions.Add(new ValidatedPrediction(
                    new Prediction
                    {
                        // JSON negative-zero forms are mathematically zero. Canonicalize before
                        // the display model can preserve a negative IEEE-754 sign bit.
                        probability = exactProbability.IsZero ? 0F : probabilityElement.GetSingle(),
                        tagId = tagId,
                        tagName = tagNameElement.GetString()!
                    },
                    exactProbability));
            }

            var topPredictions = predictions
                .OrderByDescending(candidate => candidate.ExactProbability)
                .Take(3)
                .ToArray();

            if (topPredictions.Length == 0)
            {
                return NoPredictions();
            }

            var state = topPredictions[0].ExactProbability.CompareTo(ConfidenceThreshold) > 0
                ? ImageState.Done
                : ImageState.Failure;

            return new PredictionAnalysis(
                state,
                topPredictions.Select(candidate => candidate.Prediction).ToArray(),
                PredictionResponseStatus.Valid);
        }
        catch (JsonException)
        {
            return Malformed();
        }
        catch (FormatException)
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

    private sealed record ValidatedPrediction(
        Prediction Prediction,
        ExactJsonNumber ExactProbability);

    /// <summary>
    /// Compares JSON decimal/exponent numbers without first converting them to a binary float.
    /// It stores significant digits and the decimal-point position, so even exponents and
    /// fractions beyond decimal/double precision retain their mathematical ordering.
    /// </summary>
    private sealed class ExactJsonNumber : IComparable<ExactJsonNumber>
    {
        // Custom Vision emits short probability decimals. These deliberately generous limits
        // retain ordinary scientific notation while bounding every allocation and numeric parse.
        private const int MaximumRawTokenCharacters = 256;
        private const int MaximumSignificandDigits = 128;
        private const int MaximumExponentDigits = 5;
        private const int MaximumAbsoluteExponent = 10_000;

        private ExactJsonNumber(bool isNegative, bool isZero, string digits, int decimalPosition)
        {
            IsNegative = isNegative;
            IsZero = isZero;
            this.digits = digits;
            this.decimalPosition = decimalPosition;
        }

        private readonly string digits;
        private readonly int decimalPosition;

        public bool IsNegative { get; }
        public bool IsZero { get; }

        public static ExactJsonNumber Parse(string raw)
        {
            if (!TryParse(raw, out var value))
            {
                throw new FormatException("The value is not a JSON number.");
            }

            return value;
        }

        public static bool TryParse(string raw, out ExactJsonNumber value)
        {
            value = null!;
            if (string.IsNullOrEmpty(raw) || raw.Length > MaximumRawTokenCharacters)
            {
                return false;
            }

            var index = 0;
            var isNegative = raw[index] == '-';
            if (isNegative && ++index == raw.Length)
            {
                return false;
            }

            var exponentIndex = raw.IndexOfAny(['e', 'E'], index);
            var significandEnd = exponentIndex >= 0 ? exponentIndex : raw.Length;
            var decimalIndex = raw.IndexOf('.', index, significandEnd - index);
            var significandDigits = significandEnd - index - (decimalIndex >= 0 ? 1 : 0);
            if (significandDigits is <= 0 or > MaximumSignificandDigits)
            {
                return false;
            }

            var exponent = 0;
            if (exponentIndex >= 0)
            {
                var exponentDigitsStart = exponentIndex + 1;
                if (exponentDigitsStart < raw.Length &&
                    raw[exponentDigitsStart] is '+' or '-')
                {
                    exponentDigitsStart++;
                }

                var exponentDigits = raw.Length - exponentDigitsStart;
                if (exponentDigits is <= 0 or > MaximumExponentDigits ||
                    !int.TryParse(
                        raw.AsSpan(exponentIndex + 1),
                        NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture,
                        out exponent) ||
                    exponent is < -MaximumAbsoluteExponent or > MaximumAbsoluteExponent)
                {
                    return false;
                }
            }

            var fractionalDigits = decimalIndex >= 0 ? significandEnd - decimalIndex - 1 : 0;
            var digitsBuilder = new StringBuilder(significandDigits);
            for (var position = index; position < significandEnd; position++)
            {
                var character = raw[position];
                if (character != '.')
                {
                    digitsBuilder.Append(character);
                }
            }

            var allDigits = digitsBuilder.ToString();
            var firstSignificantDigit = 0;
            while (firstSignificantDigit < allDigits.Length && allDigits[firstSignificantDigit] == '0')
            {
                firstSignificantDigit++;
            }

            if (firstSignificantDigit == allDigits.Length)
            {
                // Exponents cannot change mathematical zero. Also discard a lexical minus so
                // exact zero is canonical before later conversion to the display model.
                value = new ExactJsonNumber(false, true, "0", 0);
                return true;
            }

            var significantDigits = allDigits[firstSignificantDigit..];
            var decimalPosition = exponent - fractionalDigits + significantDigits.Length;
            value = new ExactJsonNumber(isNegative, false, significantDigits, decimalPosition);
            return true;
        }

        public int CompareTo(ExactJsonNumber? other)
        {
            if (other is null)
            {
                return 1;
            }

            if (IsZero || other.IsZero)
            {
                if (IsZero && other.IsZero)
                {
                    return 0;
                }

                return IsZero
                    ? (other.IsNegative ? 1 : -1)
                    : (IsNegative ? -1 : 1);
            }

            if (IsNegative != other.IsNegative)
            {
                return IsNegative ? -1 : 1;
            }

            var magnitudeComparison = decimalPosition.CompareTo(other.decimalPosition);
            if (magnitudeComparison == 0)
            {
                var length = Math.Max(digits.Length, other.digits.Length);
                for (var index = 0; index < length; index++)
                {
                    var left = index < digits.Length ? digits[index] : '0';
                    var right = index < other.digits.Length ? other.digits[index] : '0';
                    if (left != right)
                    {
                        magnitudeComparison = left.CompareTo(right);
                        break;
                    }
                }
            }

            return IsNegative ? -magnitudeComparison : magnitudeComparison;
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

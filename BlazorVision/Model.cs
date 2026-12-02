namespace BlazorVision;

public class Predictions
{
    public string id { get; set; } = string.Empty;
    public string project { get; set; } = string.Empty;
    public string iteration { get; set; } = string.Empty;
    public DateTime created { get; set; }
    public Prediction?[] predictions { get; set; } = [];
}

public class Prediction
{
    public float probability { get; set; }
    public string tagId { get; set; } = string.Empty;
    public string tagName { get; set; } = string.Empty;
    public double Percent => Math.Round(probability * 100, 2);
    public string Result =>
        probability > 0.75 ?
            $"I'm {Percent}% sure that this image is {(string.Equals(tagName, "Airplane", StringComparison.Ordinal) ? "an" : "a")} {tagName}" :
            "I'm not sure what this is but probably not a plane, train or automobile...";
}
public enum ImageState
{
    NA,
    Loading,
    Analyzing,
    Done,
    Failure
}

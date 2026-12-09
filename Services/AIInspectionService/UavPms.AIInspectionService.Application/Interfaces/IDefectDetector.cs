using System.Text.Json.Serialization;

namespace UavPms.AIInspectionService.Application.Interfaces;

public interface IDefectDetector
{
    Task<DetectorOutput> DetectAsync(byte[] image, CancellationToken ct);
}

public sealed record DetectorOutput(string Model, int Width, int Height, DetectorBox[] Detections);
public sealed record DetectorBox(
    [property: JsonPropertyName("class_name")] string ClassName,
    double Confidence,
    [property: JsonPropertyName("bbox_xyxy")] double[] Box);

public sealed class InferenceException(string code, bool transient = false) : Exception(code)
{
    public string Code { get; } = code;
    public bool Transient { get; } = transient;
}
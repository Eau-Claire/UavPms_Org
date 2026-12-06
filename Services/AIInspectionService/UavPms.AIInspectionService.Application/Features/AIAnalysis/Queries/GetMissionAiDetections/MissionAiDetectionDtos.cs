using System;
using System.Collections.Generic;

namespace UavPms.AIInspectionService.Application.Features.AIAnalysis.Queries.GetMissionAiDetections;

public class MissionAiDetectionMediaDto
{
    public Guid MediaId { get; set; }
    public Guid MissionId { get; set; }
    public Guid? TowerId { get; set; }
    public string MediaType { get; set; } = string.Empty;
    public string FileUrl { get; set; } = string.Empty;
    /// <summary>Derived: model name of the latest AI run on this media, "Manual" when only manual anomalies exist.</summary>
    public string AiSource { get; set; } = string.Empty;
    public string ValidationStatus { get; set; } = string.Empty;
    public DateTime CapturedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public int DetectionCount { get; set; }
    public MissionAiVideoMetadataDto? VideoMetadata { get; set; }
    public List<MissionAiDetectionDto> Detections { get; set; } = new();
}

public class MissionAiVideoMetadataDto
{
    public double? Duration { get; set; }
    public double? Fps { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
}

public class MissionAiGpsDto
{
    public double? Lat { get; set; }
    public double? Lng { get; set; }
}

public class MissionAiDetectionDto
{
    public Guid Id { get; set; }
    public Guid? MediaId { get; set; }
    public Guid? AnalysisRunId { get; set; }
    public string? ExecutionLocation { get; set; }
    public Guid? SupersededById { get; set; }
    public string? AiDetectionId { get; set; }
    public string CategoryCode { get; set; } = string.Empty;
    public string Class { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string CategoryDescription { get; set; } = string.Empty;
    public double SeverityWeight { get; set; }
    public bool IsEmergencyClass { get; set; }
    public double ConfidenceScore { get; set; }
    public double Confidence { get; set; }
    public int? FrameIndex { get; set; }
    /// <summary>Frame time in seconds (column FrameTimeSeconds); JSON name kept for the frontend.</summary>
    public double? Timestamp { get; set; }
    public string? ImageUrl { get; set; }
    public string? CropUrl { get; set; }
    public MissionAiGpsDto? Gps { get; set; }
    public string? TargetAssetType { get; set; }
    public Guid? TowerId { get; set; }
    public Guid? SpanId { get; set; }
    public string ValidationStatus { get; set; } = string.Empty;
    /// <summary>Derived: "Manual" when AnalysisRunId is null, otherwise the run model name.</summary>
    public string AiSource { get; set; } = string.Empty;
    public Guid? AnalystId { get; set; }
    public string AnalystNotes { get; set; } = string.Empty;
    public string? AnalystFeedback { get; set; }
    public string? MaintenanceTaskId { get; set; }
    public string? EmergencyAlertId { get; set; }
    public MissionAiBoundingBoxDto? BoundingBox { get; set; }
    public string RawBoundingBox { get; set; } = string.Empty;
    public DateTime? ValidatedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class MissionAiBoundingBoxDto
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

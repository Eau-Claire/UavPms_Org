using System;
using System.Collections.Generic;
using System.Linq;
using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Application.Features.Inspections.DTOs;

public class InspectionReportDto
{
    public Guid Id { get; set; }
    public Guid MissionId { get; set; }
    public Guid? TowerId { get; set; }
    public string MediaType { get; set; } = string.Empty;
    public string FileUrl { get; set; } = string.Empty;
    public string AiSource { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string AiProcessingStatus { get; set; } = string.Empty;
    public string ReviewStatus { get; set; } = string.Empty;
    public Guid? ParentMediaId { get; set; }
    public double? TimestampSeconds { get; set; }
    public Guid? ReviewedById { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string ValidationStatus { get; set; } = string.Empty;
    public DateTime CapturedAt { get; set; }
    public DateTime CreatedAt { get; set; }

    public List<DetectedAnomalyDto> DetectedAnomalies { get; set; } = new();

    /// <summary>Ánh xạ 1-1 thực thể InspectionMedia (kể cả media 0 lỗi và frame cắt con) sang DTO hợp nhất.</summary>
    public static InspectionReportDto FromEntity(InspectionMedia media) => new()
    {
        Id = media.Id,
        MissionId = media.MissionId ?? Guid.Empty,
        TowerId = media.TowerId,
        MediaType = media.MediaType,
        FileUrl = media.FileUrl,
        AiSource = media.AnalysisRuns.OrderByDescending(r => r.CreatedAt).Select(r => r.ModelName).FirstOrDefault() ?? string.Empty,
        Source = media.Source,
        AiProcessingStatus = media.AiProcessingStatus,
        ReviewStatus = media.ReviewStatus,
        ParentMediaId = media.ParentMediaId,
        TimestampSeconds = media.TimestampSeconds,
        ReviewedById = media.ReviewedById,
        ReviewedAt = media.ReviewedAt,
        ValidationStatus = media.ValidationStatus,
        CapturedAt = media.CapturedAt,
        CreatedAt = media.CreatedAt,
        DetectedAnomalies = media.DetectedAnomalies
            .Where(a => !a.IsDeleted)
            .Select(a => new DetectedAnomalyDto
            {
                Id = a.Id,
                MediaId = a.MediaId ?? Guid.Empty,
                TowerId = a.TowerId,
                SpanId = a.SpanId,
                TargetAssetType = a.TargetAssetType,
                CategoryName = a.Category?.CategoryName ?? string.Empty,
                DefectType = a.Category?.CategoryCode ?? string.Empty,
                ConfidenceScore = a.ConfidenceScore,
                ValidationStatus = a.ValidationStatus,
                AiSource = a.AnalysisRun?.ModelName ?? DetectedAnomaly.ManualSource,
                BoundingBox = a.BoundingBox,
                ValidatedAt = a.ValidatedAt,
                CreatedAt = a.CreatedAt
            }).ToList()
    };
}

public class DetectedAnomalyDto
{
    public Guid Id { get; set; }
    public Guid MediaId { get; set; }
    public Guid? TowerId { get; set; }
    public Guid? SpanId { get; set; }
    public string? TargetAssetType { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string DefectType { get; set; } = string.Empty;
    public double ConfidenceScore { get; set; }
    public string ValidationStatus { get; set; } = string.Empty;
    public string AiSource { get; set; } = string.Empty;
    public string BoundingBox { get; set; } = string.Empty;
    public DateTime? ValidatedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

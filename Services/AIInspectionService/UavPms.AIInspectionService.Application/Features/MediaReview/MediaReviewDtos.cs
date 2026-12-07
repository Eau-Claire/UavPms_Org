using System;

namespace UavPms.AIInspectionService.Application.Features.MediaReview;

/// <summary>DTO kết quả Mark Clean media sau thẩm định độc lập của Analyst (BE-REQ-205).</summary>
public sealed record MediaReviewStatusDto(
    Guid Id,
    Guid MissionId,
    string Source,
    string AiProcessingStatus,
    string ReviewStatus,
    string ValidationStatus,
    Guid? ReviewedById,
    DateTime? ReviewedAt);

/// <summary>DTO trả về sau khi cắt frame thủ công từ video (BE-REQ-205 Q4).</summary>
public sealed record CapturedFrameDto(
    Guid Id,
    Guid MissionId,
    Guid? TowerId,
    string Source,
    string MediaType,
    string FileUrl,
    Guid? ParentMediaId,
    double? TimestampSeconds,
    string AiProcessingStatus,
    string ReviewStatus,
    string ValidationStatus,
    DateTime CreatedAt);

/// <summary>Payload tạo lỗi thủ công trên media hoặc frame cắt (BE-REQ-205 FR-005).</summary>
public sealed record CreateManualAnomalyRequest(
    string? TargetAssetType,
    Guid? TowerId,
    Guid? SpanId,
    string? CategoryCode,
    string? Severity,
    string? Description,
    string? BoundingBox = null);

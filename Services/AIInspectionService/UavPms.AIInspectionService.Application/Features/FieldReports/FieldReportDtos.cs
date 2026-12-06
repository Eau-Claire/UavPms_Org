using System;
using System.Collections.Generic;
using System.IO;

namespace UavPms.AIInspectionService.Application.Features.FieldReports;

public record DefectCategoryDto(
    int Id,
    string CategoryCode,
    string CategoryName,
    double SeverityWeight,
    bool IsEmergencyClass,
    bool IsManualOnly,
    string Description);

public record FieldReportMediaItemDto(
    Guid MediaId,
    string FileUrl,
    string MediaType,
    string Source,
    int DisplayOrder);

public class FieldReportDto
{
    public Guid Id { get; set; }
    public string TargetAssetType { get; set; } = string.Empty;
    public Guid? TowerId { get; set; }
    public string? TowerCode { get; set; }
    public Guid? SpanId { get; set; }
    public string? SpanCode { get; set; }
    public Guid? RegionId { get; set; }
    public int CategoryId { get; set; }
    public string CategoryCode { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string Severity { get; set; } = FieldReportRules.SeverityNormal;
    public string Description { get; set; } = string.Empty;
    public double ConfidenceScore { get; set; }
    public Guid? SourceTicketId { get; set; }
    public Guid? ReportedById { get; set; }
    public string? ReportedByName { get; set; }
    public string ValidationStatus { get; set; } = string.Empty;
    public Guid? AnalystId { get; set; }
    public string AnalystNotes { get; set; } = string.Empty;
    public DateTime? ValidatedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<FieldReportMediaItemDto> MediaItems { get; set; } = new();
}

public record PagedFieldReportsDto(
    IReadOnlyList<FieldReportDto> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages);

public sealed record FieldReportUploadedFile(
    string FileName,
    string? ContentType,
    long Length,
    Func<Stream> OpenReadStream);

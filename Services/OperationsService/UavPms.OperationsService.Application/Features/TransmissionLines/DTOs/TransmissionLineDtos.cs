using UavPms.OperationsService.Application.Common.DTOs;
using UavPms.OperationsService.Application.Features.Spans.DTOs;
using UavPms.OperationsService.Application.Features.Towers.DTOs;
using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Application.Features.TransmissionLines.DTOs;

public record TransmissionLineDto(
    Guid Id,
    Guid RegionId,
    string? RegionName,
    string LineCode,
    string Name,
    int VoltageKv,
    string? Description,
    bool IsActive,
    int TowerCount,
    int ActiveSpanCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt)
{
    public static TransmissionLineDto From(TransmissionLine line) => From(line, line.Region?.Name);

    public static TransmissionLineDto From(TransmissionLine line, string? regionName) => new(
        line.Id,
        line.RegionId,
        regionName ?? line.Region?.Name,
        line.LineCode,
        line.Name,
        line.VoltageKv,
        line.Description,
        line.IsActive,
        line.Towers.Count(t => !t.IsDeleted),
        line.Spans.Count(s => !s.IsDeleted && s.IsActive),
        DateTime.SpecifyKind(line.CreatedAt, DateTimeKind.Utc),
        line.UpdatedAt.HasValue ? DateTime.SpecifyKind(line.UpdatedAt.Value, DateTimeKind.Utc) : null);
}

public record TransmissionLineDetailDto(
    Guid Id,
    Guid RegionId,
    string? RegionName,
    string LineCode,
    string Name,
    int VoltageKv,
    string? Description,
    bool IsActive,
    int TowerCount,
    int ActiveSpanCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<TowerDto> Towers,
    IReadOnlyList<SpanDto> Spans)
{
    public static TransmissionLineDetailDto From(TransmissionLine line, bool includeInactiveSpans)
    {
        // Q6: mảng towers[] và spans[] trong GET /lines/{id} luôn sắp SequenceOrder ASC.
        var towers = line.Towers
            .Where(t => !t.IsDeleted)
            .OrderBy(t => t.SequenceOrder)
            .ThenBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .Select(TowerDto.From)
            .ToList();

        var spans = line.Spans
            .Where(s => !s.IsDeleted && (includeInactiveSpans || s.IsActive))
            .OrderBy(s => s.SequenceOrder)
            .ThenBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .Select(SpanDto.From)
            .ToList();

        return new TransmissionLineDetailDto(
            line.Id,
            line.RegionId,
            line.Region?.Name,
            line.LineCode,
            line.Name,
            line.VoltageKv,
            line.Description,
            line.IsActive,
            towers.Count,
            line.Spans.Count(s => !s.IsDeleted && s.IsActive),
            DateTime.SpecifyKind(line.CreatedAt, DateTimeKind.Utc),
            line.UpdatedAt.HasValue ? DateTime.SpecifyKind(line.UpdatedAt.Value, DateTimeKind.Utc) : null,
            towers,
            spans);
    }
}

public record PaginatedTransmissionLinesResponse(
    List<TransmissionLineDto> Items,
    PaginationMetaData Pagination);

public record ReorderLineTowersResponse(
    Guid LineId,
    int UpdatedTowerCount,
    int DeactivatedSpanCount,
    int CreatedSpanCount,
    int UnchangedSpanCount,
    IReadOnlyList<TowerDto> Towers,
    IReadOnlyList<SpanDto> Spans);

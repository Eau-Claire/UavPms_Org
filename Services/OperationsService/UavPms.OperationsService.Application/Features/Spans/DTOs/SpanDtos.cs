using UavPms.OperationsService.Application.Common.DTOs;
using UavPms.OperationsService.Application.Features.Towers.DTOs;
using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Application.Features.Spans.DTOs;

public record SpanGeometryDto(string Type, double[][] Coordinates);

public record SpanDto(
    Guid Id,
    Guid TransmissionLineId,
    string TransmissionLineCode,
    Guid RegionId,
    Guid FromTowerId,
    string FromTowerCode,
    Guid ToTowerId,
    string ToTowerCode,
    string SpanCode,
    int SequenceOrder,
    double FromLatitude,
    double FromLongitude,
    double ToLatitude,
    double ToLongitude,
    SpanGeometryDto Geometry,
    double LengthMeters,
    bool IsActive,
    DateTime CreatedAt,
    DateTime? UpdatedAt)
{
    public static SpanDto From(Span span) =>
        From(
            span,
            span.TransmissionLine?.LineCode,
            span.TransmissionLine?.RegionId,
            span.FromTower?.TowerCode,
            span.ToTower?.TowerCode);

    public static SpanDto From(
        Span span,
        string? transmissionLineCode,
        Guid? regionId,
        string? fromTowerCode,
        string? toTowerCode)
    {
        // Đọc tọa độ từ chính LineString của Span để Span lịch sử giữ nguyên hình học sau khi cột di chuyển (FR-007).
        var coords = span.Geom?.Coordinates;
        var fromLng = coords is { Length: >= 1 } ? coords[0].X : (span.FromTower?.Geom?.Coordinate.X ?? 0.0);
        var fromLat = coords is { Length: >= 1 } ? coords[0].Y : (span.FromTower?.Geom?.Coordinate.Y ?? 0.0);
        var toLng = coords is { Length: >= 2 } ? coords[^1].X : (span.ToTower?.Geom?.Coordinate.X ?? 0.0);
        var toLat = coords is { Length: >= 2 } ? coords[^1].Y : (span.ToTower?.Geom?.Coordinate.Y ?? 0.0);

        return new SpanDto(
            span.Id,
            span.TransmissionLineId,
            transmissionLineCode ?? span.TransmissionLine?.LineCode ?? string.Empty,
            regionId ?? span.TransmissionLine?.RegionId ?? Guid.Empty,
            span.FromTowerId,
            fromTowerCode ?? span.FromTower?.TowerCode ?? string.Empty,
            span.ToTowerId,
            toTowerCode ?? span.ToTower?.TowerCode ?? string.Empty,
            span.SpanCode,
            span.SequenceOrder,
            fromLat,
            fromLng,
            toLat,
            toLng,
            new SpanGeometryDto("LineString", [[fromLng, fromLat], [toLng, toLat]]),
            span.LengthMeters,
            span.IsActive,
            DateTime.SpecifyKind(span.CreatedAt, DateTimeKind.Utc),
            span.UpdatedAt.HasValue ? DateTime.SpecifyKind(span.UpdatedAt.Value, DateTimeKind.Utc) : null);
    }
}

public record PaginatedSpansResponse(
    List<SpanDto> Items,
    PaginationMetaData Pagination);

/// <summary>
/// Trang chi tiết khoảng cột: cùng hình dạng với <see cref="TowerHistoryDto"/> (bất thường, bảo trì, thống kê)
/// để FE dùng lại component lịch sử của cột.
/// Riêng Stats.LastInspectedAt của khoảng cột = lần chụp gần nhất CÓ phát hiện lỗi trên khoảng cột
/// (media không gắn SpanId nên lần bay sạch không được tính; FE nên ghi nhãn "Lần phát hiện lỗi gần nhất").
/// </summary>
public record SpanHistoryDto(
    SpanDto Span,
    IReadOnlyList<TowerAnomalyDto> Anomalies,
    IReadOnlyList<TowerMaintenanceDto> MaintenanceHistory,
    TowerHistoryStatsDto Stats,
    PaginationMetaData AnomaliesPagination,
    PaginationMetaData MaintenancePagination);

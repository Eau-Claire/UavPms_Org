namespace UavPms.AIInspectionService.Application.Features.Anomalies;

/// <param name="Latitude">Vị trí lỗi sau khi gán (null khi cả lỗi lẫn tài sản đều chưa có tọa độ).</param>
public record AnomalyTowerAssignmentDto(
    Guid AnomalyId,
    Guid? TowerId,
    string? TowerCode,
    string ValidationStatus,
    double? Latitude = null,
    double? Longitude = null,
    string TargetAssetType = "Tower",
    Guid? SpanId = null,
    string? SpanCode = null);

public record TowerSuggestionDto(
    Guid TowerId,
    string TowerCode,
    Guid RegionId,
    string? Address,
    double Latitude,
    double Longitude,
    double DistanceMeters,
    bool IsCurrent);

/// <param name="Source">"Anomaly" (anomaly GPS) or "Media" (capture location of its media).</param>
public record TowerSuggestionsDto(
    Guid AnomalyId,
    Guid? CurrentTowerId,
    string Source,
    double Latitude,
    double Longitude,
    double RadiusMeters,
    IReadOnlyList<TowerSuggestionDto> Towers);

namespace UavPms.OperationsService.Application.Features.Assessments.Policies;

/// <summary>
/// Thông số ước tính chuyến bay MF01 (BR-21), đọc từ SystemSettings nhóm Assessment:*; <see cref="Default"/> chỉ dùng
/// khi DB thiếu key.
/// </summary>
public sealed record FlightPlanningSettings(
    double AverageSpeedKmh,
    double ReserveBatteryPercent,
    double InspectionMinutesPerTower,
    int MaxSplitFlights,
    double FallbackTowerSpacingKm)
{
    public static readonly FlightPlanningSettings Default = new(36.0, 20.0, 3.0, 4, 0.35);
}

using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Features.Telemetry.DTOs;
using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Ghi vị trí / pin cuối cùng từ telemetry RAM vào UAV. Chỉ gọi ở các mốc một lần (Drone chuyển Offline, nhiệm vụ hoàn thành),
/// không gọi theo từng gói (spec RAM-only). Gói cũ hơn dữ liệu đã lưu thì bỏ qua.
/// </summary>
internal static class DroneLastKnownState
{
    public static void Apply(Uav uav, DroneTelemetryDto latest)
    {
        if (uav.LastTelemetryAt.HasValue && latest.Timestamp <= uav.LastTelemetryAt.Value)
            return;

        uav.LastTelemetryAt = latest.Timestamp;
        if (latest.Lat.HasValue && latest.Lon.HasValue)
            uav.CurrentLocation = new Point(latest.Lon.Value, latest.Lat.Value) { SRID = 4326 };
        if (latest.BatteryRemainingPct is >= 0 and <= 100)
            uav.BatteryLevel = latest.BatteryRemainingPct.Value;
        uav.UpdatedAt = DateTime.UtcNow;
    }
}

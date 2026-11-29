using UavPms.OperationsService.Application.Features.Telemetry.DTOs;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Telemetry chỉ giữ trên RAM (spec §2, §5 Luồng 3, BR-054): gói mới nhất của mỗi Drone và phần tích lũy flight log của mỗi
/// nhiệm vụ đang bay. Không ghi lịch sử telemetry xuống PostgreSQL; khi nhiệm vụ kết thúc chỉ bản tóm tắt được lưu vào
/// MissionFlightLogs. Khởi động lại service thì mất phần tích lũy của nhiệm vụ đang bay (chấp nhận theo spec RAM-only).
/// Một instance cho mỗi tiến trình (triển khai 1 replica); scale nhiều replica cần chuyển sang Redis như InMemoryDroneLiveStateService.
/// </summary>
public sealed class TelemetryRamStore
{
    /// <summary>Số điểm đường bay tối đa giữ cho một nhiệm vụ (~1 điểm/giây trong 3 giờ) để bộ nhớ không phình vô hạn.</summary>
    public const int MaxTrackPointsPerMission = 10_800;

    public sealed record TrackPoint(double Lat, double Lon, double Alt, DateTime Ts);

    public sealed record MissionFlightSummary(
        DateTime FirstTimestamp,
        DateTime LastTimestamp,
        double? MinBatteryPct,
        double MaxAltitudeM,
        IReadOnlyList<TrackPoint> Track);

    private sealed class MissionFlightAccumulator
    {
        public DateTime First { get; set; }
        public DateTime Last { get; set; }
        public double? MinBattery { get; set; }
        public double MaxAltitude { get; set; }
        public List<TrackPoint> Track { get; } = new();
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, DroneTelemetryDto> _latestByDrone = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, MissionFlightAccumulator> _flights = new();

    /// <summary>
    /// Nhận một gói telemetry. Trả false khi gói trùng hoặc cũ hơn gói đã nhận của Drone đó (MQTT QoS1 gửi lại, đến sai thứ tự);
    /// gói như vậy không được phát lại và không tính vào flight log.
    /// </summary>
    public bool TryRecord(DroneTelemetryDto telemetry)
    {
        lock (_gate)
        {
            _latestByDrone.TryGetValue(telemetry.DroneId, out var previous);
            if (previous != null && telemetry.Timestamp <= previous.Timestamp)
                return false;

            // Gói mất GPS vẫn là gói mới nhất, nhưng giữ vị trí biết gần nhất để bản đồ không nhảy về trống.
            var latest = telemetry.Lat.HasValue && telemetry.Lon.HasValue
                ? telemetry
                : telemetry with { Lat = previous?.Lat, Lon = previous?.Lon };
            _latestByDrone[telemetry.DroneId] = latest;

            if (telemetry.MissionId is Guid missionId)
                Accumulate(missionId, telemetry);
            return true;
        }
    }

    public DroneTelemetryDto? Latest(string droneCode)
    {
        lock (_gate)
        {
            return _latestByDrone.TryGetValue(droneCode.Trim(), out var latest) ? latest : null;
        }
    }

    /// <summary>Lấy và xóa phần tích lũy của nhiệm vụ (gọi khi nhiệm vụ hoàn thành); null khi không nhận gói nào.</summary>
    public MissionFlightSummary? TakeMissionSummary(Guid missionId)
    {
        lock (_gate)
        {
            if (!_flights.Remove(missionId, out var flight))
                return null;
            return new MissionFlightSummary(flight.First, flight.Last, flight.MinBattery, flight.MaxAltitude, flight.Track.ToList());
        }
    }

    private void Accumulate(Guid missionId, DroneTelemetryDto telemetry)
    {
        if (!_flights.TryGetValue(missionId, out var flight))
        {
            flight = new MissionFlightAccumulator { First = telemetry.Timestamp };
            _flights[missionId] = flight;
        }

        flight.Last = telemetry.Timestamp;
        if (telemetry.BatteryRemainingPct.HasValue)
            flight.MinBattery = Math.Min(flight.MinBattery ?? double.MaxValue, telemetry.BatteryRemainingPct.Value);

        var altitude = telemetry.AltRelativeM ?? telemetry.AltMslM;
        if (altitude is >= 0)
            flight.MaxAltitude = Math.Max(flight.MaxAltitude, altitude.Value);

        if (telemetry.Lat.HasValue && telemetry.Lon.HasValue && flight.Track.Count < MaxTrackPointsPerMission)
            flight.Track.Add(new TrackPoint(telemetry.Lat.Value, telemetry.Lon.Value, altitude ?? 0, telemetry.Timestamp));
    }
}

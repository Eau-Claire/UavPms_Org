using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.Options;
using UavPms.OperationsService.Application.Features.Telemetry.DTOs;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Messaging;
using UavPms.OperationsService.Infrastructure.Persistence;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Telemetry MF03 chỉ trung chuyển trên RAM (spec §2, BR-054): nhận gói MQTT, kiểm tra, giữ gói mới nhất + tích lũy flight log
/// trong <see cref="TelemetryRamStore"/> rồi phát SignalR. Không INSERT/UPDATE bảng nào theo từng gói; vị trí / pin cuối của UAV
/// chỉ được lưu một lần khi Drone chuyển Offline.
/// </summary>
public sealed class DroneTelemetryService : IDroneTelemetryService
{
    private readonly ApplicationDbContext _db;
    private readonly ICurrentUserServices _currentUser;
    private readonly InMemoryDroneLiveStateService _liveState;
    private readonly TelemetryRamStore _telemetryStore;
    private readonly ITelemetryRealtimeNotifier? _notifier;
    private readonly MqttOptions _options;
    private readonly ILogger<DroneTelemetryService> _logger;

    public DroneTelemetryService(
        ApplicationDbContext db,
        ICurrentUserServices currentUser,
        InMemoryDroneLiveStateService liveState,
        TelemetryRamStore telemetryStore,
        IOptions<MqttOptions> options,
        ILogger<DroneTelemetryService> logger,
        ITelemetryRealtimeNotifier? notifier = null)
    {
        _db = db;
        _currentUser = currentUser;
        _liveState = liveState;
        _telemetryStore = telemetryStore;
        _options = options.Value;
        _logger = logger;
        _notifier = notifier;
    }

    public async Task<DroneTelemetryDto?> IngestAsync(string topic, string rawJsonPayload, CancellationToken ct = default)
    {
        if (!MqttDroneMessageParser.TryParseAndValidateTelemetry(
                topic,
                rawJsonPayload,
                out var payload,
                out var sourceTimestampUtc,
                out var validationError) || payload == null)
        {
            _logger.LogWarning("Dropped invalid MQTT telemetry message on topic {Topic}: {Reason}", topic, validationError);
            return null;
        }

        var droneCode = payload.DroneId!;
        var uav = await _db.Uavs.AsNoTracking()
            .Where(u => u.UavCode == droneCode && !u.IsDeleted)
            .Select(u => new { u.Id, u.UavCode })
            .FirstOrDefaultAsync(ct);
        if (uav == null)
        {
            _logger.LogWarning("Dropped MQTT telemetry message for unknown drone '{DroneCode}' on topic {Topic}.", droneCode, topic);
            return null;
        }

        // TR-04: gói thuộc nhiệm vụ InProgress đang dùng Drone này; không có thì MissionId = null.
        var activeMissionId = await _db.Missions
            .AsNoTracking()
            .Where(m => m.UavId == uav.Id && m.Status == MissionStatus.InProgress && !m.IsDeleted)
            .OrderByDescending(m => m.StartedAt ?? m.CreatedAt)
            .Select(m => (Guid?)m.Id)
            .FirstOrDefaultAsync(ct);

        var receivedAtUtc = DateTime.UtcNow;
        var telemetry = ToDto(payload, uav.Id, uav.UavCode, activeMissionId, sourceTimestampUtc, receivedAtUtc);

        // TR-05: gói trùng (QoS1 gửi lại) hoặc cũ hơn gói đã nhận thì bỏ, không phát lại.
        if (!_telemetryStore.TryRecord(telemetry))
        {
            _logger.LogDebug("Ignored duplicate or stale telemetry for drone '{DroneCode}' at {SourceTimestamp:O}.", droneCode, sourceTimestampUtc);
            return null;
        }

        var transitionedToOnline = _liveState.MarkMessageReceived(droneCode, uav.Id, activeMissionId, receivedAtUtc);
        await _liveState.UpdateTelemetryAsync(
            new DroneLiveTelemetry(
                uav.Id,
                uav.UavCode,
                sourceTimestampUtc,
                payload.Lat ?? double.NaN,
                payload.Lon ?? double.NaN,
                payload.AltRelativeM ?? payload.AltMslM,
                payload.BatteryRemainingPct,
                payload.GroundSpeedMs,
                payload.HeadingDeg ?? payload.YawDeg),
            TimeSpan.FromSeconds(_options.LiveStateTtlSeconds),
            ct);

        if (_notifier != null)
        {
            if (transitionedToOnline)
            {
                await _notifier.NotifyDroneOnlineAsync(
                    new DroneConnectionEventDto(uav.UavCode, uav.Id, activeMissionId, true, receivedAtUtc),
                    ct);
            }

            await _notifier.NotifyTelemetryUpdatedAsync(telemetry, ct);
        }

        return telemetry;
    }

    public async Task<DroneTelemetryDto> GetLatestByDroneCodeAsync(string droneCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(droneCode))
            throw new BusinessRuleException("DRONE_CODE_REQUIRED", "Drone code is required.");

        var normalizedCode = droneCode.Trim();
        var uavId = await _db.Uavs.AsNoTracking()
            .Where(u => u.UavCode == normalizedCode && !u.IsDeleted)
            .Select(u => (Guid?)u.Id)
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Drone", normalizedCode);

        await EnsureCanAccessDroneTelemetryAsync(uavId, ct);

        var latest = _telemetryStore.Latest(normalizedCode)
            ?? throw new NotFoundException("DroneTelemetry", normalizedCode);

        var live = await _liveState.GetAsync(normalizedCode, ct);
        var isOnline = live != null
            && live.Online
            && (DateTime.UtcNow - live.LastSeenAt) <= TimeSpan.FromSeconds(_options.OfflineTimeoutSeconds);
        return latest with { IsOnline = isOnline };
    }

    public async Task<int> CheckOfflineDronesAsync(CancellationToken ct = default)
    {
        var timeout = TimeSpan.FromSeconds(Math.Max(1, _options.OfflineTimeoutSeconds));
        var nowUtc = DateTime.UtcNow;
        var timedOut = _liveState.SweepTimedOutDrones(timeout, nowUtc);
        if (timedOut.Count == 0)
            return 0;

        foreach (var (droneCode, uavId, missionId, _) in timedOut)
        {
            _logger.LogInformation(
                "Drone '{DroneCode}' marked Offline after exceeding {TimeoutSeconds}s telemetry timeout.",
                droneCode, _options.OfflineTimeoutSeconds);

            await PersistLastKnownStateAsync(uavId, droneCode, ct);
            if (_notifier != null)
            {
                await _notifier.NotifyDroneOfflineAsync(new DroneConnectionEventDto(droneCode, uavId, missionId, false, nowUtc), ct);
            }
        }

        await _db.SaveChangesAsync(ct);
        return timedOut.Count;
    }

    /// <summary>
    /// Dọn lịch sử telemetry cũ còn sót trong bảng DroneTelemetry từ trước khi chuyển RAM-only. Không còn gói mới nào được ghi,
    /// nên job này chỉ chạy cho đến khi bảng rỗng.
    /// </summary>
    public async Task<int> PurgeExpiredTelemetryAsync(CancellationToken ct = default)
    {
        var retentionDays = Math.Max(1, _options.RetentionDays);
        var thresholdUtc = DateTime.UtcNow.AddDays(-retentionDays);

        var expired = await _db.DroneTelemetry
            .IgnoreQueryFilters()
            .Where(t => t.SourceTimestamp < thresholdUtc)
            .ToListAsync(ct);

        if (expired.Count == 0)
            return 0;

        _db.DroneTelemetry.RemoveRange(expired);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Purged {Count} legacy telemetry rows older than {RetentionDays} days (before {Threshold:O}).",
            expired.Count, retentionDays, thresholdUtc);

        return expired.Count;
    }

    /// <summary>Lưu vị trí / pin cuối cùng của UAV một lần khi Drone chuyển Offline (không cập nhật theo từng gói).</summary>
    private async Task PersistLastKnownStateAsync(Guid uavId, string droneCode, CancellationToken ct)
    {
        var latest = _telemetryStore.Latest(droneCode);
        if (latest == null)
            return;

        var uav = await _db.Uavs.FirstOrDefaultAsync(u => u.Id == uavId && !u.IsDeleted, ct);
        if (uav != null)
            DroneLastKnownState.Apply(uav, latest);
    }

    private async Task EnsureCanAccessDroneTelemetryAsync(Guid uavId, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId == Guid.Empty)
            throw new ForbiddenException("AUTHENTICATION_REQUIRED");

        // FR-009: luật telemetry riêng (TelemetryScope), không dùng quyền xem danh mục Drone.
        var canSeeDrone = await TelemetryScope.Drones(_db, _currentUser.UserId, _currentUser.Roles).AnyAsync(u => u.Id == uavId, ct);
        if (!canSeeDrone)
            throw new ForbiddenException("DRONE_TELEMETRY_ACCESS_DENIED");
    }

    private static DroneTelemetryDto ToDto(
        MqttDroneTelemetryPayload p, Guid uavId, string droneCode, Guid? missionId, DateTime sourceTimestampUtc, DateTime receivedAtUtc) => new()
    {
        Id = Guid.NewGuid(),
        UavId = uavId,
        DroneId = droneCode,
        MissionId = missionId,
        Timestamp = sourceTimestampUtc,
        ReceivedAt = receivedAtUtc,
        FlightMode = p.FlightMode,
        Armed = p.Armed,
        Lat = p.Lat,
        Lon = p.Lon,
        AltRelativeM = p.AltRelativeM,
        AltMslM = p.AltMslM,
        Satellites = p.Satellites,
        GpsFixType = p.GpsFixType,
        Hdop = p.Hdop,
        RollDeg = p.RollDeg,
        PitchDeg = p.PitchDeg,
        YawDeg = p.YawDeg,
        GroundSpeedMs = p.GroundSpeedMs,
        AirSpeedMs = p.AirSpeedMs,
        ClimbRateMs = p.ClimbRateMs,
        HeadingDeg = p.HeadingDeg,
        ThrottlePct = p.ThrottlePct,
        BatteryVoltageV = p.BatteryVoltageV,
        BatteryCurrentA = p.BatteryCurrentA,
        BatteryRemainingPct = p.BatteryRemainingPct,
        IsOnline = true
    };
}

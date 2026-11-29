using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;

namespace UavPms.OperationsService.API.Hubs;

/// <summary>
/// Các group telemetry mà mỗi kết nối đang tham gia, kèm user/role của kết nối, để kiểm tra lại quyền sau khi join
/// (FR-009: kết nối đang mở phải mất quyền khi vùng / assignment / tài khoản bị thu hồi).
/// </summary>
public sealed class TelemetrySubscriptionRegistry
{
    public sealed record Subscription(Guid UserId, IReadOnlyCollection<string> Roles)
    {
        public ConcurrentDictionary<Guid, byte> Missions { get; } = new();
        public ConcurrentDictionary<string, byte> Drones { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly ConcurrentDictionary<string, Subscription> _connections = new();

    public void AddMission(string connectionId, Guid userId, IReadOnlyCollection<string> roles, Guid missionId) =>
        _connections.GetOrAdd(connectionId, _ => new Subscription(userId, roles)).Missions[missionId] = 0;

    public void AddDrone(string connectionId, Guid userId, IReadOnlyCollection<string> roles, string droneCode) =>
        _connections.GetOrAdd(connectionId, _ => new Subscription(userId, roles)).Drones[droneCode.Trim()] = 0;

    public void RemoveMission(string connectionId, Guid missionId)
    {
        if (_connections.TryGetValue(connectionId, out var subscription))
            subscription.Missions.TryRemove(missionId, out _);
    }

    public void RemoveDrone(string connectionId, string droneCode)
    {
        if (_connections.TryGetValue(connectionId, out var subscription))
            subscription.Drones.TryRemove(droneCode.Trim(), out _);
    }

    public void RemoveConnection(string connectionId) => _connections.TryRemove(connectionId, out _);

    public IReadOnlyList<KeyValuePair<string, Subscription>> Snapshot() => _connections.ToList();
}

/// <summary>
/// Định kỳ kiểm tra lại quyền telemetry của các kết nối đang mở bằng cùng luật với REST (<see cref="TelemetryScope"/>)
/// và gỡ kết nối khỏi group đã mất quyền. Tài khoản không còn Active thì gỡ khỏi mọi group.
/// </summary>
public sealed class TelemetryAccessRevalidator : BackgroundService
{
    // Thu hồi quyền có hiệu lực với kết nối đang mở trong tối đa một chu kỳ; REST có hiệu lực ngay request kế tiếp.
    private static readonly TimeSpan RevalidateInterval = TimeSpan.FromSeconds(30);

    private readonly TelemetrySubscriptionRegistry _registry;
    private readonly IHubContext<TelemetryHub> _hub;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TelemetryAccessRevalidator> _logger;

    public TelemetryAccessRevalidator(
        TelemetrySubscriptionRegistry registry,
        IHubContext<TelemetryHub> hub,
        IServiceScopeFactory scopeFactory,
        ILogger<TelemetryAccessRevalidator> logger)
    {
        _registry = registry;
        _hub = hub;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(RevalidateInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RevalidateOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Telemetry access revalidation failed; retrying next cycle.");
            }
        }
    }

    public async Task RevalidateOnceAsync(CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        foreach (var (connectionId, subscription) in _registry.Snapshot())
        {
            var isActiveUser = await db.Users.AnyAsync(u => u.Id == subscription.UserId && (u.Status == "Active" || u.Status == "Enabled"), ct);
            var missionIds = subscription.Missions.Keys.ToList();
            var droneCodes = subscription.Drones.Keys.ToList();

            var allowedMissions = isActiveUser
                ? await TelemetryScope.Missions(db, subscription.UserId, subscription.Roles).Where(m => missionIds.Contains(m.Id)).Select(m => m.Id).ToListAsync(ct)
                : new List<Guid>();
            var allowedDrones = isActiveUser
                ? await TelemetryScope.Drones(db, subscription.UserId, subscription.Roles).Where(u => droneCodes.Contains(u.UavCode)).Select(u => u.UavCode).ToListAsync(ct)
                : new List<string>();

            foreach (var missionId in missionIds.Except(allowedMissions))
            {
                await _hub.Groups.RemoveFromGroupAsync(connectionId, TelemetryHub.MissionGroupName(missionId), ct);
                _registry.RemoveMission(connectionId, missionId);
                _logger.LogInformation("Telemetry mission access revoked. UserId={UserId}, MissionId={MissionId}", subscription.UserId, missionId);
            }

            foreach (var droneCode in droneCodes.Except(allowedDrones, StringComparer.OrdinalIgnoreCase))
            {
                await _hub.Groups.RemoveFromGroupAsync(connectionId, TelemetryHub.DroneGroupName(droneCode), ct);
                _registry.RemoveDrone(connectionId, droneCode);
                _logger.LogInformation("Telemetry drone access revoked. UserId={UserId}, DroneCode={DroneCode}", subscription.UserId, droneCode);
            }
        }
    }
}

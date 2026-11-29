using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Danh mục Drone người gọi được xem (BD-02/BD-07): SystemAdmin mọi Drone; role khác chỉ Drone thuộc vùng được gán
/// trực tiếp. Chỉ là quyền đọc danh mục, KHÔNG cấp quyền xem telemetry (xem <see cref="TelemetryScope"/>).
/// </summary>
public static class DroneScope
{
    public static IQueryable<Uav> Visible(ApplicationDbContext db, ICurrentUserServices? current)
    {
        if (current == null || !current.IsAuthenticated)
            return db.Uavs.Where(_ => false);
        return Visible(db, current.UserId, current.Roles);
    }

    /// <summary>Bản nhận userId/roles trực tiếp cho nơi không có <see cref="ICurrentUserServices"/> (SignalR hub).</summary>
    public static IQueryable<Uav> Visible(ApplicationDbContext db, Guid userId, IReadOnlyCollection<string> roles)
    {
        var drones = db.Uavs.Where(u => !u.IsDeleted);
        if (userId == Guid.Empty)
            return drones.Where(_ => false);
        if (RegionScope.HasRole(roles, UserRoles.SystemAdmin))
            return drones;

        var regionIds = RegionScope.RegionIds(db, userId);
        return drones.Where(u => u.AssignedRegionId != null && regionIds.Contains(u.AssignedRegionId.Value));
    }
}

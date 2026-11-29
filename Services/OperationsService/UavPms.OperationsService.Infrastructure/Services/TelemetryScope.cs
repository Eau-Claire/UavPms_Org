using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Quyền xem telemetry (BE-REQ-005 FR-009 / BD-12), dùng chung cho REST, TelemetryHub và kiểm tra lại kết nối đang mở:
/// <list type="bullet">
/// <item>SystemAdmin: mọi nhiệm vụ / Drone.</item>
/// <item>Manager: nhiệm vụ / Drone thuộc vùng được gán trực tiếp.</item>
/// <item>Inspector: nhiệm vụ thuộc vùng được gán VÀ mình đang được giao vai trò INSPECTOR; Drone của nhiệm vụ đó khi chưa kết thúc.</item>
/// <item>Analyst, Technician (không kèm role trên): không xem. Thấy Drone trong danh mục không cấp quyền telemetry.</item>
/// </list>
/// </summary>
public static class TelemetryScope
{
    public static IQueryable<Mission> Missions(ApplicationDbContext db, Guid userId, IReadOnlyCollection<string> roles)
    {
        if (userId == Guid.Empty)
            return db.Missions.Where(_ => false);
        if (RegionScope.HasRole(roles, UserRoles.SystemAdmin))
            return db.Missions;

        var isManager = RegionScope.HasRole(roles, UserRoles.Manager);
        var isInspector = RegionScope.HasRole(roles, UserRoles.Inspector);
        var regionIds = RegionScope.RegionIds(db, userId);
        return db.Missions.Where(m => m.RegionId != null && regionIds.Contains(m.RegionId.Value) &&
            (isManager || (isInspector && m.Assignments.Any(a => a.UserId == userId && a.Status == MissionAssignmentStatus.Active &&
                                                                 a.AssignmentRole.ToUpper() == MissionAssignment.InspectorRole))));
    }

    public static IQueryable<Uav> Drones(ApplicationDbContext db, Guid userId, IReadOnlyCollection<string> roles)
    {
        var drones = db.Uavs.Where(u => !u.IsDeleted);
        if (userId == Guid.Empty)
            return drones.Where(_ => false);
        if (RegionScope.HasRole(roles, UserRoles.SystemAdmin))
            return drones;

        var isManager = RegionScope.HasRole(roles, UserRoles.Manager);
        var regionIds = RegionScope.RegionIds(db, userId);
        // Inspector chỉ theo dõi Drone của nhiệm vụ mình đang bay (chưa Completed/Cancelled).
        var inspectorDroneIds = Missions(db, userId, roles)
            .Where(m => m.UavId != null && m.Status != MissionStatus.Completed && m.Status != MissionStatus.Cancelled)
            .Select(m => m.UavId!.Value);
        return drones.Where(u =>
            (isManager && u.AssignedRegionId != null && regionIds.Contains(u.AssignedRegionId.Value)) ||
            inspectorDroneIds.Contains(u.Id));
    }
}

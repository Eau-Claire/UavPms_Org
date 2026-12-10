using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Một nhiệm vụ vận hành được đọc theo vùng hoặc phân công. Khi ghi, nhánh thực thi cần cả hai.
/// </summary>
public static class MissionScope
{
    private const string StandaloneCodePrefix = MissionCodes.StandalonePrefix;

    public static IQueryable<Mission> Visible(ApplicationDbContext db, ICurrentUserServices? current)
    {
        if (current == null || !current.IsAuthenticated)
            return db.Missions.Where(_ => false);
        return Visible(db, current.UserId, current.Roles ?? Array.Empty<string>());
    }

    public static IQueryable<Mission> Visible(ApplicationDbContext db, Guid userId, IReadOnlyCollection<string> roles) =>
        Apply(db, userId, roles, forWrite: false);

    internal static IQueryable<Mission> ForWrite(ApplicationDbContext db, ICurrentUserServices current) =>
        Apply(db, current.UserId, current.Roles ?? Array.Empty<string>(), forWrite: true);

    private static IQueryable<Mission> Apply(ApplicationDbContext db, Guid userId, IReadOnlyCollection<string> roles, bool forWrite)
    {
        if (userId == Guid.Empty)
            return db.Missions.Where(_ => false);
        if (RegionScope.HasRole(roles, UserRoles.SystemAdmin))
            return db.Missions;

        var isManager = RegionScope.HasRole(roles, UserRoles.Manager);
        var isAnalyst = RegionScope.HasRole(roles, UserRoles.Analyst);
        var isFieldMember = roles.Any(MissionAssignment.IsFieldRole);
        var assignedIds = AssignedMissionIds(db, userId, roles);
        var regionIds = RegionScope.RegionIds(db, userId);
        return db.Missions.Where(m =>
            (!forWrite && m.MissionCode.StartsWith(StandaloneCodePrefix) && isAnalyst && m.ManagerId == userId) ||
            (!m.MissionCode.StartsWith(StandaloneCodePrefix) && m.RegionId != null &&
                ((isManager && regionIds.Contains(m.RegionId.Value)) ||
                 (isFieldMember && m.Status != MissionStatus.Draft &&
                    ((!forWrite && regionIds.Contains(m.RegionId.Value)) ||
                     (assignedIds.Contains(m.Id) && (!forWrite || regionIds.Contains(m.RegionId.Value))))))));
    }

    internal static IQueryable<Guid> AssignedMissionIds(
        ApplicationDbContext db, Guid userId, IReadOnlyCollection<string> roles)
    {
        var fieldRoles = roles.Where(MissionAssignment.IsFieldRole)
            .Select(role => role.ToUpperInvariant()).ToArray();
        return db.MissionAssignments
            .Where(a => a.UserId == userId && a.Status == MissionAssignmentStatus.Active &&
                fieldRoles.Contains(a.AssignmentRole.ToUpper()))
            .Select(a => a.MissionId);
    }

    /// <summary>Nhiệm vụ vận hành được xem: bỏ nhiệm vụ standalone (spec §4B: không tính vào Dashboard / Reports).</summary>
    public static IQueryable<Mission> Operational(ApplicationDbContext db, ICurrentUserServices? current) =>
        Visible(db, current).Where(m => !m.MissionCode.StartsWith(StandaloneCodePrefix));

    public static IQueryable<Guid> VisibleIds(ApplicationDbContext db, ICurrentUserServices? current) =>
        Visible(db, current).Select(m => m.Id);
}

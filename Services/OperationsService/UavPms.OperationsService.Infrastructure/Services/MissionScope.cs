using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Nguồn duy nhất cho luật "nhiệm vụ nào người gọi được xem" (BE-REQ-005 FR-001, cùng luật với MissionAccessPolicy bên AI).
/// Tách theo role, nhiều role thì hợp quyền:
/// <list type="bullet">
/// <item>SystemAdmin: mọi nhiệm vụ.</item>
/// <item>Manager: nhiệm vụ thuộc vùng được gán trực tiếp, bất kể ai tạo. Người tạo đã mất vùng không còn thấy.</item>
/// <item>Inspector, Analyst, Technician: cần CẢ vùng của nhiệm vụ VÀ assignment Active có vai trò khớp role tài khoản;
/// nhiệm vụ Draft chưa gửi xác nhận nên thành viên chưa thấy.</item>
/// <item>Nhiệm vụ không có vùng: chỉ SystemAdmin.</item>
/// <item>Nhiệm vụ standalone (mã <see cref="StandaloneCodePrefix"/>): chỉ Analyst đã upload và SystemAdmin.</item>
/// </list>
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

    /// <summary>Bản nhận userId/roles trực tiếp cho nơi không có <see cref="ICurrentUserServices"/> (SignalR hub).</summary>
    public static IQueryable<Mission> Visible(ApplicationDbContext db, Guid userId, IReadOnlyCollection<string> roles)
    {
        if (userId == Guid.Empty)
            return db.Missions.Where(_ => false);
        if (RegionScope.HasRole(roles, UserRoles.SystemAdmin))
            return db.Missions;

        var isManager = RegionScope.HasRole(roles, UserRoles.Manager);
        var isAnalyst = RegionScope.HasRole(roles, UserRoles.Analyst);
        // AssignmentRole lưu dạng INSPECTOR/ANALYST/TECHNICIAN: so với role tài khoản viết hoa để role phải khớp.
        var accountRoles = roles.Select(role => role.ToUpperInvariant()).ToList();
        var regionIds = RegionScope.RegionIds(db, userId);
        return db.Missions.Where(m =>
            (m.MissionCode.StartsWith(StandaloneCodePrefix) && isAnalyst && m.ManagerId == userId) ||
            (!m.MissionCode.StartsWith(StandaloneCodePrefix) && m.RegionId != null && regionIds.Contains(m.RegionId.Value) &&
                (isManager || (m.Status != MissionStatus.Draft &&
                               m.Assignments.Any(a => a.UserId == userId && a.Status == MissionAssignmentStatus.Active &&
                                                    accountRoles.Contains(a.AssignmentRole.ToUpper()))))));
    }

    /// <summary>Nhiệm vụ vận hành được xem: bỏ nhiệm vụ standalone (spec §4B: không tính vào Dashboard / Reports).</summary>
    public static IQueryable<Mission> Operational(ApplicationDbContext db, ICurrentUserServices? current) =>
        Visible(db, current).Where(m => !m.MissionCode.StartsWith(StandaloneCodePrefix));

    public static IQueryable<Guid> VisibleIds(ApplicationDbContext db, ICurrentUserServices? current) =>
        Visible(db, current).Select(m => m.Id);
}

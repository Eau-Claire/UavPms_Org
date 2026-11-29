using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Phạm vi vùng của người gọi (BE-REQ-005 BD-02): CHỈ vùng được gán trực tiếp trong UserGeographicScopes;
/// gán vùng cha không kéo theo vùng con. SystemAdmin không bị giới hạn.
/// </summary>
internal static class RegionScope
{
    public static bool IsSystemAdmin(ICurrentUserServices current) => HasRole(current.Roles, UserRoles.SystemAdmin);

    public static bool HasRole(ICurrentUserServices current, string role) => HasRole(current.Roles, role);

    public static bool HasRole(IReadOnlyCollection<string>? roles, string role) =>
        roles != null && roles.Contains(role, StringComparer.OrdinalIgnoreCase);

    /// <summary>Id các vùng người dùng được truy cập, dạng IQueryable để lọc ngay trong SQL.</summary>
    public static IQueryable<Guid> RegionIds(ApplicationDbContext db, Guid userId) =>
        db.UserGeographicScopes.Where(s => s.UserId == userId).Select(s => s.RegionId);

    /// <summary>Vùng có thuộc phạm vi người gọi không. Vùng null (chưa gắn vùng) chỉ SystemAdmin truy cập được.</summary>
    public static async Task<bool> IsGrantedAsync(ApplicationDbContext db, ICurrentUserServices current, Guid? regionId, CancellationToken ct)
    {
        if (IsSystemAdmin(current))
            return true;
        if (regionId is not Guid id)
            return false;
        return await RegionIds(db, current.UserId).ContainsAsync(id, ct);
    }
}

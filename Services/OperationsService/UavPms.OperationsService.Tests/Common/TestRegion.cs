using System;
using System.Linq;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Infrastructure.Persistence;

namespace UavPms.OperationsService.Tests.Common;

/// <summary>
/// BE-REQ-005 FR-001: nhiệm vụ không có vùng chỉ SystemAdmin thấy, và mọi role khác cần vùng của nhiệm vụ.
/// Fixture cũ dựng nhiệm vụ không vùng; helper này đặt nhiệm vụ vào một vùng và gán vùng đó cho người phụ trách cùng
/// mọi thành viên đã thêm vào nhiệm vụ. Người ngoài nhiệm vụ không được gán, nên các ca "người ngoài bị chặn" giữ nguyên.
/// Gọi sau khi đã Add mission và assignment, trước SaveChangesAsync.
/// </summary>
internal static class TestRegion
{
    public static void PlaceWithMembers(ApplicationDbContext db, Mission mission)
    {
        mission.RegionId ??= Guid.NewGuid();
        var regionId = mission.RegionId.Value;

        var memberIds = db.ChangeTracker.Entries<MissionAssignment>()
            .Select(entry => entry.Entity)
            .Where(assignment => assignment.MissionId == mission.Id)
            .Select(assignment => assignment.UserId)
            .Append(mission.ManagerId)
            .Where(userId => userId != Guid.Empty)
            .Distinct()
            .ToList();

        foreach (var userId in memberIds)
        {
            var alreadyGranted = db.ChangeTracker.Entries<UserGeographicScope>()
                .Any(entry => entry.Entity.UserId == userId && entry.Entity.RegionId == regionId);
            if (!alreadyGranted)
                db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = userId, RegionId = regionId });
        }
    }
}

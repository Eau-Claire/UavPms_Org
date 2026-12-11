using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// Spec Luồng 5 mục 3 trên PostgreSQL thật: phản hồi nhận nhiệm vụ và check-in báo đúng Manager, mỗi mốc một thông báo.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class NotificationRecipientsTests
{
    private readonly PostgresFixture _pg;

    public NotificationRecipientsTests(PostgresFixture pg) => _pg = pg;

    [Fact]
    public async Task AcceptAndCheckIn_NotifyOnlyManager_OncePerMilestone()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);
        var inspector = await w.AddUserAsync();
        var analyst = await w.AddUserAsync(UserRoles.Analyst);
        var mission = await w.CreateAndDispatchMissionAsync(DateTime.UtcNow, DateTime.UtcNow.AddHours(2), inspector, await w.AddDroneAsync(),
            new MissionPersonnelAssignmentRequest(analyst, "ANALYST", true));

        await w.AcceptAllAsync(mission);
        await w.CheckInAtFirstTargetAsync(inspector, mission.Id);

        var managerTypes = await w.Read(db => db.Notifications.AsNoTracking()
            .Where(n => n.ReferenceId == mission.Id && n.UserId == w.ManagerId)
            .Select(n => n.Type).ToListAsync());
        // BR-039: nhiệm vụ có đủ 3 vai trò bắt buộc; mỗi người nhận trước người cuối báo Manager một lần, người cuối báo MISSION_CONFIRMED.
        var requiredMembers = (await w.LoadMissionAsync(mission.Id)).Assignments.Count(a => a.Status == UavPms.OperationsService.Domain.Enums.MissionAssignmentStatus.Active && a.IsRequired);
        managerTypes.Count(t => t == "ASSIGNMENT_ACCEPTED").Should().Be(requiredMembers - 1);
        managerTypes.Should().ContainSingle(t => t == "MISSION_CONFIRMED");
        managerTypes.Should().ContainSingle(t => t == "MISSION_READY");

        // Người thao tác (Inspector, Analyst) không nhận lại thông báo phản hồi / check-in của chính mình.
        var memberTypes = await w.Read(db => db.Notifications.AsNoTracking()
            .Where(n => n.ReferenceId == mission.Id && (n.UserId == inspector || n.UserId == analyst))
            .Select(n => n.Type).ToListAsync());
        memberTypes.Should().NotContain(new[] { "ASSIGNMENT_ACCEPTED", "MISSION_CHECKED_IN", "MISSION_READY" });
    }
}

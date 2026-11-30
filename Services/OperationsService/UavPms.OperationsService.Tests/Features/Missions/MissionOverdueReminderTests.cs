using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Missions;

/// <summary>
/// Human Owner chốt 30/11: nhiệm vụ quên đóng chỉ được cảnh báo, không tự đóng. Quá giờ kết thúc + ngưỡng
/// (mặc định 30 phút) mà nhiệm vụ chưa Completed/Cancelled thì báo Manager tạo nhiệm vụ đúng một lần.
/// </summary>
public class MissionOverdueReminderTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(MissionStatus.InProgress)]
    [InlineData(MissionStatus.Suspended)]
    [InlineData(MissionStatus.Confirmed)]
    [InlineData(MissionStatus.Ready)]
    [InlineData(MissionStatus.PendingAcceptance)]
    public async Task OpenMissionPastEnd_WarnsCreatorManagerOnce(MissionStatus status)
    {
        await using var db = CreateContext();
        var (mission, inspectorId) = Seed(db, status, plannedEnd: Now.AddMinutes(-31));
        await db.SaveChangesAsync();

        await DeadlineReminderJob.SweepAsync(db, Now, CancellationToken.None);
        await DeadlineReminderJob.SweepAsync(db, Now.AddMinutes(5), CancellationToken.None);

        var overdue = await db.Notifications.Where(n => n.Type == NotificationTypes.MissionOverdue).ToListAsync();
        overdue.Should().ContainSingle();
        overdue[0].UserId.Should().Be(mission.ManagerId);
        overdue[0].ReferenceId.Should().Be(mission.Id);
        overdue.Should().NotContain(n => n.UserId == inspectorId);
    }

    [Fact]
    public async Task MissionWithinGracePeriod_IsNotWarned()
    {
        await using var db = CreateContext();
        Seed(db, MissionStatus.InProgress, plannedEnd: Now.AddMinutes(-10));
        await db.SaveChangesAsync();

        await DeadlineReminderJob.SweepAsync(db, Now, CancellationToken.None);

        (await db.Notifications.AnyAsync(n => n.Type == NotificationTypes.MissionOverdue)).Should().BeFalse();
    }

    [Theory]
    [InlineData(MissionStatus.Completed)]
    [InlineData(MissionStatus.Cancelled)]
    public async Task ClosedMission_IsNotWarned(MissionStatus status)
    {
        await using var db = CreateContext();
        Seed(db, status, plannedEnd: Now.AddHours(-5));
        await db.SaveChangesAsync();

        await DeadlineReminderJob.SweepAsync(db, Now, CancellationToken.None);

        (await db.Notifications.AnyAsync(n => n.Type == NotificationTypes.MissionOverdue)).Should().BeFalse();
    }

    [Fact]
    public void MissionOverdue_IsSentByEmailLikeOtherOverdueTypes() =>
        NotificationTypes.SendsEmail(NotificationTypes.MissionOverdue).Should().BeTrue();

    private static ApplicationDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, Mock.Of<ICurrentUserServices>());

    private static (Mission Mission, Guid InspectorId) Seed(ApplicationDbContext db, MissionStatus status, DateTime plannedEnd)
    {
        var managerId = Guid.NewGuid();
        var inspectorId = Guid.NewGuid();
        db.Users.AddRange(new User { Id = managerId, FullName = "Manager", Status = "Active" }, new User { Id = inspectorId, FullName = "Inspector", Status = "Active" });
        var mission = new Mission
        {
            Id = Guid.NewGuid(), MissionCode = "MS-LATE-1", Title = "Late mission", ManagerId = managerId, Status = status,
            PlannedStart = plannedEnd.AddHours(-2), PlannedEnd = plannedEnd,
            // Đã nhắc quá hạn check-in rồi, để test chỉ kiểm mốc quá giờ kết thúc.
            CheckInOverdueNotifiedAt = plannedEnd.AddHours(-1)
        };
        mission.Assignments.Add(new MissionAssignment
        {
            MissionId = mission.Id, UserId = inspectorId, AssignmentRole = MissionAssignment.InspectorRole,
            Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted
        });
        db.Missions.Add(mission);
        return (mission, inspectorId);
    }
}

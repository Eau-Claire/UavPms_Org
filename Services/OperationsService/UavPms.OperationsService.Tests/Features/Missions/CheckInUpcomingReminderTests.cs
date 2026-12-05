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
/// Còn 30 phút (mặc định) tới giờ bắt đầu mà Inspector chưa check-in thì nhắc trong app đúng một lần;
/// nhắc này không gửi email (chỉ quá hạn check-in mới gửi).
/// </summary>
public class CheckInUpcomingReminderTests
{
    private static readonly DateTime Now = new(2026, 12, 5, 3, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ConfirmedMissionStartingSoon_RemindsOnlyInspectorsWithoutCheckIn_Once()
    {
        await using var db = CreateContext();
        var (mission, inspectorId, checkedInInspectorId) = Seed(db, MissionStatus.Confirmed, plannedStart: Now.AddMinutes(20));
        await db.SaveChangesAsync();

        await DeadlineReminderJob.SweepAsync(db, Now, CancellationToken.None);
        await DeadlineReminderJob.SweepAsync(db, Now.AddMinutes(5), CancellationToken.None);

        var reminders = await db.Notifications.Where(n => n.Type == NotificationTypes.MissionCheckInUpcoming).ToListAsync();
        reminders.Should().ContainSingle();
        reminders[0].UserId.Should().Be(inspectorId);
        reminders[0].ReferenceId.Should().Be(mission.Id);
        reminders[0].Body.Should().Contain("20 phút");
        reminders.Should().NotContain(n => n.UserId == checkedInInspectorId || n.UserId == mission.ManagerId);
        (await db.OutboxMessages.CountAsync()).Should().Be(1);
    }

    [Theory]
    [InlineData(31)]   // chưa vào khung nhắc
    [InlineData(-1)]   // đã qua giờ bắt đầu: phần quá hạn lo
    public async Task OutsideTheWindow_IsNotReminded(int minutesUntilStart)
    {
        await using var db = CreateContext();
        Seed(db, MissionStatus.Confirmed, plannedStart: Now.AddMinutes(minutesUntilStart));
        await db.SaveChangesAsync();

        await DeadlineReminderJob.SweepAsync(db, Now, CancellationToken.None);

        (await db.Notifications.AnyAsync(n => n.Type == NotificationTypes.MissionCheckInUpcoming)).Should().BeFalse();
    }

    [Theory]
    [InlineData(MissionStatus.PendingAcceptance)]
    [InlineData(MissionStatus.Ready)]
    [InlineData(MissionStatus.Cancelled)]
    public async Task NotConfirmedMission_IsNotReminded(MissionStatus status)
    {
        await using var db = CreateContext();
        Seed(db, status, plannedStart: Now.AddMinutes(10));
        await db.SaveChangesAsync();

        await DeadlineReminderJob.SweepAsync(db, Now, CancellationToken.None);

        (await db.Notifications.AnyAsync(n => n.Type == NotificationTypes.MissionCheckInUpcoming)).Should().BeFalse();
    }

    [Fact]
    public async Task RescheduledMission_IsRemindedAgainForTheNewStart()
    {
        await using var db = CreateContext();
        var (mission, inspectorId, _) = Seed(db, MissionStatus.Confirmed, plannedStart: Now.AddMinutes(10));
        await db.SaveChangesAsync();
        await DeadlineReminderJob.SweepAsync(db, Now, CancellationToken.None);

        mission.PlannedStart = Now.AddHours(3);
        mission.PlannedEnd = Now.AddHours(5);
        await db.SaveChangesAsync();
        await DeadlineReminderJob.SweepAsync(db, Now.AddHours(3).AddMinutes(-15), CancellationToken.None);

        (await db.Notifications.CountAsync(n => n.Type == NotificationTypes.MissionCheckInUpcoming && n.UserId == inspectorId))
            .Should().Be(2);
    }

    [Fact]
    public void UpcomingReminder_IsInAppOnly_WhileOverdueStillSendsEmail()
    {
        NotificationTypes.SendsEmail(NotificationTypes.MissionCheckInUpcoming).Should().BeFalse();
        NotificationTypes.SendsEmail(NotificationTypes.MissionCheckInOverdue).Should().BeTrue();
    }

    private static ApplicationDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, Mock.Of<ICurrentUserServices>());

    private static (Mission Mission, Guid InspectorId, Guid CheckedInInspectorId) Seed(
        ApplicationDbContext db, MissionStatus status, DateTime plannedStart)
    {
        var managerId = Guid.NewGuid();
        var inspectorId = Guid.NewGuid();
        var checkedInInspectorId = Guid.NewGuid();
        db.Users.AddRange(
            new User { Id = managerId, FullName = "Manager", Status = "Active" },
            new User { Id = inspectorId, FullName = "Inspector", Status = "Active" },
            new User { Id = checkedInInspectorId, FullName = "Inspector 2", Status = "Active" });
        var mission = new Mission
        {
            Id = Guid.NewGuid(), MissionCode = "MS-SOON-1", Title = "Sắp bay", ManagerId = managerId, Status = status,
            PlannedStart = plannedStart, PlannedEnd = plannedStart.AddHours(2)
        };
        foreach (var userId in new[] { inspectorId, checkedInInspectorId })
        {
            mission.Assignments.Add(new MissionAssignment
            {
                MissionId = mission.Id, UserId = userId, AssignmentRole = MissionAssignment.InspectorRole,
                Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted
            });
        }
        mission.CheckIns.Add(new MissionCheckIn { MissionId = mission.Id, UserId = checkedInInspectorId });
        db.Missions.Add(mission);
        return (mission, inspectorId, checkedInInspectorId);
    }
}

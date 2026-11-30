using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.OperationsService.Tests.Common;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Missions;

/// <summary>
/// SRS UC-MF03-04 / Table 18 / BR-048: khi nhiệm vụ đang bay, Inspector được giao (hoặc SystemAdmin) đánh dấu từng cột
/// Inspected hoặc Skipped; bỏ qua cột cần lý do 5–500 ký tự, được ghi audit và báo Manager.
/// </summary>
public class TargetInspectionProgressTests
{
    [Fact]
    public async Task AssignedInspector_MarksTargetInspected_AndGetsProgressCounts()
    {
        var s = await SeedAsync(MissionAssignment.InspectorRole);

        var result = await s.Service.RecordTargetProgressAsync(s.MissionId, s.FirstTowerId, "Inspected", null, CancellationToken.None);

        result.Status.Should().Be("Inspected");
        result.InspectedCount.Should().Be(1);
        result.SkippedCount.Should().Be(0);
        result.TotalTargets.Should().Be(2);
        (await s.Db.MissionTargets.SingleAsync(t => t.TowerId == s.FirstTowerId)).InspectionStatus.Should().Be(MissionTargetInspectionStatus.Inspected);
        (await s.Db.AuditLogs.CountAsync(a => a.ActionType == "TARGET_INSPECTED")).Should().Be(1);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("cây")]
    public async Task SkippingTarget_RequiresReasonOfAtLeastFiveCharacters(string? reason)
    {
        var s = await SeedAsync(MissionAssignment.InspectorRole);

        var act = () => s.Service.RecordTargetProgressAsync(s.MissionId, s.FirstTowerId, "Skipped", reason, CancellationToken.None);

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*SKIP_REASON_REQUIRED*");
        (await s.Db.MissionTargets.SingleAsync(t => t.TowerId == s.FirstTowerId)).InspectionStatus.Should().Be(MissionTargetInspectionStatus.Pending);
    }

    [Fact]
    public async Task SkippingTarget_KeepsReason_AuditsAndNotifiesManager()
    {
        var s = await SeedAsync(MissionAssignment.InspectorRole);

        var result = await s.Service.RecordTargetProgressAsync(s.MissionId, s.FirstTowerId, "Skipped", "  Cây che khuất cột  ", CancellationToken.None);

        result.Status.Should().Be("Skipped");
        result.SkipReason.Should().Be("Cây che khuất cột");
        result.SkippedCount.Should().Be(1);
        var target = await s.Db.MissionTargets.SingleAsync(t => t.TowerId == s.FirstTowerId);
        target.InspectionStatus.Should().Be(MissionTargetInspectionStatus.Skipped);
        target.Notes.Should().Be("Cây che khuất cột");
        (await s.Db.AuditLogs.SingleAsync(a => a.ActionType == "TARGET_SKIPPED")).NewValues.Should().Contain("Cây che khuất cột");
        var notification = await s.Db.Notifications.SingleAsync(n => n.Type == "MISSION_TARGET_SKIPPED");
        notification.UserId.Should().Be(s.ManagerId);
        notification.Body.Should().Contain("Cây che khuất cột");
    }

    [Theory]
    [InlineData(MissionStatus.Ready)]
    [InlineData(MissionStatus.Completed)]
    public async Task OnlyInProgressMission_AcceptsProgress(MissionStatus status)
    {
        var s = await SeedAsync(MissionAssignment.InspectorRole, status);

        var act = () => s.Service.RecordTargetProgressAsync(s.MissionId, s.FirstTowerId, "Inspected", null, CancellationToken.None);

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*INVALID_MISSION_STATE*");
    }

    [Fact]
    public async Task AssignedAnalyst_CannotRecordProgress()
    {
        var s = await SeedAsync(MissionAssignment.AnalystRole);

        var act = () => s.Service.RecordTargetProgressAsync(s.MissionId, s.FirstTowerId, "Inspected", null, CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>().WithMessage("*TARGET_PROGRESS_INSPECTOR_ONLY*");
    }

    [Fact]
    public async Task TowerOutsideMission_IsNotFound()
    {
        var s = await SeedAsync(MissionAssignment.InspectorRole);

        var act = () => s.Service.RecordTargetProgressAsync(s.MissionId, Guid.NewGuid(), "Inspected", null, CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Done")]
    public async Task OnlyInspectedOrSkipped_IsAccepted(string status)
    {
        var s = await SeedAsync(MissionAssignment.InspectorRole);

        var act = () => s.Service.RecordTargetProgressAsync(s.MissionId, s.FirstTowerId, status, null, CancellationToken.None);

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*INVALID_TARGET_STATUS*");
    }

    private sealed record Seeded(ApplicationDbContext Db, MissionLifecycleService Service, Guid MissionId, Guid FirstTowerId, Guid ManagerId);

    private static async Task<Seeded> SeedAsync(string callerAssignmentRole, MissionStatus status = MissionStatus.InProgress)
    {
        var callerId = Guid.NewGuid();
        var accountRole = callerAssignmentRole == MissionAssignment.InspectorRole ? UserRoles.Inspector : UserRoles.Analyst;
        var caller = new Mock<ICurrentUserServices>();
        caller.SetupGet(u => u.UserId).Returns(callerId);
        caller.SetupGet(u => u.IsAuthenticated).Returns(true);
        caller.SetupGet(u => u.Roles).Returns(new[] { accountRole });
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, caller.Object);

        var managerId = Guid.NewGuid();
        db.Users.AddRange(new User { Id = callerId, FullName = "Caller", Status = "Active" }, new User { Id = managerId, FullName = "Manager", Status = "Active" });
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-PROG-1", Title = "Progress", ManagerId = managerId, Status = status };
        mission.Assignments.Add(new MissionAssignment
        {
            MissionId = mission.Id, UserId = callerId, AssignmentRole = callerAssignmentRole,
            Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted
        });
        var firstTowerId = Guid.NewGuid();
        mission.MissionTargets.Add(new MissionTarget { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = firstTowerId, Sequence = 1 });
        mission.MissionTargets.Add(new MissionTarget { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = Guid.NewGuid(), Sequence = 2 });
        db.Missions.Add(mission);
        TestRegion.PlaceWithMembers(db, mission);
        await db.SaveChangesAsync();

        return new Seeded(db, new MissionLifecycleService(db, caller.Object), mission.Id, firstTowerId, managerId);
    }
}

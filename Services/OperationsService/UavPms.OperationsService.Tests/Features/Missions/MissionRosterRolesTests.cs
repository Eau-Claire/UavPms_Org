using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.OperationsService.Tests.Common.Utilities;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Tests.Features.Missions;

/// <summary>
/// SRS BR-039 / MSG-201: tạo nhiệm vụ phải có người bắt buộc (IsRequired) cho đủ 3 vai trò Inspector, Analyst,
/// Technician (mỗi vai trò được nhiều người). Gỡ người trước khi bay không được làm mất hẳn một vai trò.
/// </summary>
public class MissionRosterRolesTests
{
    [Fact]
    public async Task CreatingMission_WithAllThreeRequiredRoles_Succeeds()
    {
        var s = await SeedAsync();

        var mission = await s.Service.CreateMissionFromAssessmentAsync(s.Request(
            P(s.InspectorId, "INSPECTOR"), P(s.AnalystId, "ANALYST"), P(s.TechnicianId, "TECHNICIAN")), CancellationToken.None);

        mission.Assignments.Select(a => a.AssignmentRole).Should().BeEquivalentTo(new[] { "INSPECTOR", "ANALYST", "TECHNICIAN" });
    }

    [Fact]
    public async Task CreatingMission_WithFewerDronesThanMf01Requires_IsRejected()
    {
        var s = await SeedAsync();
        var assessment = await s.Db.PreMissionAssessments.SingleAsync();
        assessment.Findings = """{"maxDronesLimit":2}""";
        await s.Db.SaveChangesAsync();

        var draft = await s.Service.CreateMissionFromAssessmentAsync(s.Request(
            P(s.InspectorId, "INSPECTOR"), P(s.AnalystId, "ANALYST"), P(s.TechnicianId, "TECHNICIAN")), CancellationToken.None);
        var notificationsBefore = await s.Db.Notifications.CountAsync();
        var outboxBefore = await s.Db.OutboxMessages.CountAsync();
        var act = () => s.Service.DispatchDraftMissionAsync(draft.Id, null, CancellationToken.None);

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*DRONE_COUNT_MISMATCH*");
        await AssertFailedDispatchKeepsDraftAsync(s.Db, draft.Id, notificationsBefore, outboxBefore);
    }

    [Fact]
    public async Task CreatingMission_WithFewerRequiredInspectorsThanAssessment_IsRejected()
    {
        var s = await SeedAsync();
        var assessment = await s.Db.PreMissionAssessments.SingleAsync();
        assessment.Findings = """{"inspectorCount":2}""";
        await s.Db.SaveChangesAsync();

        var draft = await s.Service.CreateMissionFromAssessmentAsync(s.Request(
            P(s.InspectorId, "INSPECTOR"), P(s.SecondInspectorId, "INSPECTOR", required: false),
            P(s.AnalystId, "ANALYST"), P(s.TechnicianId, "TECHNICIAN")), CancellationToken.None);
        var notificationsBefore = await s.Db.Notifications.CountAsync();
        var outboxBefore = await s.Db.OutboxMessages.CountAsync();
        var act = () => s.Service.DispatchDraftMissionAsync(draft.Id, null, CancellationToken.None);

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*MISSING_REQUIRED_ROLE*");
        await AssertFailedDispatchKeepsDraftAsync(s.Db, draft.Id, notificationsBefore, outboxBefore);
    }

    [Fact]
    public async Task CreatingMission_WithOnlyInspector_IsRejected()
    {
        var s = await SeedAsync();

        var draft = await s.Service.CreateMissionFromAssessmentAsync(s.Request(P(s.InspectorId, "INSPECTOR")), CancellationToken.None);
        var notificationsBefore = await s.Db.Notifications.CountAsync();
        var outboxBefore = await s.Db.OutboxMessages.CountAsync();
        var act = () => s.Service.DispatchDraftMissionAsync(draft.Id, null, CancellationToken.None);

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*MISSING_REQUIRED_ROLE*");
        await AssertFailedDispatchKeepsDraftAsync(s.Db, draft.Id, notificationsBefore, outboxBefore);
    }

    [Fact]
    public async Task OptionalMember_DoesNotCoverARole()
    {
        var s = await SeedAsync();

        var draft = await s.Service.CreateMissionFromAssessmentAsync(s.Request(
            P(s.InspectorId, "INSPECTOR"), P(s.AnalystId, "ANALYST"), P(s.TechnicianId, "TECHNICIAN", required: false)), CancellationToken.None);
        var act = () => s.Service.DispatchDraftMissionAsync(draft.Id, null, CancellationToken.None);

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*MISSING_REQUIRED_ROLE*");
    }

    [Fact]
    public async Task UnknownAssignmentRole_IsRejected()
    {
        var s = await SeedAsync();

        var act = () => s.Service.CreateMissionFromAssessmentAsync(s.Request(
            P(s.InspectorId, "PILOT"), P(s.AnalystId, "ANALYST"), P(s.TechnicianId, "TECHNICIAN")), CancellationToken.None);

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*INVALID_ASSIGNMENT_ROLE*");
    }

    [Fact]
    public async Task RemovingTheOnlyAnalyst_IsRejected_ButAnExtraInspectorCanBeRemoved()
    {
        var s = await SeedAsync();
        var mission = await s.Service.CreateMissionFromAssessmentAsync(s.Request(
            P(s.InspectorId, "INSPECTOR"), P(s.SecondInspectorId, "INSPECTOR"),
            P(s.AnalystId, "ANALYST"), P(s.TechnicianId, "TECHNICIAN")), CancellationToken.None);
        await s.Service.DispatchDraftMissionAsync(mission.Id, null, CancellationToken.None);
        var lifecycle = new MissionLifecycleService(s.Db, s.Manager);
        var analystAssignment = mission.Assignments.Single(a => a.UserId == s.AnalystId);
        var extraInspector = mission.Assignments.Single(a => a.UserId == s.SecondInspectorId);

        var removeAnalyst = () => lifecycle.RemoveAssignmentAsync(mission.Id, analystAssignment.Id, CancellationToken.None);
        await removeAnalyst.Should().ThrowAsync<BusinessRuleException>().WithMessage("*MISSING_REQUIRED_ROLE*");

        await lifecycle.RemoveAssignmentAsync(mission.Id, extraInspector.Id, CancellationToken.None);
        (await s.Db.MissionAssignments.SingleAsync(a => a.Id == extraInspector.Id)).Status.Should().Be(MissionAssignmentStatus.Revoked);
    }

    private static async Task AssertFailedDispatchKeepsDraftAsync(
        ApplicationDbContext db, Guid draftId, int notificationsBefore, int outboxBefore)
    {
        var saved = await db.Missions.AsNoTracking().SingleAsync();
        saved.Id.Should().Be(draftId);
        saved.Status.Should().Be(MissionStatus.Draft);
        (await db.ResourceBookings.AnyAsync(b => b.Status == ResourceBookingStatus.Active)).Should().BeFalse();
        (await db.Notifications.CountAsync()).Should().Be(notificationsBefore);
        (await db.OutboxMessages.CountAsync()).Should().Be(outboxBefore);
    }

    private static MissionPersonnelAssignmentRequest P(Guid userId, string role, bool required = true) => new(userId, role, required);

    private sealed record Seeded(
        ApplicationDbContext Db, ICurrentUserServices Manager, PreMissionAssessmentService Service, Guid AssessmentId, Guid DroneId,
        Guid InspectorId, Guid SecondInspectorId, Guid AnalystId, Guid TechnicianId)
    {
        public CreateMissionFromAssessmentRequest Request(params MissionPersonnelAssignmentRequest[] personnel) =>
            new(AssessmentId, "Roster mission", null, personnel.ToList(), new List<Guid> { DroneId }, $"IDEMP-{Guid.NewGuid()}");
    }

    private static async Task<Seeded> SeedAsync()
    {
        var managerId = Guid.NewGuid();
        var manager = new Mock<ICurrentUserServices>();
        manager.SetupGet(u => u.UserId).Returns(managerId);
        manager.SetupGet(u => u.IsAuthenticated).Returns(true);
        manager.SetupGet(u => u.Roles).Returns(new[] { UserRoles.Manager });
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, manager.Object);

        var parent = new Region { Id = Guid.NewGuid(), Code = "PRV-ROSTER", Name = "Province Roster", Type = "Province" };
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-ROSTER", Name = "Ward Roster", Type = "Ward", ParentId = parent.Id };
        db.Regions.AddRange(parent, region);
        db.Users.Add(new User { Id = managerId, Status = "Active" });
        db.UserGeographicScopes.Add(new UserGeographicScope { UserId = managerId, RegionId = region.Id });
        var inspectorId = FieldUsers.Add(db, Guid.NewGuid(), region.Id, UserRoles.Inspector).Id;
        var secondInspectorId = FieldUsers.Add(db, Guid.NewGuid(), region.Id, UserRoles.Inspector).Id;
        var analystId = FieldUsers.Add(db, Guid.NewGuid(), region.Id, UserRoles.Analyst).Id;
        var technicianId = FieldUsers.Add(db, Guid.NewGuid(), region.Id, UserRoles.Technician).Id;

        var drone = new Uav { Id = Guid.NewGuid(), UavCode = "DRONE-ROSTER", OperationalStatus = DroneOperationalStatus.Available, TechnicalHealth = TechnicalHealth.Healthy };
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-ROSTER" };
        db.AddRange(drone, tower);

        var start = DateTime.UtcNow.AddDays(1);
        var assessment = new PreMissionAssessment
        {
            ManagerId = managerId, RegionId = region.Id, PlannedStart = start, PlannedEnd = start.AddHours(4),
            Status = PreMissionAssessmentStatus.Ready, ValidUntil = DateTime.UtcNow.AddHours(3)
        };
        assessment.Towers.Add(new PreMissionAssessmentTower { TowerId = tower.Id, Sequence = 1 });
        foreach (var userId in new[] { inspectorId, secondInspectorId, analystId, technicianId })
            assessment.PersonnelCandidates.Add(new PreMissionAssessmentPersonnel { UserId = userId, EligibilityStatus = ResourceEligibilityStatus.Eligible, AvailabilityStatus = ResourceAvailabilityStatus.Available });
        assessment.DroneCandidates.Add(new PreMissionAssessmentDrone { DroneId = drone.Id, OperationalAvailabilityStatus = ResourceAvailabilityStatus.Available, TechnicalEligibilityStatus = ResourceEligibilityStatus.Eligible });
        db.PreMissionAssessments.Add(assessment);
        await db.SaveChangesAsync();

        return new Seeded(db, manager.Object, new PreMissionAssessmentService(db, manager.Object), assessment.Id, drone.Id,
            inspectorId, secondInspectorId, analystId, technicianId);
    }
}

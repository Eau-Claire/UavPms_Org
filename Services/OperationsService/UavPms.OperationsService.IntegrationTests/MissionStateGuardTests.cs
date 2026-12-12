using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Application.Features.Missions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// MF02/MF03 state rules (BR-05 Table 59, BR-30, BR-32, BR-35 – BR-38) on real PostgreSQL: responses, changes and
/// field steps are refused in the wrong state instead of silently moving the mission.
/// </summary>
[Collection(PostgresCollection.Name)]
public class MissionStateGuardTests
{
    private readonly PostgresFixture _pg;

    public MissionStateGuardTests(PostgresFixture pg) => _pg = pg;

    private static DateTime Hour(int hoursFromNow) => DateTime.UtcNow.Date.AddHours(DateTime.UtcNow.Hour + hoursFromNow);

    [Fact]
    public async Task AcceptAndPostpone_AreRefusedOnCancelledPostponedAndStartedMissions()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);

        // Cancelled.
        var i1 = await w.AddUserAsync();
        var cancelled = await w.CreateAndDispatchMissionAsync(Hour(1), Hour(3), i1, await w.AddDroneAsync());
        await w.AsManager(s => s.CancelMissionAsync(cancelled.Id, "No longer needed", default));
        await Expect("INVALID_MISSION_STATE", () => w.AsInspector(i1, s => s.AcceptAssignmentAsync(cancelled.Id, default)));
        await Expect("INVALID_MISSION_STATE", () => w.AsInspector(i1, s => s.PostponeAssignmentAsync(cancelled.Id, "Sick", default)));
        await Expect("INVALID_MISSION_STATE", () => w.AsInspector(i1, s => s.ConfirmMissionAsync(cancelled.Id, null, default)));

        // A required member can postpone a mission still awaiting acceptance.
        var i2 = await w.AddUserAsync();
        var analyst = await w.AddUserAsync(UserRoles.Analyst);
        var postponed = await w.CreateAndDispatchMissionAsync(Hour(1), Hour(3), i2, await w.AddDroneAsync(), new MissionPersonnelAssignmentRequest(analyst, "ANALYST", false));
        await w.As(analyst, UserRoles.Analyst, s => s.PostponeAssignmentAsync(postponed.Id, "Other duty", default));
        var afterOptional = await w.LoadMissionAsync(postponed.Id);
        afterOptional.Status.Should().Be(MissionStatus.PendingAcceptance);
        afterOptional.PostponeReason.Should().BeNull("an optional member only answers for themselves");

        await w.AsInspector(i2, s => s.PostponeAssignmentAsync(postponed.Id, "Equipment missing", default));
        var mission = await w.LoadMissionAsync(postponed.Id);
        mission.Status.Should().Be(MissionStatus.Postponed);
        mission.PostponeReason.Should().Be("Equipment missing");
        await Expect("INVALID_MISSION_STATE", () => w.As(analyst, UserRoles.Analyst, s => s.AcceptAssignmentAsync(postponed.Id, default)));

        // In progress, then completed.
        var i3 = await w.AddUserAsync();
        var running = await w.CreateAndDispatchMissionAsync(Hour(0), Hour(2), i3, await w.AddDroneAsync());
        await w.ReadyAsync(running);
        await w.AsInspector(i3, s => s.StartAsync(running.Id, default));
        await Expect("INVALID_MISSION_STATE", () => w.AsInspector(i3, s => s.PostponeAssignmentAsync(running.Id, "Too late", default)));
        await w.AddCompletedMediaAsync(running.Id);
        await w.AsInspector(i3, s => s.CompleteAsync(running.Id, default));
        await Expect("INVALID_MISSION_STATE", () => w.AsInspector(i3, s => s.PostponeAssignmentAsync(running.Id, "Too late", default)));
        (await w.LoadMissionAsync(running.Id)).Status.Should().Be(MissionStatus.Completed);
    }

    [Fact]
    public async Task Confirm_IsOnlyTheCallersAcceptance_AndMissionPostponeIsAManagerAction()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);
        var inspector = await w.AddUserAsync();
        var analyst = await w.AddUserAsync(UserRoles.Analyst);
        var outsider = await w.AddUserAsync();
        var mission = await w.CreateAndDispatchMissionAsync(Hour(1), Hour(3), inspector, await w.AddDroneAsync(), new MissionPersonnelAssignmentRequest(analyst, "ANALYST", false));

        await w.As(analyst, UserRoles.Analyst, s => s.AcceptAssignmentAsync(mission.Id, default));
        (await w.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.PendingAcceptance, "a non-required member cannot confirm the mission");

        var notMember = () => w.AsInspector(outsider, s => s.ConfirmMissionAsync(mission.Id, null, default));
        // FR-001: người cùng vùng mà không được giao không thấy nhiệm vụ, nên bị chặn trước bước kiểm tra assignment.
        (await notMember.Should().ThrowAsync<ForbiddenException>()).Which.Message.Should().Be("MISSION_ACCESS_DENIED");

        var inspectorPostpone = () => w.AsInspector(inspector, s => s.PostponeMissionAsync(mission.Id, "I want to", default));
        await inspectorPostpone.Should().ThrowAsync<ForbiddenException>();

        await w.AsInspector(inspector, s => s.ConfirmMissionAsync(mission.Id, "Ready", default));
        // BR-039: Analyst ở đây không bắt buộc nên nhiệm vụ còn Analyst/Technician bắt buộc của fixture phải nhận nốt.
        (await w.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.PendingAcceptance);
        await w.AcceptPendingAsync(mission.Id);
        (await w.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.Confirmed);

        await Expect("INVALID_MISSION_STATE", () => w.AsManager(s => s.PostponeMissionAsync(mission.Id, "Line maintenance", default)));
        (await w.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.Confirmed);

        var waitingInspector = await w.AddUserAsync();
        var waitingAnalyst = await w.AddUserAsync(UserRoles.Analyst);
        var waiting = await w.CreateAndDispatchMissionAsync(Hour(1), Hour(3), waitingInspector, await w.AddDroneAsync(),
            new MissionPersonnelAssignmentRequest(waitingAnalyst, "ANALYST", false));
        await w.AsManager(s => s.PostponeMissionAsync(waiting.Id, "Line maintenance", default));
        (await w.LoadMissionAsync(waiting.Id)).Status.Should().Be(MissionStatus.Postponed);
        var notified = await w.Read(db => db.Notifications.Where(n => n.ReferenceId == waiting.Id && n.Type == "MISSION_POSTPONED").Select(n => n.UserId).ToListAsync());
        var members = (await w.LoadMissionAsync(waiting.Id)).Assignments.Where(a => a.Status == MissionAssignmentStatus.Active).Select(a => a.UserId);
        notified.Should().Contain(new[] { waitingInspector, waitingAnalyst }).And.BeEquivalentTo(members, "every member is notified once");
        await Expect("INVALID_MISSION_STATE", () => w.AsManager(s => s.PostponeMissionAsync(waiting.Id, "Again", default)));
    }

    [Fact]
    public async Task ChangesAfterStartAndSuspend_AreRefused()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);
        var inspector = await w.AddUserAsync();
        var spare = await w.AddUserAsync();
        var spareDrone = await w.AddDroneAsync();
        var mission = await w.CreateAndDispatchMissionAsync(Hour(0), Hour(2), inspector, await w.AddDroneAsync());
        await w.ReadyAsync(mission);
        await w.AsInspector(inspector, s => s.StartAsync(mission.Id, default));
        await w.AsManager(s => s.SuspendMissionAsync(mission.Id, "Wind", default));
        var assignmentId = (await w.LoadMissionAsync(mission.Id)).Assignments.Single(a => a.UserId == inspector).Id;

        const string code = "MISSION_IMMUTABLE_AFTER_START";
        await Expect(code, () => w.AsManager(s => s.AssignAsync(mission.Id, new Mf01Assignment(spare, "INSPECTOR"), default)));
        await Expect(code, () => w.AsManager(s => s.RemoveAssignmentAsync(mission.Id, assignmentId, default)));
        await Expect(code, () => w.AsManager(s => s.ReassignAsync(mission.Id, assignmentId, spare, null, "Sick", default)));
        await Expect(code, () => w.AsManager(s => s.AssignDroneAsync(mission.Id, spareDrone, default)));
        await Expect(code, () => w.AsManager(s => s.ConfirmAssetsAsync(mission.Id, "", w.TowerIds, default)));
        await Expect(code, () => w.AsManager(s => s.UpdatePriorityAsync(mission.Id, new UpdateMissionPriorityRequest(MissionPriority.High), default)));

        await w.AsManager(s => s.ResumeMissionAsync(mission.Id, null, default));
        (await w.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.InProgress);
    }

    [Fact]
    public async Task RequiredAcceptanceGatesStart_AndReadyLocksTheRoster()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);
        var inspector = await w.AddUserAsync();
        var extraAnalyst = await w.AddUserAsync(UserRoles.Analyst);
        var optionalTechnician = await w.AddUserAsync(UserRoles.Technician);
        var removedAnalyst = await w.AddUserAsync(UserRoles.Analyst);
        var mission = await w.CreateAndDispatchMissionAsync(Hour(0), Hour(2), inspector, await w.AddDroneAsync());

        await w.AsManager(s => s.AssignAsync(mission.Id, new Mf01Assignment(optionalTechnician, "TECHNICIAN", IsRequired: false), default));
        await w.AsManager(s => s.AssignAsync(mission.Id, new Mf01Assignment(extraAnalyst, "ANALYST"), default));
        var removedSeat = await w.AsManager(s => s.AssignAsync(mission.Id, new Mf01Assignment(removedAnalyst, "ANALYST"), default));
        await w.AcceptAllAsync(mission);
        (await w.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.PendingAcceptance);
        await Expect("INVALID_MISSION_STATE", () => w.AsInspector(inspector, s => s.StartAsync(mission.Id, default)));
        await Expect("INVALID_MISSION_STATE", () => w.AsManager(s => s.SuspendMissionAsync(mission.Id, "Paperwork", default)));

        var last = (await w.LoadMissionAsync(mission.Id)).Assignments.Single(a => a.UserId == inspector && a.Status == MissionAssignmentStatus.Active);
        await Expect("MISSING_REQUIRED_ROLE", () => w.AsManager(s => s.RemoveAssignmentAsync(mission.Id, last.Id, default)));
        await w.AsManager(s => s.RemoveAssignmentAsync(mission.Id, removedSeat.Id, default));
        (await w.BookingsAsync(mission.Id)).Single(b => b.UserId == removedAnalyst).Status.Should().Be(ResourceBookingStatus.Cancelled);

        await w.As(extraAnalyst, UserRoles.Analyst, s => s.AcceptAssignmentAsync(mission.Id, default));
        (await w.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.Confirmed, "an optional member does not block acceptance");
        await w.CheckInAtFirstTargetAsync(inspector, mission.Id);
        (await w.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.Ready, "only the Inspector checks in; an office Analyst only accepts");

        await Expect("INVALID_MISSION_STATE", () => w.AsManager(s => s.AssignAsync(mission.Id, new Mf01Assignment(removedAnalyst, "ANALYST"), default)));
        await Expect("INVALID_MISSION_STATE", () => w.AsManager(s => s.RemoveAssignmentAsync(mission.Id, last.Id, default)));
        await Expect("INVALID_MISSION_STATE", () => w.AsManager(s => s.SuspendMissionAsync(mission.Id, "Paperwork", default)));
        (await w.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.Ready);
    }

    [Fact]
    public async Task Reassign_ChecksTheTargetAndTheNewUser_AndHandsTheSeatOver()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);
        var inspector = await w.AddUserAsync();
        var analyst = await w.AddUserAsync(UserRoles.Analyst);
        var replacement = await w.AddUserAsync();
        var manager2 = await w.AddUserAsync(UserRoles.Manager);
        var outOfScope = await w.AddUserAsync(inScope: false);
        var busy = await w.AddUserAsync();
        var mission = await w.CreateAndDispatchMissionAsync(Hour(0), Hour(2), inspector, await w.AddDroneAsync(), new MissionPersonnelAssignmentRequest(analyst, "ANALYST", true));
        await w.CreateAndDispatchMissionAsync(Hour(1), Hour(3), busy, await w.AddDroneAsync());
        // Legacy check-in data can already exist while a Mission awaits acceptance.
        await w.Write(db =>
        {
            db.MissionCheckIns.Add(new MissionCheckIn
            {
                MissionId = mission.Id,
                UserId = inspector,
                CheckedInAt = DateTime.UtcNow,
                Status = MissionCheckInStatus.CheckedIn
            });
            return db.SaveChangesAsync();
        });
        var inspectorSeat = (await w.LoadMissionAsync(mission.Id)).Assignments.Single(a => a.UserId == inspector);

        var unknown = () => w.AsManager(s => s.ReassignAsync(mission.Id, Guid.NewGuid(), replacement, null, null, default));
        await unknown.Should().ThrowAsync<NotFoundException>();
        await Expect("ASSIGNEE_ALREADY_ASSIGNED", () => w.AsManager(s => s.ReassignAsync(mission.Id, inspectorSeat.Id, analyst, null, null, default)));
        await Expect("ASSIGNEE_ROLE_NOT_ELIGIBLE", () => w.AsManager(s => s.ReassignAsync(mission.Id, inspectorSeat.Id, manager2, null, null, default)));
        await Expect("ASSIGNEE_OUT_OF_SCOPE", () => w.AsManager(s => s.ReassignAsync(mission.Id, inspectorSeat.Id, outOfScope, null, null, default)));
        await Expect("RESOURCE_BOOKING_CONFLICT", () => w.AsManager(s => s.ReassignAsync(mission.Id, inspectorSeat.Id, busy, null, null, default)));
        // Inspector + Analyst + Technician của fixture (BR-039).
        (await w.LoadMissionAsync(mission.Id)).Assignments.Count(a => a.Status == MissionAssignmentStatus.Active).Should().Be(3, "refused reassignments add nobody");

        var seat = await w.AsManager(s => s.ReassignAsync(mission.Id, inspectorSeat.Id, replacement, null, "Sick", default));
        seat.UserId.Should().Be(replacement);
        seat.ResponseStatus.Should().Be(MissionAssignmentResponse.Pending);

        var after = await w.LoadMissionAsync(mission.Id);
        after.Status.Should().Be(MissionStatus.PendingAcceptance);
        var old = after.Assignments.Single(a => a.Id == inspectorSeat.Id);
        old.Status.Should().Be(MissionAssignmentStatus.Revoked);
        old.ResponseStatus.Should().Be(MissionAssignmentResponse.Replaced);
        after.CheckIns.Single(c => c.UserId == inspector).Status.Should().Be(MissionCheckInStatus.Revoked);
        var bookings = await w.BookingsAsync(mission.Id);
        bookings.Single(b => b.UserId == inspector).Status.Should().Be(ResourceBookingStatus.Released);
        bookings.Single(b => b.UserId == replacement).Status.Should().Be(ResourceBookingStatus.Active);
        var notifications = await w.Read(db => db.Notifications.Where(n => n.ReferenceId == mission.Id).Select(n => new { n.UserId, n.Type }).ToListAsync());
        notifications.Should().ContainEquivalentOf(new { UserId = replacement, Type = "MISSION_ASSIGNED" });
        notifications.Should().ContainEquivalentOf(new { UserId = inspector, Type = "MISSION_ASSIGNMENT_REMOVED" });

        // The replaced inspector can come back later and check in again (one check-in row per member and mission).
        var replacementSeat = after.Assignments.Single(a => a.UserId == replacement && a.Status == MissionAssignmentStatus.Active);
        await w.AsManager(s => s.ReassignAsync(mission.Id, replacementSeat.Id, inspector, null, "Recovered", default));
        await w.AsInspector(inspector, s => s.AcceptAssignmentAsync(mission.Id, default));
        await w.AcceptPendingAsync(mission.Id);
        await w.CheckInAtFirstTargetAsync(inspector, mission.Id);
        (await w.LoadMissionAsync(mission.Id)).CheckIns.Single(c => c.UserId == inspector).Status.Should().Be(MissionCheckInStatus.CheckedIn);
    }

    [Fact]
    public async Task SuspendAndResume_NotifyEachMemberOnce()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);
        var analyst = await w.AddUserAsync(UserRoles.Analyst);
        var drone = await w.AddDroneAsync();
        // BR-039: không còn tạo được nhiệm vụ thiếu Inspector, nên fixture bổ sung đủ 3 vai trò.
        var people = await w.WithAllRolesAsync(new[] { new MissionPersonnelAssignmentRequest(analyst, "ANALYST", true) });
        var assessment = await w.AddAssessmentAsync(Hour(0), Hour(2), people.Select(p => p.UserId), new[] { drone });
        var mission = await w.CreateAndDispatchMissionAsync(MissionWorld.Request(assessment, people, new[] { drone }));
        await w.ReadyAsync(mission);
        var inspector = mission.Assignments.Single(a => a.HasRole(MissionAssignment.InspectorRole)).UserId;
        await w.AsInspector(inspector, s => s.StartAsync(mission.Id, default));
        var started = await w.LoadMissionAsync(mission.Id);

        await w.AsManager(s => s.SuspendMissionAsync(mission.Id, "Check", default));
        await w.AsManager(s => s.ResumeMissionAsync(mission.Id, null, default));

        var resumed = await w.LoadMissionAsync(mission.Id);
        resumed.Status.Should().Be(MissionStatus.InProgress);
        started.StartedAt.Should().NotBeNull();
        resumed.StartedAt.Should().Be(started.StartedAt);
        var types = await w.Read(db => db.Notifications.Where(n => n.ReferenceId == mission.Id && n.UserId == analyst).Select(n => n.Type).ToListAsync());
        types.Count(t => t == "MISSION_SUSPENDED").Should().Be(1);
        types.Count(t => t == "MISSION_RESUMED").Should().Be(1);
        (await w.Read(db => db.Notifications.AnyAsync(n => n.ReferenceId == mission.Id && n.UserId == Guid.Empty))).Should().BeFalse();
        // Điều phối, nhận nhiệm vụ, sẵn sàng bay, tạm dừng, tiếp tục: mọi thông báo đều đẩy chuông realtime.
        (await w.NotificationsWithoutPushAsync(mission.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task DeactivatedManager_CannotActWithAValidToken()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);
        var inspector = await w.AddUserAsync();
        var mission = await w.CreateAndDispatchMissionAsync(Hour(1), Hour(3), inspector, await w.AddDroneAsync());
        await w.Write(db => db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "Users" SET "Status" = 'Inactive' WHERE "Id" = {w.ManagerId}"""));

        var cancel = () => w.AsManager(s => s.CancelMissionAsync(mission.Id, null, default));
        (await cancel.Should().ThrowAsync<ForbiddenException>()).Which.Message.Should().Contain("ACTIVE_USER_REQUIRED");
        (await w.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.PendingAcceptance);
    }

    private static async Task Expect(string code, Func<Task> act) =>
        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be(code);
}

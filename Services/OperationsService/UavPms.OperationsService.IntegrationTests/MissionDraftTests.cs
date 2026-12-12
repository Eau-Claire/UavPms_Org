using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// Spec §5.7: nhiệm vụ đi Draft → PendingAcceptance. Nháp lưu được khi chưa đủ điều kiện, không khóa lịch người hay UAV,
/// không báo ai và thành viên chưa thấy; gửi xác nhận mới kiểm tra đủ, khóa lịch, dùng hồ sơ và báo thành viên.
/// Gửi trượt thì nháp giữ nguyên.
/// </summary>
[Collection(PostgresCollection.Name)]
public class MissionDraftTests
{
    private readonly PostgresFixture _pg;

    public MissionDraftTests(PostgresFixture pg) => _pg = pg;

    private static readonly DateTime Start = DateTime.UtcNow.AddDays(2);
    private static readonly DateTime End = Start.AddHours(4);

    private sealed record DraftWorld(MissionWorld World, Guid AssessmentId, Guid InspectorId, List<MissionPersonnelAssignmentRequest> Roster, Guid DroneId);

    private async Task<DraftWorld> SeedAsync()
    {
        var w = await MissionWorld.CreateAsync(_pg);
        var inspectorId = await w.AddUserAsync(UserRoles.Inspector);
        var roster = await w.WithAllRolesAsync(new[] { new MissionPersonnelAssignmentRequest(inspectorId, "INSPECTOR", true) });
        var droneId = await w.AddDroneAsync();
        var assessmentId = await w.AddAssessmentAsync(Start, End, roster.Select(p => p.UserId), new[] { droneId });
        return new DraftWorld(w, assessmentId, inspectorId, roster, droneId);
    }

    private static Task<Mission> SaveDraftAsync(DraftWorld s, List<MissionPersonnelAssignmentRequest> people, List<Guid> drones) =>
        s.World.WithAssessments(s.World.ManagerId, UserRoles.Manager, svc => svc.CreateMissionFromAssessmentAsync(
            MissionWorld.Request(s.AssessmentId, people, drones) with { SaveAsDraft = true }, default));

    [Fact]
    public async Task SaveDraft_KeepsPartialSelection_WithoutLockingAnyoneOrNotifying()
    {
        if (!_pg.Available) return;
        var s = await SeedAsync();

        // Chỉ chọn Inspector: chưa đủ 3 vai trò vẫn lưu được nháp.
        var draft = await SaveDraftAsync(s, s.Roster.Take(1).ToList(), new List<Guid> { s.DroneId });

        draft.Status.Should().Be(MissionStatus.Draft);
        var bookings = await s.World.BookingsAsync(draft.Id);
        bookings.Should().ContainSingle(b => b.DroneId == s.DroneId && b.Status == ResourceBookingStatus.Draft);
        bookings.Should().NotContain(b => b.Status == ResourceBookingStatus.Active);
        (await s.World.Read(db => db.PreMissionAssessments.SingleAsync(a => a.Id == s.AssessmentId))).Status
            .Should().Be(PreMissionAssessmentStatus.Ready);
        (await s.World.Read(db => db.Notifications.CountAsync(n => n.ReferenceId == draft.Id))).Should().Be(0);

        // Booking Draft không chặn lịch: nhiệm vụ khác vẫn giữ chỗ được đúng UAV và Inspector trong cùng khung giờ.
        var otherMission = await s.World.CreateAndDispatchMissionAsync(Start, End, s.InspectorId, s.DroneId);
        otherMission.Status.Should().Be(MissionStatus.PendingAcceptance);

        // Thành viên chưa thấy nhiệm vụ nháp.
        var visibleToInspector = await s.World.Read(db => MissionScope
            .Visible(db, MissionWorld.Current(s.InspectorId, UserRoles.Inspector))
            .AnyAsync(m => m.Id == draft.Id));
        visibleToInspector.Should().BeFalse();
    }

    [Fact]
    public async Task SaveDraft_SecondMissionForSameAssessment_IsRefused()
    {
        if (!_pg.Available) return;
        var s = await SeedAsync();
        await SaveDraftAsync(s, s.Roster, new List<Guid> { s.DroneId });

        var again = () => SaveDraftAsync(s, s.Roster, new List<Guid> { s.DroneId });

        await again.Should().ThrowAsync<BusinessRuleException>().WithMessage($"{ConflictErrorCodes.AssessmentDraftExists}*");
    }

    [Fact]
    public async Task UpdateDraft_ReplacesPeopleAndUav_AndReturnsTheSavedSelection()
    {
        if (!_pg.Available) return;
        var s = await SeedAsync();
        var draft = await SaveDraftAsync(s, s.Roster.Take(1).ToList(), new List<Guid>());
        var categoryCode = $"PD-{s.World.Tag}";
        await s.World.Write(db =>
        {
            db.DefectCategories.Add(new DefectCategory { CategoryCode = categoryCode, CategoryName = $"Lỗi {s.World.Tag}", Description = "" });
            return Task.CompletedTask;
        });

        var update = new UpdateDraftMissionRequest("Tuyến đã sửa", "Mô tả", s.Roster, new List<Guid> { s.DroneId },
            PriorityDefects: new[] { categoryCode }, ManagerInstructions: "Mang pin dự phòng");
        var saved = await s.World.WithAssessments(s.World.ManagerId, UserRoles.Manager,
            svc => svc.UpdateDraftMissionAsync(draft.Id, update, default));

        saved.Title.Should().Be("Tuyến đã sửa");
        saved.Personnel.Select(p => p.UserId).Should().BeEquivalentTo(s.Roster.Select(p => p.UserId));
        saved.DroneIds.Should().Equal(s.DroneId);
        saved.PriorityDefects.Should().Equal(categoryCode);
        var reopened = await s.World.WithAssessments(s.World.ManagerId, UserRoles.Manager, svc => svc.GetDraftMissionAsync(draft.Id, default));
        reopened.Should().BeEquivalentTo(saved);
        (await s.World.LoadMissionAsync(draft.Id)).Assignments.Should().HaveCount(s.Roster.Count);
    }

    [Fact]
    public async Task Dispatch_WhenRulesFail_KeepsTheDraftUntouched()
    {
        if (!_pg.Available) return;
        var s = await SeedAsync();
        var draft = await SaveDraftAsync(s, s.Roster.Take(1).ToList(), new List<Guid> { s.DroneId });

        var dispatch = () => s.World.WithAssessments(s.World.ManagerId, UserRoles.Manager,
            svc => svc.DispatchDraftMissionAsync(draft.Id, null, default));

        await dispatch.Should().ThrowAsync<BusinessRuleException>().WithMessage("MISSING_REQUIRED_ROLE*");
        (await s.World.LoadMissionAsync(draft.Id)).Status.Should().Be(MissionStatus.Draft);
        (await s.World.BookingsAsync(draft.Id)).Should().ContainSingle(b => b.Status == ResourceBookingStatus.Draft);
    }

    [Fact]
    public async Task Dispatch_ValidDraft_LocksResourcesConsumesAssessmentAndNotifiesMembers()
    {
        if (!_pg.Available) return;
        var s = await SeedAsync();
        var draft = await SaveDraftAsync(s, s.Roster, new List<Guid> { s.DroneId });

        var dispatched = await s.World.WithAssessments(s.World.ManagerId, UserRoles.Manager,
            svc => svc.DispatchDraftMissionAsync(draft.Id, null, default));

        dispatched.Status.Should().Be(MissionStatus.PendingAcceptance);
        dispatched.ConfirmationDeadline.Should().NotBeNull();
        var bookings = await s.World.BookingsAsync(draft.Id);
        bookings.Should().NotContain(b => b.Status == ResourceBookingStatus.Draft);
        bookings.Where(b => b.Status == ResourceBookingStatus.Active).Should().HaveCount(s.Roster.Count + 1);
        (await s.World.Read(db => db.PreMissionAssessments.SingleAsync(a => a.Id == s.AssessmentId))).Status
            .Should().Be(PreMissionAssessmentStatus.Completed);
        (await s.World.Read(db => db.Notifications.CountAsync(n => n.ReferenceId == draft.Id && n.Type == "MISSION_DISPATCH")))
            .Should().Be(s.Roster.Count);
        // Chuông nhảy ngay khi gửi xác nhận, không phải F5.
        (await s.World.NotificationsWithoutPushAsync(draft.Id)).Should().BeEmpty();
        (await s.World.Read(db => MissionScope.Visible(db, MissionWorld.Current(s.InspectorId, UserRoles.Inspector))
            .AnyAsync(m => m.Id == draft.Id))).Should().BeTrue();

        // Đã gửi xác nhận thì không còn sửa hay gửi lại như nháp.
        var dispatchAgain = () => s.World.WithAssessments(s.World.ManagerId, UserRoles.Manager,
            svc => svc.DispatchDraftMissionAsync(draft.Id, null, default));
        await dispatchAgain.Should().ThrowAsync<BusinessRuleException>().WithMessage("INVALID_MISSION_STATE*");
    }

    [Fact]
    public async Task CancelDraft_ReleasesAssessment_WithoutNotifyingMembers()
    {
        if (!_pg.Available) return;
        var s = await SeedAsync();
        var draft = await SaveDraftAsync(s, s.Roster, new List<Guid> { s.DroneId });

        await s.World.AsManager(svc => svc.CancelMissionAsync(draft.Id, "Đổi kế hoạch", default));

        (await s.World.Read(db => db.Notifications.CountAsync(n => n.ReferenceId == draft.Id && n.Type == "MISSION_CANCELLED")))
            .Should().Be(0);
        var recreated = await s.World.CreateAndDispatchMissionAsync(MissionWorld.Request(s.AssessmentId, s.Roster, new[] { s.DroneId }));
        recreated.Status.Should().Be(MissionStatus.PendingAcceptance);
    }

    [Fact]
    public async Task BookingStatusConstraint_AcceptsDraft()
    {
        if (!_pg.Available) return;
        var definition = await new MissionWorldReader(_pg).ConstraintAsync("CK_ResourceBookings_Status");
        definition.Should().Contain("'Draft'");
    }

    /// <summary>Đọc định nghĩa ràng buộc do migration tạo trên DB test.</summary>
    private sealed class MissionWorldReader(PostgresFixture pg)
    {
        public async Task<string> ConstraintAsync(string name)
        {
            await using var db = pg.CreateContext();
            return await db.Database
                .SqlQuery<string>($"""SELECT pg_get_constraintdef(oid) AS "Value" FROM pg_constraint WHERE conname = {name}""")
                .SingleAsync();
        }
    }
}

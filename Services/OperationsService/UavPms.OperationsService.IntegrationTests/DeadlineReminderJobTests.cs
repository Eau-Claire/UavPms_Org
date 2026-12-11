using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// Spec §5.6 trên PostgreSQL thật (đã chạy migration): mỗi mốc nhắc đúng người nhận, đúng một lần nhờ cờ <c>*NotifiedAt</c>,
/// và mỗi thông báo có một sự kiện outbox để NotificationService đẩy SignalR. Job quét toàn DB nên chỉ kiểm theo ReferenceId.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DeadlineReminderJobTests
{
    private readonly PostgresFixture _pg;

    public DeadlineReminderJobTests(PostgresFixture pg) => _pg = pg;

    private Task<int> SweepAtAsync(MissionWorld w, DateTime now) =>
        w.Read(db => DeadlineReminderJob.SweepAsync(db, now, default));

    private static Task<List<Notification>> NotificationsFor(MissionWorld w, Guid referenceId) =>
        w.Read(db => db.Notifications.AsNoTracking().Where(n => n.ReferenceId == referenceId).ToListAsync());

    private static Task<int> PushEventsFor(MissionWorld w, IEnumerable<Guid> notificationIds) =>
        w.Read(async db =>
        {
            var payloads = await db.OutboxMessages.AsNoTracking()
                .Where(m => m.MessageType == nameof(NotificationPushEvent))
                .Select(m => m.Payload)
                .ToListAsync();
            return notificationIds.Count(id => payloads.Any(p => p.Contains(id.ToString())));
        });

    [Fact]
    public async Task CheckInOverdue_NotifiesLateInspectorAndManager_Once()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);
        var lateInspector = await w.AddUserAsync();
        var onTimeInspector = await w.AddUserAsync();
        var start = DateTime.UtcNow.AddMinutes(30);
        var mission = await w.CreateAndDispatchMissionAsync(start, start.AddHours(2), lateInspector, await w.AddDroneAsync(),
            new MissionPersonnelAssignmentRequest(onTimeInspector, "INSPECTOR", true));
        await w.AcceptAllAsync(mission);
        await w.CheckInAtFirstTargetAsync(onTimeInspector, mission.Id);

        // Mới quá 10 phút (< 15) thì chưa nhắc.
        await SweepAtAsync(w, start.AddMinutes(10));
        (await NotificationsFor(w, mission.Id)).Should().NotContain(n => n.Type == NotificationTypes.MissionCheckInOverdue);

        await SweepAtAsync(w, start.AddMinutes(16));
        await SweepAtAsync(w, start.AddMinutes(17));

        var overdue = (await NotificationsFor(w, mission.Id)).Where(n => n.Type == NotificationTypes.MissionCheckInOverdue).ToList();
        overdue.Select(n => n.UserId).Should().BeEquivalentTo(new[] { lateInspector, w.ManagerId });
        (await PushEventsFor(w, overdue.Select(n => n.Id))).Should().Be(2);
        NotificationTypes.SendsEmail(NotificationTypes.MissionCheckInOverdue).Should().BeTrue();
    }

    [Fact]
    public async Task EmergencyDefectWaitingReview_RemindsAssignedAnalyst_Once()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);
        var inspector = await w.AddUserAsync();
        var analyst = await w.AddUserAsync(UserRoles.Analyst);
        var mission = await w.CreateMissionAsync(DateTime.UtcNow, DateTime.UtcNow.AddHours(2), inspector, await w.AddDroneAsync(),
            new MissionPersonnelAssignmentRequest(analyst, "ANALYST", true));

        var (emergencyId, normalId) = await w.Read(async db =>
        {
            var emergency = new DefectCategory { CategoryCode = $"EC-{w.Tag}", CategoryName = "Cháy", Description = "", SeverityWeight = 5, IsEmergencyClass = true };
            var normal = new DefectCategory { CategoryCode = $"NC-{w.Tag}", CategoryName = "Bụi", Description = "", SeverityWeight = 1 };
            db.DefectCategories.AddRange(emergency, normal);
            await db.SaveChangesAsync();
            var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, MediaType = "Image", ValidationStatus = "Pending", FileUrl = "/images/r.jpg" };
            DetectedAnomaly Defect(int categoryId) => new()
            {
                Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = categoryId, BoundingBox = "{}",
                ConfidenceScore = 0.9, ValidationStatus = DetectedAnomaly.StatusPending, AnalystNotes = ""
            };
            var emergencyDefect = Defect(emergency.Id);
            var normalDefect = Defect(normal.Id);
            db.AddRange(media, emergencyDefect, normalDefect);
            await db.SaveChangesAsync();
            return (emergencyDefect.Id, normalDefect.Id);
        });

        var later = DateTime.UtcNow.AddMinutes(31);
        await SweepAtAsync(w, later);
        await SweepAtAsync(w, later.AddMinutes(1));

        var reminders = await NotificationsFor(w, emergencyId);
        reminders.Should().ContainSingle().Which.Should().Match<Notification>(n =>
            n.UserId == analyst && n.Type == NotificationTypes.EmergencyDefectReviewOverdue
            && n.ReferenceType == NotificationTypes.DetectedAnomalyReference);
        (await NotificationsFor(w, normalId)).Should().BeEmpty();
        (await PushEventsFor(w, reminders.Select(n => n.Id))).Should().Be(1);
    }

    [Fact]
    public async Task MaintenanceTicket_RemindsBeforeDueThenOverdue_TechnicianAndManager_OncePerMilestone()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);
        var technician = await w.AddUserAsync(UserRoles.Technician);
        var due = DateTime.UtcNow.AddDays(3);
        var (normalTicketId, emergencyTicketId) = await w.Read(async db =>
        {
            var category = new DefectCategory { CategoryCode = $"TC-{w.Tag}", CategoryName = "Nứt", Description = "", SeverityWeight = 2 };
            var tower = new Tower { Id = Guid.NewGuid(), RegionId = w.RegionId, TowerCode = $"TT-{w.Tag}", Geom = new Point(105.85, 21.03) { SRID = 4326 } };
            var mission = new Mission { Id = Guid.NewGuid(), MissionCode = $"MT-{w.Tag}", Title = "Ticket", ManagerId = w.ManagerId, Status = MissionStatus.Completed, RegionId = w.RegionId };
            db.AddRange(category, tower, mission);
            await db.SaveChangesAsync();
            var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", ValidationStatus = "Pending", FileUrl = "/images/t.jpg" };
            DetectedAnomaly Defect() => new()
            {
                Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = category.Id, TowerId = tower.Id, BoundingBox = "{}",
                ConfidenceScore = 0.9, ValidationStatus = DetectedAnomaly.StatusConfirmed, AnalystNotes = ""
            };
            var a1 = Defect();
            var a2 = Defect();
            MaintenanceTicket Ticket(Guid anomalyId, TicketPriority priority) => new()
            {
                Id = Guid.NewGuid(), TicketCode = $"TK-{Guid.NewGuid():N}"[..12], AnomalyId = anomalyId, ManagerId = w.ManagerId,
                TechnicianId = technician, Status = TicketStatus.Assigned, Priority = priority, Description = "Fix", DueDate = due
            };
            var normal = Ticket(a1.Id, TicketPriority.High);
            var emergency = Ticket(a2.Id, TicketPriority.Emergency);
            db.AddRange(media, a1, a2, normal, emergency);
            await db.SaveChangesAsync();
            return (normal.Id, emergency.Id);
        });

        // Còn 3 giờ: phiếu thường (ngưỡng 24 giờ) được nhắc, phiếu Emergency (ngưỡng 2 giờ) chưa.
        await SweepAtAsync(w, due.AddHours(-3));
        (await NotificationsFor(w, normalTicketId)).Select(n => n.Type).Should().AllBe(NotificationTypes.MaintenanceDueSoon).And.HaveCount(2);
        (await NotificationsFor(w, emergencyTicketId)).Should().BeEmpty();

        await SweepAtAsync(w, due.AddHours(-1));
        var emergencyDueSoon = NotificationTypes.WithUrgency(NotificationTypes.MaintenanceDueSoon, isEmergency: true);
        (await NotificationsFor(w, emergencyTicketId)).Select(n => n.Type).Should().AllBe(emergencyDueSoon).And.HaveCount(2);

        await SweepAtAsync(w, due.AddMinutes(1));
        await SweepAtAsync(w, due.AddMinutes(2));
        var normalNotifications = await NotificationsFor(w, normalTicketId);
        normalNotifications.Where(n => n.Type == NotificationTypes.MaintenanceOverdue).Select(n => n.UserId)
            .Should().BeEquivalentTo(new[] { technician, w.ManagerId });
        normalNotifications.Should().HaveCount(4);
        (await PushEventsFor(w, normalNotifications.Select(n => n.Id))).Should().Be(4);
    }
}

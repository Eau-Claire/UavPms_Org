using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Features.Missions.DTOs;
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
/// BE-REQ-210 Unit Tests cho OperationsService (RED -> LOCK -> GREEN):
/// - FR-001: DetectedAnomaly.IsEmergencySeverity dùng chung AnomalySeverityRules, xóa hằng EmergencySeverityWeight
/// - FR-003: MissionLifecycleService (GetMissionDetectionsAsync/ReviewDetectionAsync) &amp; DeadlineReminderJob
///   chỉ dùng IsEmergencyClass / Severity, bỏ EmergencyAlerts.Any() và SeverityWeight >= 4
/// </summary>
public sealed class Be210EmergencyByCategoryUnitTests
{
    private static Mock<ICurrentUserServices> CreateUserMock(Guid userId, string role)
    {
        var mock = new Mock<ICurrentUserServices>();
        mock.SetupGet(u => u.UserId).Returns(userId);
        mock.SetupGet(u => u.IsAuthenticated).Returns(true);
        mock.SetupGet(u => u.Roles).Returns(new[] { role });
        mock.SetupGet(u => u.Username).Returns("be210-user");
        return mock;
    }

    private static ApplicationDbContext CreateContext(ICurrentUserServices user)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new ApplicationDbContext(options, user);
    }

    [Fact]
    public void FR001_OperationsDetectedAnomaly_UsesSharedRule_AndRemovesEmergencySeverityWeight()
    {
        var normalHighWeight = new DetectedAnomaly
        {
            Category = new DefectCategory { CategoryCode = "BIRD_NEST", IsEmergencyClass = false, SeverityWeight = 5.0 }
        };
        normalHighWeight.IsEmergencySeverity().Should().BeFalse();

        var emergLowWeight = new DetectedAnomaly
        {
            Category = new DefectCategory { CategoryCode = "FLASHOVER", IsEmergencyClass = true, SeverityWeight = 0.2 }
        };
        emergLowWeight.IsEmergencySeverity().Should().BeTrue();

        var otherEmergency = new DetectedAnomaly
        {
            Severity = DetectedAnomaly.SeverityEmergency,
            Category = new DefectCategory { CategoryCode = "OTHER", IsEmergencyClass = false, SeverityWeight = 0.6 }
        };
        otherEmergency.IsEmergencySeverity().Should().BeTrue();

        var manualNormal = new DetectedAnomaly
        {
            Severity = DetectedAnomaly.SeverityNormal,
            Category = new DefectCategory { CategoryCode = "FLASHOVER", IsEmergencyClass = true, SeverityWeight = 5.0 }
        };
        manualNormal.IsEmergencySeverity().Should().BeFalse();

        normalHighWeight.IsEmergencySeverity("Critical").Should().BeTrue();
        emergLowWeight.IsEmergencySeverity("Low").Should().BeFalse();

        typeof(DetectedAnomaly).GetField("EmergencySeverityWeight").Should().BeNull();
    }

    [Fact]
    public async Task FR003_MissionLifecycle_GetDetectionsAndReview_UseSharedRule_IgnoreLegacyEmergencyAlerts()
    {
        var analystId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var user = CreateUserMock(analystId, UserRoles.Analyst);
        await using var db = CreateContext(user.Object);

        db.Users.AddRange(
            new User { Id = analystId, FullName = "Analyst 210", Status = "Active" },
            new User { Id = managerId, FullName = "Manager 210", Status = "Active" });

        var mission = new Mission
        {
            Id = Guid.NewGuid(),
            MissionCode = "MS-210-LC",
            Title = "BE-210 Lifecycle",
            ManagerId = managerId,
            Status = MissionStatus.Completed
        };
        mission.Assignments.Add(new MissionAssignment
        {
            MissionId = mission.Id,
            UserId = analystId,
            AssignmentRole = MissionAssignment.AnalystRole,
            Status = MissionAssignmentStatus.Active,
            ResponseStatus = MissionAssignmentResponse.Accepted
        });
        db.Missions.Add(mission);

        var media = new InspectionMedia
        {
            Id = Guid.NewGuid(),
            MissionId = mission.Id,
            MediaType = "Image",
            FileUrl = "https://minio.local/m210.jpg"
        };
        db.InspectionMedia.Add(media);

        var catNormalHighWeight = new DefectCategory
        {
            Id = 101,
            CategoryCode = "BIRD_NEST",
            CategoryName = "Tổ chim",
            SeverityWeight = 5.0,
            IsEmergencyClass = false
        };
        var catEmergLowWeight = new DefectCategory
        {
            Id = 102,
            CategoryCode = "BROKEN_WIRE",
            CategoryName = "Đứt dây",
            SeverityWeight = 0.2,
            IsEmergencyClass = true
        };
        var catOther = new DefectCategory
        {
            Id = 103,
            CategoryCode = "OTHER",
            CategoryName = "Khác",
            SeverityWeight = 0.6,
            IsEmergencyClass = false
        };
        db.DefectCategories.AddRange(catNormalHighWeight, catEmergLowWeight, catOther);

        var tower = new Tower { Id = Guid.NewGuid(), RegionId = Guid.NewGuid(), TowerCode = "T-210-LC" };
        db.Towers.Add(tower);

        var anomalyNormalLegacyAlert = new DetectedAnomaly
        {
            Id = Guid.NewGuid(),
            MediaId = media.Id,
            CategoryId = catNormalHighWeight.Id,
            Category = catNormalHighWeight,
            TowerId = tower.Id,
            Tower = tower,
            BoundingBox = "{}",
            ValidationStatus = DetectedAnomaly.StatusInReview
        };
        var anomalyEmergLowWeight = new DetectedAnomaly
        {
            Id = Guid.NewGuid(),
            MediaId = media.Id,
            CategoryId = catEmergLowWeight.Id,
            Category = catEmergLowWeight,
            TowerId = tower.Id,
            Tower = tower,
            BoundingBox = "{}",
            ValidationStatus = DetectedAnomaly.StatusInReview
        };
        var anomalyOtherEmerg = new DetectedAnomaly
        {
            Id = Guid.NewGuid(),
            MediaId = media.Id,
            CategoryId = catOther.Id,
            Category = catOther,
            TowerId = tower.Id,
            Tower = tower,
            Severity = DetectedAnomaly.SeverityEmergency,
            BoundingBox = "{}",
            ValidationStatus = DetectedAnomaly.StatusInReview
        };
        db.DetectedAnomalies.AddRange(anomalyNormalLegacyAlert, anomalyEmergLowWeight, anomalyOtherEmerg);
        db.EmergencyAlerts.Add(new EmergencyAlert
        {
            Id = Guid.NewGuid(),
            AnomalyId = anomalyNormalLegacyAlert.Id,
            Priority = "Critical",
            Status = "Open"
        });
        TestRegion.PlaceWithMembers(db, mission);
        await db.SaveChangesAsync();

        var service = new MissionLifecycleService(db, user.Object);

        var all = await service.GetMissionDetectionsAsync(mission.Id, null, null, null, CancellationToken.None);
        all.Single(d => d.Id == anomalyNormalLegacyAlert.Id.ToString()).IsEmergency.Should().BeFalse();
        all.Single(d => d.Id == anomalyEmergLowWeight.Id.ToString()).IsEmergency.Should().BeTrue();
        all.Single(d => d.Id == anomalyOtherEmerg.Id.ToString()).IsEmergency.Should().BeTrue();

        var emergOnly = await service.GetMissionDetectionsAsync(mission.Id, null, null, true, CancellationToken.None);
        emergOnly.Select(d => d.Id).Should().BeEquivalentTo(new[]
        {
            anomalyEmergLowWeight.Id.ToString(),
            anomalyOtherEmerg.Id.ToString()
        });

        var normalOnly = await service.GetMissionDetectionsAsync(mission.Id, null, null, false, CancellationToken.None);
        normalOnly.Select(d => d.Id).Should().BeEquivalentTo(new[] { anomalyNormalLegacyAlert.Id.ToString() });

        await service.ReviewDetectionAsync(mission.Id, anomalyNormalLegacyAlert.Id, new ReviewDetectionRequest("Approved"), CancellationToken.None);
        await service.ReviewDetectionAsync(mission.Id, anomalyEmergLowWeight.Id, new ReviewDetectionRequest("Approved"), CancellationToken.None);

        var ticketNormal = await db.MaintenanceTickets.SingleAsync(t => t.AnomalyId == anomalyNormalLegacyAlert.Id);
        ticketNormal.Priority.Should().NotBe(TicketPriority.Emergency);
        (ticketNormal.DueDate!.Value - ticketNormal.CreatedAt).TotalDays.Should().BeApproximately(7, 0.01);

        var ticketEmerg = await db.MaintenanceTickets.SingleAsync(t => t.AnomalyId == anomalyEmergLowWeight.Id);
        ticketEmerg.Priority.Should().Be(TicketPriority.Emergency);
        (ticketEmerg.DueDate!.Value - ticketEmerg.CreatedAt).TotalDays.Should().BeApproximately(1, 0.01);
    }

    [Fact]
    public async Task FR003_DeadlineReminderJob_UsesSharedRule_IgnoresSeverityWeight()
    {
        var analystId = Guid.NewGuid();
        var user = CreateUserMock(analystId, UserRoles.Analyst);
        await using var db = CreateContext(user.Object);

        var now = DateTime.UtcNow;
        var mission = new Mission
        {
            Id = Guid.NewGuid(),
            MissionCode = "MS-210-REM",
            Title = "Reminder Test",
            ManagerId = Guid.NewGuid(),
            Status = MissionStatus.InProgress,
            PlannedStart = now.AddHours(-1),
            PlannedEnd = now.AddHours(5)
        };
        mission.Assignments.Add(new MissionAssignment
        {
            MissionId = mission.Id,
            UserId = analystId,
            AssignmentRole = MissionAssignment.AnalystRole,
            Status = MissionAssignmentStatus.Active,
            ResponseStatus = MissionAssignmentResponse.Accepted
        });
        var media = new InspectionMedia
        {
            Id = Guid.NewGuid(),
            MissionId = mission.Id,
            MediaType = "Image",
            FileUrl = "https://minio.local/rem.jpg"
        };
        var catNormalHighWeight = new DefectCategory { Id = 201, CategoryCode = "NEST", CategoryName = "Tổ chim", IsEmergencyClass = false, SeverityWeight = 5.0 };
        var catEmergLowWeight = new DefectCategory { Id = 202, CategoryCode = "WIRE", CategoryName = "Đứt dây", IsEmergencyClass = true, SeverityWeight = 0.2 };
        db.AddRange(mission, media, catNormalHighWeight, catEmergLowWeight);

        var detectedAt = now.AddMinutes(-45);
        var a1NormalHighWeight = new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = catNormalHighWeight.Id,
            ValidationStatus = DetectedAnomaly.StatusInReview, BoundingBox = "{}", CreatedAt = detectedAt
        };
        var a2EmergLowWeight = new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = catEmergLowWeight.Id,
            ValidationStatus = DetectedAnomaly.StatusInReview, BoundingBox = "{}", CreatedAt = detectedAt
        };
        var a3OtherEmerg = new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = catNormalHighWeight.Id,
            Severity = DetectedAnomaly.SeverityEmergency,
            ValidationStatus = DetectedAnomaly.StatusPending, BoundingBox = "{}", CreatedAt = detectedAt
        };
        var a4ManualNormal = new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = catEmergLowWeight.Id,
            Severity = DetectedAnomaly.SeverityNormal,
            ValidationStatus = DetectedAnomaly.StatusInReview, BoundingBox = "{}", CreatedAt = detectedAt
        };
        db.DetectedAnomalies.AddRange(a1NormalHighWeight, a2EmergLowWeight, a3OtherEmerg, a4ManualNormal);
        await db.SaveChangesAsync();

        await DeadlineReminderJob.SweepAsync(db, now, CancellationToken.None);

        var remindedIds = await db.Notifications
            .Where(n => n.Type == NotificationTypes.EmergencyDefectReviewOverdue)
            .Select(n => n.ReferenceId)
            .ToListAsync();

        remindedIds.Should().BeEquivalentTo(new[] { a2EmergLowWeight.Id, a3OtherEmerg.Id });
    }
}

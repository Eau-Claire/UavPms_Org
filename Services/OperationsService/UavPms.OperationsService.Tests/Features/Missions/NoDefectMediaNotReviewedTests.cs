using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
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
/// Human Owner chốt 30/11 (thay SRS BR-066 bản cũ): chỉ khuyết tật AI phát hiện mới cần Analyst thẩm định. Ảnh AI không
/// phát hiện lỗi không vào danh sách detection và không thẩm định được.
/// </summary>
public class NoDefectMediaNotReviewedTests
{
    private const string PendingReview = "PendingReview";

    [Theory]
    [InlineData("Approved")]
    [InlineData("Rejected")]
    public async Task ReviewingMediaWithoutDefects_IsRefused_AndChangesNothing(string decision)
    {
        var s = await SeedAsync();

        var act = () => s.Service.ReviewDetectionAsync(s.MissionId, s.CleanMediaId, new ReviewDetectionRequest(decision, ReviewNotes: "Lý do"), CancellationToken.None);

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*MEDIA_REVIEW_NOT_REQUIRED*");
        (await s.Db.InspectionMedia.SingleAsync(m => m.Id == s.CleanMediaId)).ValidationStatus.Should().Be(PendingReview);
        (await s.Db.MaintenanceTickets.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task MissionDetections_ListOnlyDefects_NotCleanMedia()
    {
        var s = await SeedAsync();

        var detections = await s.Service.GetMissionDetectionsAsync(s.MissionId, null, null, null, CancellationToken.None);

        detections.Select(d => d.Id).Should().Equal(s.AnomalyId.ToString());
        detections.Should().NotContain(d => d.MediaId == s.CleanMediaId.ToString());
    }

    private sealed record Seeded(ApplicationDbContext Db, MissionLifecycleService Service, Guid MissionId, Guid CleanMediaId, Guid AnomalyId);

    private static async Task<Seeded> SeedAsync()
    {
        var analystId = Guid.NewGuid();
        var analyst = new Mock<ICurrentUserServices>();
        analyst.SetupGet(u => u.UserId).Returns(analystId);
        analyst.SetupGet(u => u.IsAuthenticated).Returns(true);
        analyst.SetupGet(u => u.Roles).Returns(new[] { UserRoles.Analyst });
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, analyst.Object);

        var managerId = Guid.NewGuid();
        db.Users.AddRange(new User { Id = analystId, FullName = "Analyst", Status = "Active" }, new User { Id = managerId, FullName = "Manager", Status = "Active" });
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-NODEF-1", Title = "No defect", ManagerId = managerId, Status = MissionStatus.Completed };
        mission.Assignments.Add(new MissionAssignment
        {
            MissionId = mission.Id, UserId = analystId, AssignmentRole = MissionAssignment.AnalystRole,
            Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted
        });
        db.Missions.Add(mission);
        var cleanMedia = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, MediaType = "Image", FileUrl = "clean", ValidationStatus = PendingReview };
        var defectMedia = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, MediaType = "Image", FileUrl = "defect", ValidationStatus = PendingReview };
        var category = new DefectCategory { Id = 79, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", SeverityWeight = 2 };
        var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = defectMedia.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusPending };
        db.AddRange(category, cleanMedia, defectMedia, anomaly);
        db.AIAnalysisRuns.AddRange(
            new AIAnalysisRun { Id = Guid.NewGuid(), MediaId = cleanMedia.Id, Status = AIAnalysisStatus.Completed },
            new AIAnalysisRun { Id = Guid.NewGuid(), MediaId = defectMedia.Id, Status = AIAnalysisStatus.Completed });
        TestRegion.PlaceWithMembers(db, mission);
        await db.SaveChangesAsync();

        return new Seeded(db, new MissionLifecycleService(db, analyst.Object), mission.Id, cleanMedia.Id, anomaly.Id);
    }
}

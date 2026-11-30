using System;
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
/// SRS BR-066 / UC-MF04-05: ảnh AI không phát hiện lỗi vẫn phải được Analyst được giao (hoặc SystemAdmin) xác nhận.
/// Xác nhận đi qua cùng endpoint duyệt defect với id của media; từ chối cần lý do, quyết định bị khóa, không sinh phiếu.
/// </summary>
public class ZeroDefectMediaReviewTests
{
    private const string PendingReview = "PendingReview";

    [Fact]
    public async Task ApprovingCleanMedia_ConfirmsMediaWithoutTicket_AndAudits()
    {
        var (db, service, missionId, mediaId) = await SeedAsync();

        var result = await service.ReviewDetectionAsync(missionId, mediaId, new ReviewDetectionRequest("Approved"), CancellationToken.None);

        result.Status.Should().Be("Approved");
        (await db.InspectionMedia.SingleAsync(m => m.Id == mediaId)).ValidationStatus.Should().Be("Confirmed");
        (await db.MaintenanceTickets.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync(a => a.ActionType == "MEDIA_CLEAN_CONFIRMED")).Should().Be(1);
    }

    [Fact]
    public async Task RejectingCleanMedia_RequiresReason_AndKeepsReasonInAudit()
    {
        var (db, service, missionId, mediaId) = await SeedAsync();

        var withoutReason = () => service.ReviewDetectionAsync(missionId, mediaId, new ReviewDetectionRequest("Rejected"), CancellationToken.None);
        await withoutReason.Should().ThrowAsync<BusinessRuleException>().WithMessage("*REJECT_REASON_REQUIRED*");
        (await db.InspectionMedia.SingleAsync(m => m.Id == mediaId)).ValidationStatus.Should().Be(PendingReview);

        await service.ReviewDetectionAsync(missionId, mediaId, new ReviewDetectionRequest("Rejected", ReviewNotes: "Ảnh mờ, AI bỏ sót tổ chim"), CancellationToken.None);

        (await db.InspectionMedia.SingleAsync(m => m.Id == mediaId)).ValidationStatus.Should().Be("Rejected");
        var audit = await db.AuditLogs.SingleAsync(a => a.ActionType == "MEDIA_CLEAN_REJECTED");
        audit.NewValues.Should().Contain("Ảnh mờ, AI bỏ sót tổ chim");
    }

    [Theory]
    [InlineData("Approved")]
    [InlineData("Rejected")]
    public async Task ReviewedMedia_IsLocked(string firstDecision)
    {
        var (db, service, missionId, mediaId) = await SeedAsync();
        await service.ReviewDetectionAsync(missionId, mediaId, new ReviewDetectionRequest(firstDecision, ReviewNotes: "Lý do duyệt"), CancellationToken.None);
        var statusAfterFirst = (await db.InspectionMedia.SingleAsync(m => m.Id == mediaId)).ValidationStatus;

        var again = () => service.ReviewDetectionAsync(missionId, mediaId, new ReviewDetectionRequest("Approved"), CancellationToken.None);

        await again.Should().ThrowAsync<BusinessRuleException>().WithMessage("*MEDIA_REVIEW_LOCKED*");
        (await db.InspectionMedia.SingleAsync(m => m.Id == mediaId)).ValidationStatus.Should().Be(statusAfterFirst);
    }

    [Fact]
    public async Task UnknownDecision_IsRejected_InsteadOfTreatedAsReject()
    {
        var (db, service, missionId, mediaId) = await SeedAsync();

        var act = () => service.ReviewDetectionAsync(missionId, mediaId, new ReviewDetectionRequest("Maybe"), CancellationToken.None);

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*INVALID_REVIEW_STATUS*");
        (await db.InspectionMedia.SingleAsync(m => m.Id == mediaId)).ValidationStatus.Should().Be(PendingReview);
    }

    [Fact]
    public async Task MediaWithDetections_CannotBeConfirmedClean()
    {
        var (db, service, missionId, mediaId) = await SeedAsync();
        db.DetectedAnomalies.Add(new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = mediaId, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusPending
        });
        await db.SaveChangesAsync();

        var act = () => service.ReviewDetectionAsync(missionId, mediaId, new ReviewDetectionRequest("Approved"), CancellationToken.None);

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*MEDIA_HAS_DETECTIONS*");
    }

    [Fact]
    public async Task MediaStillInAnalysis_CannotBeConfirmedClean()
    {
        var (db, service, missionId, mediaId) = await SeedAsync(AIAnalysisStatus.Processing);

        var act = () => service.ReviewDetectionAsync(missionId, mediaId, new ReviewDetectionRequest("Approved"), CancellationToken.None);

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*MEDIA_ANALYSIS_NOT_COMPLETED*");
        (await db.InspectionMedia.SingleAsync(m => m.Id == mediaId)).ValidationStatus.Should().Be(PendingReview);
    }

    private static async Task<(ApplicationDbContext Db, MissionLifecycleService Service, Guid MissionId, Guid MediaId)> SeedAsync(
        AIAnalysisStatus runStatus = AIAnalysisStatus.Completed)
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
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-CLEAN-1", Title = "Clean media", ManagerId = managerId, Status = MissionStatus.Completed };
        mission.Assignments.Add(new MissionAssignment
        {
            MissionId = mission.Id, UserId = analystId, AssignmentRole = MissionAssignment.AnalystRole,
            Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted
        });
        db.Missions.Add(mission);
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, MediaType = "Image", FileUrl = "x", ValidationStatus = PendingReview };
        db.InspectionMedia.Add(media);
        db.AIAnalysisRuns.Add(new AIAnalysisRun { Id = Guid.NewGuid(), MediaId = media.Id, Status = runStatus });
        TestRegion.PlaceWithMembers(db, mission);
        await db.SaveChangesAsync();

        return (db, new MissionLifecycleService(db, analyst.Object), mission.Id, media.Id);
    }
}

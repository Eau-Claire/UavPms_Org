using System;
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
/// Mô tả phiếu tự sinh khi duyệt defect chỉ là tên lỗi: không còn tiền tố "[AI Review]", chuỗi đánh giá tự động
/// "AI evaluation: ..." (AI ghi vào AnalystNotes) hay ghi chú duyệt.
/// </summary>
public class MaintenanceTicketDescriptionTests
{
    private const string AiEvaluationNotes = "AI evaluation: severity=Low, risk=Monitor, score=44. Category BIRD_NEST evaluated with confidence 80.2 %.";

    [Theory]
    [InlineData("Tổ chim", "Tổ chim")]
    [InlineData(" Tổ chim ", "Tổ chim")]
    [InlineData(null, MaintenanceTicketDescription.DefaultDefectName)]
    [InlineData("  ", MaintenanceTicketDescription.DefaultDefectName)]
    public void FromDefectName_IsTrimmedDefectName(string? name, string expected) =>
        MaintenanceTicketDescription.FromDefectName(name).Should().Be(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("Xác nhận kết quả phát hiện khuyết tật chính xác.")]
    public async Task ApprovingDefect_TicketDescriptionIsDefectNameOnly(string? reviewNotes)
    {
        var analystId = Guid.NewGuid();
        var analyst = new Mock<ICurrentUserServices>();
        analyst.SetupGet(u => u.UserId).Returns(analystId);
        analyst.SetupGet(u => u.IsAuthenticated).Returns(true);
        analyst.SetupGet(u => u.Roles).Returns(new[] { UserRoles.Analyst });
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, analyst.Object);

        var managerId = Guid.NewGuid();
        db.Users.AddRange(new User { Id = analystId, FullName = "Analyst", Status = "Active" }, new User { Id = managerId, FullName = "Manager", Status = "Active" });
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-DESC-1", Title = "Review", ManagerId = managerId, Status = MissionStatus.Completed };
        mission.Assignments.Add(new MissionAssignment
        {
            MissionId = mission.Id, UserId = analystId, AssignmentRole = MissionAssignment.AnalystRole,
            Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted
        });
        db.Missions.Add(mission);
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = Guid.NewGuid(), TowerCode = "T-1" };
        var category = new DefectCategory { Id = 79, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", SeverityWeight = 2 };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, MediaType = "Image", FileUrl = "x" };
        var anomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = media.Id, Media = media, CategoryId = category.Id, Category = category, TowerId = tower.Id,
            BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusPending, AnalystNotes = AiEvaluationNotes
        };
        db.AddRange(tower, category, media, anomaly);
        TestRegion.PlaceWithMembers(db, mission);
        await db.SaveChangesAsync();

        await new MissionLifecycleService(db, analyst.Object)
            .ReviewDetectionAsync(mission.Id, anomaly.Id, new ReviewDetectionRequest("Approved", ReviewNotes: reviewNotes), CancellationToken.None);

        (await db.MaintenanceTickets.SingleAsync(t => t.AnomalyId == anomaly.Id)).Description.Should().Be("Tổ chim");
    }
}

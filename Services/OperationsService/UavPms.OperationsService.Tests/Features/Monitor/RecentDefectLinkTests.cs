using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Features.Monitor.Queries.GetRecentDefects;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Repositories;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Monitor;

/// <summary>
/// Dashboard mở /ai-review/{inspectionId}: trường này phải là ID defect (trước đây là ID media nên trang chi tiết trả 404),
/// danh sách mới nhất trước.
/// </summary>
public class RecentDefectLinkTests
{
    [Fact]
    public async Task RecentDefects_ReturnAnomalyIdForDetailLink_NewestFirst()
    {
        var admin = new Mock<ICurrentUserServices>();
        admin.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
        admin.SetupGet(u => u.IsAuthenticated).Returns(true);
        admin.SetupGet(u => u.Roles).Returns(new[] { UserRoles.SystemAdmin });
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, admin.Object);

        var category = new DefectCategory { Id = 1, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim" };
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-RD-1", Title = "M", Status = MissionStatus.Completed };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, MediaType = "Image", FileUrl = "x.jpg", ValidationStatus = "Confirmed" };
        var older = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = "Confirmed" };
        var newer = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = "Confirmed" };
        db.AddRange(category, mission, media, older, newer);
        await db.SaveChangesAsync();
        // Thời điểm tạo bị ghi đè khi thêm mới nên đặt lại sau khi lưu.
        older.CreatedAt = new DateTime(2026, 12, 2, 15, 0, 0, DateTimeKind.Utc);
        newer.CreatedAt = new DateTime(2026, 12, 4, 17, 0, 0, DateTimeKind.Utc);
        await db.SaveChangesAsync();

        var response = await new GetRecentDefectsQueryHandler(new MonitorRepository(db, admin.Object))
            .Handle(new GetRecentDefectsQuery(1, 10), CancellationToken.None);

        response.Items.Select(i => i.InspectionId).Should().Equal(newer.Id, older.Id);
        response.Items.Should().OnlyContain(i => i.AnomalyId == i.InspectionId && i.MediaId == media.Id);
    }
}

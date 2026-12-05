using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.AIInspectionService.Domain.Common;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.AIInspectionService.Infrastructure.Repositories;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// /ai-review phân trang trên danh sách repository trả về; danh sách phải mới nhất trước,
/// nếu không trang 1 lấy theo thứ tự ngẫu nhiên của DB và defect mới nhất có thể không hiện.
/// </summary>
public class AnomalyListOrderTests
{
    [Fact]
    public async Task PendingAndAllLists_AreNewestFirst()
    {
        await using var db = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
            Mock.Of<ICurrentUserServices>());
        var category = new DefectCategory { Id = 1, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim" };
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-ORDER" };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, MediaType = "Image", FileUrl = "x.jpg" };
        var times = new[]
        {
            new DateTime(2026, 12, 3, 8, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 4, 17, 4, 0, DateTimeKind.Utc),
            new DateTime(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc)
        };
        var anomalies = times.Select(_ => new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = category.Id, BoundingBox = "{}",
            ValidationStatus = DetectedAnomaly.StatusInReview
        }).ToList();
        db.AddRange(category, mission, media);
        db.DetectedAnomalies.AddRange(anomalies);
        await db.SaveChangesAsync();
        // Thời điểm tạo bị ghi đè khi thêm mới nên đặt lại sau khi lưu.
        for (var i = 0; i < anomalies.Count; i++)
            anomalies[i].CreatedAt = times[i];
        await db.SaveChangesAsync();

        var repository = new AnomalyRepository(db);
        var expected = anomalies.OrderByDescending(a => a.CreatedAt).Select(a => a.Id).ToList();

        (await repository.GetPendingWithDetailsAsync(MissionVisibility.Everything)).Select(a => a.Id).Should().Equal(expected);
        (await repository.GetAllWithDetailsAsync(MissionVisibility.Everything)).Select(a => a.Id).Should().Equal(expected);
    }
}

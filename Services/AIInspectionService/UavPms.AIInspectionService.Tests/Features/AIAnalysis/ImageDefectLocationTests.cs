using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using NetTopologySuite.Geometries;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ProcessCallbackResults;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Enums;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// Bug 02/12: lỗi AI trên ảnh có vị trí chụp (EXIF hoặc latitude/longitude gửi kèm lúc upload, lưu ở
/// InspectionMedia.CaptureLocation) vẫn trả gps = null vì chỉ lấy GPS worker gửi (worker không gửi).
/// Lỗi trên ảnh phải lấy vị trí chụp của ảnh; cột vẫn là cột BE đã gắn cho ảnh lúc upload.
/// </summary>
public class ImageDefectLocationTests
{
    [Fact]
    public async Task ImageDefect_InheritsCaptureLocationOfTheImage()
    {
        var towerId = Guid.NewGuid();
        var capture = new Point(106.759666, 10.865208) { SRID = 4326 };
        var saved = await CompleteAsync(new InspectionMedia
        {
            Id = Guid.NewGuid(), MissionId = Guid.NewGuid(), TowerId = towerId, FileUrl = "uav-media/a.jpg", MediaType = "Image", CaptureLocation = capture
        });

        saved.Location!.Coordinate.Y.Should().BeApproximately(10.865208, 1e-6);
        saved.Location.Coordinate.X.Should().BeApproximately(106.759666, 1e-6);
        saved.TowerId.Should().Be(towerId);
    }

    [Fact]
    public async Task ImageWithoutCaptureLocation_KeepsGpsEmpty()
    {
        var saved = await CompleteAsync(new InspectionMedia
        {
            Id = Guid.NewGuid(), MissionId = Guid.NewGuid(), FileUrl = "uav-media/b.jpg", MediaType = "Image"
        });

        saved.Location.Should().BeNull();
        saved.TowerId.Should().BeNull();
    }

    private static async Task<DetectedAnomaly> CompleteAsync(InspectionMedia mediaEntity)
    {
        var run = new AIAnalysisRun
        {
            Id = Guid.NewGuid(), MediaId = mediaEntity.Id, RequestedBy = Guid.NewGuid(), ExecutionLocation = AIAnalysisRun.Cloud, Status = AIAnalysisStatus.Queued
        };
        var runs = new Mock<IGenericRepository<AIAnalysisRun>>();
        runs.Setup(x => x.GetByIdAsync(run.Id, true, It.IsAny<CancellationToken>())).ReturnsAsync(run);
        var media = new Mock<IInspectionMediaRepository>();
        media.Setup(x => x.GetByIdWithDetailsAsync(mediaEntity.Id)).ReturnsAsync(mediaEntity);
        var categories = new Mock<IGenericRepository<DefectCategory>>();
        categories.Setup(x => x.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<DefectCategory, bool>>>(), false))
            .ReturnsAsync(new List<DefectCategory> { new() { Id = 7, CategoryCode = "DB_BIRD_NEST", CategoryName = "Bird nest" } });
        var saved = new List<DetectedAnomaly>();
        var anomalies = new Mock<IAnomalyRepository>();
        anomalies.Setup(x => x.AddAsync(It.IsAny<DetectedAnomaly>())).Callback<DetectedAnomaly>(saved.Add).ReturnsAsync((DetectedAnomaly a) => a);
        var settings = new Mock<ISystemSettingService>();
        settings.Setup(x => x.GetAllAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(
            [new SystemSettingDto(Guid.NewGuid(), "AiLabel:bird_nest", "DB_BIRD_NEST", null, "AI", "string", null)]);
        var handler = new ProcessAiAnalysisResultCommandHandler(runs.Object, media.Object, categories.Object, anomalies.Object,
            Mock.Of<IUnitOfWork>(), Mock.Of<IInspectionEvaluationClient>(), Mock.Of<IEventPublisher>(),
            Mock.Of<IGenericRepository<OutboxMessage>>(), Mock.Of<ILogger<ProcessAiAnalysisResultCommandHandler>>(), settings.Object,
            towerLocator: Mock.Of<IMissionTowerLocator>());

        await handler.Handle(new ProcessAiAnalysisResultCommand
        {
            RequestId = run.Id, MediaId = mediaEntity.Id, MissionId = mediaEntity.MissionId, Status = "Completed", ModelName = "server",
            CompletedAt = DateTime.UtcNow,
            Detections =
            [
                new DetectionDto
                {
                    Id = "d-1", CategoryCode = "bird_nest", ClassName = "bird_nest", Confidence = 0.9,
                    BoundingBox = new BoundingBoxDto { X = 0.1, Y = 0.1, Width = 0.2, Height = 0.2 }
                }
            ]
        }, CancellationToken.None);

        return saved.Should().ContainSingle().Subject;
    }
}

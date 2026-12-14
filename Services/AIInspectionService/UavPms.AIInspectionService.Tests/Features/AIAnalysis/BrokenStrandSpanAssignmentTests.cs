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
/// Lỗi đứt/bung sợi dây dẫn (BROKEN_STRAND) nằm trên dây nên gắn khoảng cột gần nhất của nhiệm vụ, không gắn cột;
/// lỗi khác vẫn gắn cột như cũ, và không tìm được khoảng cột thì quay về gắn cột.
/// </summary>
public class BrokenStrandSpanAssignmentTests
{
    private static readonly Point Capture = new(106.70, 10.77) { SRID = 4326 };

    [Fact]
    public async Task BrokenStrand_IsLinkedToNearestMissionSpan_NotTower()
    {
        var spanId = Guid.NewGuid();
        var missionId = Guid.NewGuid();
        var locator = new Mock<IMissionTowerLocator>();
        locator.Setup(x => x.NearestSpanAsync(missionId, Capture.Y, Capture.X, It.IsAny<CancellationToken>())).ReturnsAsync(spanId);

        var saved = await CompleteAsync(Media(missionId, towerId: Guid.NewGuid()), "BROKEN_STRAND", "broken_strand", locator.Object);

        saved.SpanId.Should().Be(spanId);
        saved.TowerId.Should().BeNull();
    }

    [Fact]
    public async Task BrokenStrand_WithoutSpanOnMission_FallsBackToTower()
    {
        var towerId = Guid.NewGuid();
        var locator = new Mock<IMissionTowerLocator>();
        locator.Setup(x => x.NearestSpanAsync(It.IsAny<Guid>(), It.IsAny<double>(), It.IsAny<double>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid?)null);

        var saved = await CompleteAsync(Media(Guid.NewGuid(), towerId), "BROKEN_STRAND", "broken_strand", locator.Object);

        saved.SpanId.Should().BeNull();
        saved.TowerId.Should().Be(towerId);
    }

    [Fact]
    public async Task TowerDefect_StaysOnTower_AndNeverLooksUpSpan()
    {
        var towerId = Guid.NewGuid();
        var locator = new Mock<IMissionTowerLocator>(MockBehavior.Strict);

        var saved = await CompleteAsync(Media(Guid.NewGuid(), towerId), "BROKEN_INSULATOR", "insulator_broken", locator.Object);

        saved.TowerId.Should().Be(towerId);
        saved.SpanId.Should().BeNull();
    }

    private static InspectionMedia Media(Guid missionId, Guid? towerId) => new()
    {
        Id = Guid.NewGuid(), MissionId = missionId, TowerId = towerId, FileUrl = "uav-media/s.jpg", MediaType = "Image",
        CaptureLocation = Capture
    };

    private static async Task<DetectedAnomaly> CompleteAsync(InspectionMedia mediaEntity, string categoryCode, string label, IMissionTowerLocator locator)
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
            .ReturnsAsync(new List<DefectCategory> { new() { Id = 7, CategoryCode = categoryCode, CategoryName = categoryCode } });
        var saved = new List<DetectedAnomaly>();
        var anomalies = new Mock<IAnomalyRepository>();
        anomalies.Setup(x => x.AddAsync(It.IsAny<DetectedAnomaly>())).Callback<DetectedAnomaly>(saved.Add).ReturnsAsync((DetectedAnomaly a) => a);
        var settings = new Mock<ISystemSettingService>();
        settings.Setup(x => x.GetAllAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(
            [new SystemSettingDto(Guid.NewGuid(), "AiLabel:" + label, categoryCode, null, "AI", "string", null)]);
        var handler = new ProcessAiAnalysisResultCommandHandler(runs.Object, media.Object, categories.Object, anomalies.Object,
            Mock.Of<IUnitOfWork>(), Mock.Of<IInspectionEvaluationClient>(), Mock.Of<IEventPublisher>(),
            Mock.Of<IGenericRepository<OutboxMessage>>(), Mock.Of<ILogger<ProcessAiAnalysisResultCommandHandler>>(), settings.Object,
            towerLocator: locator);

        await handler.Handle(new ProcessAiAnalysisResultCommand
        {
            RequestId = run.Id, MediaId = mediaEntity.Id, MissionId = mediaEntity.MissionId, Status = "Completed", ModelName = "server",
            CompletedAt = DateTime.UtcNow,
            Detections =
            [
                new DetectionDto
                {
                    Id = "d-1", CategoryCode = label, ClassName = label, Confidence = 0.9,
                    BoundingBox = new BoundingBoxDto { X = 0.1, Y = 0.1, Width = 0.2, Height = 0.2 }
                }
            ]
        }, CancellationToken.None);

        return saved.Should().ContainSingle().Subject;
    }
}

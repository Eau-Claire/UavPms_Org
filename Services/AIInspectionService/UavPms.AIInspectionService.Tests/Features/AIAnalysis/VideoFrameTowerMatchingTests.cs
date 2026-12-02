using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using NetTopologySuite.Geometries;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ProcessCallbackResults;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Enums;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.AIInspectionService.Infrastructure.Services;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Media;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// GPS theo từng frame video (chốt 02/12): lỗi AI trả về kèm FrameTimeSeconds được tra trong lộ trình GPS đọc từ phụ đề
/// video (InspectionMedia.GpsTrackJson) để lưu vị trí và tự gắn cột mục tiêu gần nhất của nhiệm vụ, không chờ ai duyệt.
/// Frame không có GPS gần đó thì để trống cột cho Analyst gắn tay.
/// </summary>
public class VideoFrameTowerMatchingTests
{
    private static readonly string Track = VideoGpsTrack.Serialize(
    [
        new GpsTrackPoint(0, 21.030120, 105.850340),
        new GpsTrackPoint(1, 21.030220, 105.850440),
        new GpsTrackPoint(2, 21.030320, 105.850540)
    ])!;

    [Fact]
    public async Task VideoDefect_GetsLocationFromFrameTime_AndNearestMissionTower()
    {
        var towerId = Guid.NewGuid();
        var fixture = new Fixture(Track);
        fixture.Locator.Setup(l => l.NearestTowerAsync(fixture.MissionId, It.IsAny<double>(), It.IsAny<double>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(towerId);

        await fixture.CompleteAsync(frameSeconds: 2.4);

        var anomaly = fixture.Saved.Should().ContainSingle().Subject;
        anomaly.Location!.Coordinate.Y.Should().BeApproximately(21.030320, 0.000001);
        anomaly.Location.Coordinate.X.Should().BeApproximately(105.850540, 0.000001);
        anomaly.TowerId.Should().Be(towerId);
        fixture.Locator.Verify(l => l.NearestTowerAsync(fixture.MissionId,
            It.Is<double>(lat => Math.Abs(lat - 21.030320) < 1e-6), It.Is<double>(lng => Math.Abs(lng - 105.850540) < 1e-6),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task FrameOutsideGpsTrack_LeavesTowerForAnalyst()
    {
        var fixture = new Fixture(Track);

        await fixture.CompleteAsync(frameSeconds: 40);

        var anomaly = fixture.Saved.Should().ContainSingle().Subject;
        anomaly.Location.Should().BeNull();
        anomaly.TowerId.Should().BeNull();
        fixture.Locator.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Locator_PicksNearestTargetOfTheMission_TieBreaksBySequence()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new ApplicationDbContext(options, Mock.Of<ICurrentUserServices>());
        var missionId = Guid.NewGuid();
        var outsider = Tower(21.030300, 105.850500);   // gần nhất nhưng không thuộc nhiệm vụ
        var near = Tower(21.031000, 105.850500);
        var twin = Tower(21.031000, 105.850500);
        var far = Tower(21.040000, 105.850500);
        db.Towers.AddRange(outsider, near, twin, far);
        db.MissionTargets.AddRange(
            new MissionTarget { Id = Guid.NewGuid(), MissionId = missionId, TowerId = far.Id, Sequence = 1 },
            new MissionTarget { Id = Guid.NewGuid(), MissionId = missionId, TowerId = twin.Id, Sequence = 3 },
            new MissionTarget { Id = Guid.NewGuid(), MissionId = missionId, TowerId = near.Id, Sequence = 2 });
        await db.SaveChangesAsync();
        var locator = new MissionTowerLocator(db);

        (await locator.NearestTowerAsync(missionId, 21.030320, 105.850540, CancellationToken.None)).Should().Be(near.Id);
        (await locator.NearestTowerAsync(Guid.NewGuid(), 21.030320, 105.850540, CancellationToken.None)).Should().BeNull();
    }

    private static Tower Tower(double lat, double lng) =>
        new() { Id = Guid.NewGuid(), RegionId = Guid.NewGuid(), TowerCode = $"T-{Guid.NewGuid():N}"[..8], Geom = new Point(lng, lat) { SRID = 4326 } };

    private sealed class Fixture
    {
        public readonly Guid MissionId = Guid.NewGuid();
        public readonly Mock<IMissionTowerLocator> Locator = new();
        public readonly List<DetectedAnomaly> Saved = new();
        private readonly Guid _mediaId = Guid.NewGuid();
        private readonly AIAnalysisRun _run;
        private readonly ProcessAiAnalysisResultCommandHandler _handler;

        public Fixture(string gpsTrackJson)
        {
            _run = new AIAnalysisRun
            {
                Id = Guid.NewGuid(), MediaId = _mediaId, RequestedBy = Guid.NewGuid(), ExecutionLocation = AIAnalysisRun.Cloud, Status = AIAnalysisStatus.Queued
            };
            var runs = new Mock<IGenericRepository<AIAnalysisRun>>();
            runs.Setup(x => x.GetByIdAsync(_run.Id, true, It.IsAny<CancellationToken>())).ReturnsAsync(_run);
            var media = new Mock<IInspectionMediaRepository>();
            media.Setup(x => x.GetByIdWithDetailsAsync(_mediaId)).ReturnsAsync(new InspectionMedia
            {
                Id = _mediaId, MissionId = MissionId, TowerId = null, FileUrl = "uav-media/DJI_0001.mp4", MediaType = "Video", GpsTrackJson = gpsTrackJson
            });
            var category = new DefectCategory { Id = 7, CategoryCode = "DB_BIRD_NEST", CategoryName = "Bird nest" };
            var categories = new Mock<IGenericRepository<DefectCategory>>();
            categories.Setup(x => x.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<DefectCategory, bool>>>(), false))
                .ReturnsAsync(new List<DefectCategory> { category });
            var anomalies = new Mock<IAnomalyRepository>();
            anomalies.Setup(x => x.AddAsync(It.IsAny<DetectedAnomaly>())).Callback<DetectedAnomaly>(Saved.Add).ReturnsAsync((DetectedAnomaly a) => a);
            var settings = new Mock<ISystemSettingService>();
            settings.Setup(x => x.GetAllAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(
            [
                new SystemSettingDto(Guid.NewGuid(), "AiLabel:bird_nest", "DB_BIRD_NEST", null, "AI", "string", null)
            ]);

            _handler = new ProcessAiAnalysisResultCommandHandler(runs.Object, media.Object, categories.Object, anomalies.Object,
                Mock.Of<IUnitOfWork>(), Mock.Of<IInspectionEvaluationClient>(), Mock.Of<IEventPublisher>(),
                Mock.Of<IGenericRepository<OutboxMessage>>(), Mock.Of<ILogger<ProcessAiAnalysisResultCommandHandler>>(), settings.Object,
                towerLocator: Locator.Object);
        }

        public Task CompleteAsync(double frameSeconds) => _handler.Handle(new ProcessAiAnalysisResultCommand
        {
            RequestId = _run.Id, MediaId = _mediaId, MissionId = MissionId, Status = "Completed", ModelName = "server",
            CompletedAt = DateTime.UtcNow,
            Detections =
            [
                new DetectionDto
                {
                    Id = "d-1", CategoryCode = "bird_nest", ClassName = "bird_nest", Confidence = 0.9, Timestamp = frameSeconds,
                    BoundingBox = new BoundingBoxDto { X = 0.1, Y = 0.1, Width = 0.2, Height = 0.2 }
                }
            ]
        }, CancellationToken.None);
    }
}

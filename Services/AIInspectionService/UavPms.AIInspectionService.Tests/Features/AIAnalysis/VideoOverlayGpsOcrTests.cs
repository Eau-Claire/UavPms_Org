using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ProcessCallbackResults;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Enums;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Media;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// Chốt 03/12 (Human Owner): video không có luồng phụ đề GPS nhưng camera in tọa độ lên hình (DJI Osmo Action 4:
/// 10° 50' 30.16" N 106° 48' 33.87" E ở góc dưới trái). Khi AI trả lỗi kèm ảnh frame, BE OCR ảnh frame của lỗi đó để lấy
/// vị trí rồi gắn cột mục tiêu gần nhất. Chỉ dùng khi không có GPS khác (GPS của AI, lộ trình phụ đề).
/// </summary>
public class VideoOverlayGpsOcrTests
{
    private const string FrameUrl = "uav-media/frames/m/run/120.jpg";

    [Theory]
    [InlineData("10° 50' 30.16\" N 106° 48' 33.87\" E", 10.841711, 106.809408)]
    [InlineData("ijt OSMO ACTION 4\n10° 50' 30.16\" N\n106° 48' 33.87\"", 10.841711, 106.809408)]   // OCR cả frame, mất chữ E
    [InlineData("| ___ 10° 50' 30.16\" N 106° 48' 33.87 E", 10.841711, 106.809408)]               // mất dấu "
    [InlineData("33° 51' 54.5\" S 151° 12' 34.2\" W", -33.865139, -151.209500)]
    [InlineData("10.841711, 106.809408", 10.841711, 106.809408)]
    public void ParsesOverlayCoordinates(string text, double lat, double lng)
    {
        OverlayGpsText.TryParse(text, out var latitude, out var longitude).Should().BeTrue();
        latitude.Should().BeApproximately(lat, 1e-6);
        longitude.Should().BeApproximately(lng, 1e-6);
    }

    [Theory]
    [InlineData("")]
    [InlineData("OSMO ACTION 4 12:30:45")]
    [InlineData("10° 75' 30.16\" N 106° 48' 33.87\" E")]   // phút >= 60
    [InlineData("95° 50' 30.16\" N 106° 48' 33.87\" E")]   // vĩ độ > 90
    [InlineData("0.000000, 0.000000")]
    public void RejectsNonCoordinates(string text)
    {
        OverlayGpsText.TryParse(text, out _, out _).Should().BeFalse();
    }

    [Fact]
    public async Task VideoWithoutGpsTrack_UsesOcrOfDefectFrame_AndNearestTower()
    {
        var towerId = Guid.NewGuid();
        var f = new Fixture(mediaType: "Video", gpsTrackJson: null);
        f.Reader.Setup(r => r.ReadAsync(FrameUrl, It.IsAny<CancellationToken>())).ReturnsAsync(new FrameGps(10.841711, 106.809408));
        f.Locator.Setup(l => l.NearestTowerAsync(f.MissionId, 10.841711, 106.809408, It.IsAny<CancellationToken>())).ReturnsAsync(towerId);

        await f.CompleteAsync(imageUrl: FrameUrl, frameSeconds: 4);

        var anomaly = f.Saved.Should().ContainSingle().Subject;
        anomaly.Location!.Coordinate.Y.Should().BeApproximately(10.841711, 1e-6);
        anomaly.Location.Coordinate.X.Should().BeApproximately(106.809408, 1e-6);
        anomaly.TowerId.Should().Be(towerId);
    }

    [Fact]
    public async Task OcrFindsNothing_LeavesTowerForAnalyst()
    {
        var f = new Fixture(mediaType: "Video", gpsTrackJson: null);
        f.Reader.Setup(r => r.ReadAsync(FrameUrl, It.IsAny<CancellationToken>())).ReturnsAsync((FrameGps?)null);

        await f.CompleteAsync(imageUrl: FrameUrl, frameSeconds: 4);

        var anomaly = f.Saved.Should().ContainSingle().Subject;
        anomaly.Location.Should().BeNull();
        anomaly.TowerId.Should().BeNull();
    }

    [Fact]
    public async Task GpsTrackCoversFrame_OcrIsNotNeeded()
    {
        var track = VideoGpsTrack.Serialize([new GpsTrackPoint(4, 21.03, 105.85)]);
        var f = new Fixture(mediaType: "Video", gpsTrackJson: track);

        await f.CompleteAsync(imageUrl: FrameUrl, frameSeconds: 4);

        f.Saved.Single().Location!.Coordinate.Y.Should().BeApproximately(21.03, 1e-6);
        f.Reader.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ImageMediaOrDefectWithoutFrameImage_IsNotOcred()
    {
        var image = new Fixture(mediaType: "Image", gpsTrackJson: null);
        await image.CompleteAsync(imageUrl: FrameUrl, frameSeconds: null);
        image.Reader.VerifyNoOtherCalls();

        var videoNoFrame = new Fixture(mediaType: "Video", gpsTrackJson: null);
        await videoNoFrame.CompleteAsync(imageUrl: null, frameSeconds: 4);   // ImageUrl rơi về file .mp4 của media
        videoNoFrame.Reader.VerifyNoOtherCalls();
    }

    private sealed class Fixture
    {
        public readonly Guid MissionId = Guid.NewGuid();
        public readonly Mock<IMissionTowerLocator> Locator = new();
        public readonly Mock<IFrameGpsReader> Reader = new();
        public readonly List<DetectedAnomaly> Saved = new();
        private readonly Guid _mediaId = Guid.NewGuid();
        private readonly AIAnalysisRun _run;
        private readonly ProcessAiAnalysisResultCommandHandler _handler;

        public Fixture(string mediaType, string? gpsTrackJson)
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
                Id = _mediaId, MissionId = MissionId, TowerId = null, MediaType = mediaType, GpsTrackJson = gpsTrackJson,
                FileUrl = mediaType == "Video" ? "uav-media/osmo.mp4" : "uav-media/photo.jpg"
            });
            var category = new DefectCategory { Id = 7, CategoryCode = "DB_FOREIGN_OBJECT", CategoryName = "Foreign object" };
            var categories = new Mock<IGenericRepository<DefectCategory>>();
            categories.Setup(x => x.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<DefectCategory, bool>>>(), false))
                .ReturnsAsync(new List<DefectCategory> { category });
            var anomalies = new Mock<IAnomalyRepository>();
            anomalies.Setup(x => x.AddAsync(It.IsAny<DetectedAnomaly>())).Callback<DetectedAnomaly>(Saved.Add).ReturnsAsync((DetectedAnomaly a) => a);
            var settings = new Mock<ISystemSettingService>();
            settings.Setup(x => x.GetAllAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(
            [
                new SystemSettingDto(Guid.NewGuid(), "AiLabel:foreign_object", "DB_FOREIGN_OBJECT", null, "AI", "string", null)
            ]);

            _handler = new ProcessAiAnalysisResultCommandHandler(runs.Object, media.Object, categories.Object, anomalies.Object,
                Mock.Of<IUnitOfWork>(), Mock.Of<IInspectionEvaluationClient>(), Mock.Of<IEventPublisher>(),
                Mock.Of<IGenericRepository<OutboxMessage>>(), Mock.Of<ILogger<ProcessAiAnalysisResultCommandHandler>>(), settings.Object,
                towerLocator: Locator.Object, frameGpsReader: Reader.Object);
        }

        public Task CompleteAsync(string? imageUrl, double? frameSeconds) => _handler.Handle(new ProcessAiAnalysisResultCommand
        {
            RequestId = _run.Id, MediaId = _mediaId, MissionId = MissionId, Status = "Completed", ModelName = "server",
            CompletedAt = DateTime.UtcNow,
            Detections =
            [
                new DetectionDto
                {
                    Id = "d-1", CategoryCode = "foreign_object", ClassName = "foreign_object", Confidence = 0.8, Timestamp = frameSeconds,
                    ImageUrl = imageUrl, BoundingBox = new BoundingBoxDto { X = 0.1, Y = 0.1, Width = 0.2, Height = 0.2 }
                }
            ]
        }, CancellationToken.None);
    }
}

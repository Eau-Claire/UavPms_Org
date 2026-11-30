using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ProcessCallbackResults;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.UploadStandaloneAnalysis;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Queries.GetMissionAiDetections;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Domain.Contracts;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Enums;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.AIInspectionService.Infrastructure.Repositories;
using UavPms.Shared.Contracts.Events;
using Xunit;
using UavPms.AIInspectionService.Tests.Common;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

public class AiInspectionPipelineTests
{
    [Fact]
    public async Task AiCallbackToMissionDetectionsPipeline_ShouldExposeVideoTimelineMetadata()
    {
        await using var context = CreateContext();
        var missionId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        var towerId = Guid.NewGuid();

        context.Missions.Add(new Mission
        {
            Id = missionId,
            MissionCode = "MIS-AI-001",
            Title = "AI inspection pipeline",
            Status = "InProgress",
            ManagerId = Guid.NewGuid()
        });

        context.InspectionMedia.Add(new InspectionMedia
        {
            Id = mediaId,
            MissionId = missionId,
            TowerId = towerId,
            MediaType = "Video",
            FileUrl = "https://storage.local/missions/mis-ai-001/video.mp4",
            CapturedAt = new DateTime(2026, 7, 21, 9, 0, 0, DateTimeKind.Utc)
        });

        context.DefectCategories.Add(new DefectCategory
        {
            Id = 1001,
            CategoryCode = "CI",
            CategoryName = "Broken Insulator",
            Description = "Broken or cracked insulator",
            SeverityWeight = 0.95,
            IsEmergencyClass = false
        });

        context.AIAnalysisRuns.Add(new AIAnalysisRun
        {
            Id = runId,
            RequestedBy = Guid.NewGuid(),
            MediaId = mediaId,
            ExecutionLocation = AIAnalysisRun.Cloud,
            AnalysisType = AnalysisType.DefectDetection,
            Status = AIAnalysisStatus.Processing,
            StartedAt = DateTime.UtcNow
        });

        await context.SaveChangesAsync();

        var callbackHandler = CreateCallbackHandler(context);

        var callbackResult = await callbackHandler.Handle(new ProcessAiAnalysisResultCommand
        {
            RequestId = runId,
            MediaId = mediaId,
            MissionId = missionId,
            Status = "Completed",
            ModelName = "RF-DETR",
            ModelVersion = "v1.0",
            ProcessingTimeMs = 1500,
            VideoMetadata = new VideoMetadataDto
            {
                Duration = 132.5,
                Fps = 30,
                Width = 1920,
                Height = 1080
            },
            Detections = new List<DetectionDto>
            {
                new()
                {
                    Id = "ai-det-360",
                    CategoryCode = "CI",
                    ClassName = "Broken Insulator",
                    Confidence = 0.94,
                    FrameIndex = 360,
                    Timestamp = 12.03,
                    ImageUrl = "https://storage.local/missions/mis-ai-001/frames/360.jpg",
                    CropUrl = "https://storage.local/missions/mis-ai-001/crops/ai-det-360.jpg",
                    Gps = new GpsDto { Lat = 10.762622, Lng = 106.660172 },
                    TowerId = "tower-42", // not a Guid -> falls back to the media tower
                    BoundingBox = new BoundingBoxDto
                    {
                        X = 0.1,
                        Y = 0.2,
                        Width = 0.3,
                        Height = 0.4
                    }
                }
            },
            CompletedAt = new DateTime(2026, 7, 21, 9, 5, 0, DateTimeKind.Utc)
        }, CancellationToken.None);

        callbackResult.SavedDetections.Should().Be(1);

        var storedRun = await context.AIAnalysisRuns.SingleAsync(r => r.Id == runId);
        storedRun.Status.Should().Be(AIAnalysisStatus.Completed);
        storedRun.ModelName.Should().Be("RF-DETR");
        storedRun.ModelVersion.Should().Be("v1.0");
        storedRun.CompletedAt.Should().Be(new DateTime(2026, 7, 21, 9, 5, 0, DateTimeKind.Utc));

        var storedAnomaly = await context.DetectedAnomalies.SingleAsync();
        storedAnomaly.AnalysisRunId.Should().Be(runId);
        storedAnomaly.Location.Should().NotBeNull();
        storedAnomaly.Location!.SRID.Should().Be(4326);
        storedAnomaly.Location.X.Should().Be(106.660172);
        storedAnomaly.Location.Y.Should().Be(10.762622);

        var queryHandler = new GetMissionAiDetectionsQueryHandler(
            new InspectionMediaRepository(context),
            new GenericRepository<Mission>(context),
            AccessPolicyStub.AllowAll());
        var mediaResults = await queryHandler.Handle(
            new GetMissionAiDetectionsQuery(missionId),
            CancellationToken.None);

        mediaResults.Should().HaveCount(1);
        var media = mediaResults[0];
        media.MediaType.Should().Be("Video");
        media.TowerId.Should().Be(towerId);
        media.AiSource.Should().Be("RF-DETR");
        media.VideoMetadata.Should().NotBeNull();
        media.VideoMetadata!.Duration.Should().Be(132.5);
        media.VideoMetadata.Fps.Should().Be(30);
        media.VideoMetadata.Width.Should().Be(1920);
        media.VideoMetadata.Height.Should().Be(1080);

        media.Detections.Should().HaveCount(1);
        var detection = media.Detections[0];
        detection.AiDetectionId.Should().Be("ai-det-360");
        detection.AnalysisRunId.Should().Be(runId);
        detection.AiSource.Should().Be("RF-DETR");
        detection.Class.Should().Be("Broken Insulator");
        detection.Confidence.Should().Be(0.94);
        detection.FrameIndex.Should().Be(360);
        detection.Timestamp.Should().Be(12.03);
        detection.ImageUrl.Should().Be("https://storage.local/missions/mis-ai-001/frames/360.jpg");
        detection.CropUrl.Should().Be("https://storage.local/missions/mis-ai-001/crops/ai-det-360.jpg");
        detection.Gps.Should().NotBeNull();
        detection.Gps!.Lat.Should().Be(10.762622);
        detection.Gps.Lng.Should().Be(106.660172);
        detection.TowerId.Should().Be(towerId);
        detection.BoundingBox.Should().NotBeNull();
        detection.BoundingBox!.X.Should().Be(0.1);
    }

    [Fact]
    public async Task EmergencyDefectDetection_ShouldSaveDetectionWithoutLegacyEmergencyAlert_InCloudFlow()
    {
        await using var context = CreateContext();
        var uavId = Guid.NewGuid();
        var missionId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        var runId = Guid.NewGuid();

        context.Uavs.Add(new Uav { Id = uavId, UavCode = "UAV-EMG-01", FlightStatus = "Flying" });
        context.Missions.Add(new Mission
        {
            Id = missionId,
            MissionCode = "MIS-EMG-001",
            Title = "Emergency defect inspection",
            Status = "InProgress",
            ManagerId = Guid.NewGuid(),
            UavId = uavId
        });
        context.InspectionMedia.Add(new InspectionMedia
        {
            Id = mediaId,
            MissionId = missionId,
            MediaType = "Image",
            FileUrl = "https://storage.local/missions/mis-emg-001/image.jpg",
            CapturedAt = DateTime.UtcNow
        });
        context.DefectCategories.Add(new DefectCategory
        {
            Id = 3001,
            CategoryCode = "WF",
            CategoryName = "Wildfire / Flashover",
            Description = "Fire or flashover near transmission line",
            SeverityWeight = 5.0,
            IsEmergencyClass = true
        });
        context.AIAnalysisRuns.Add(new AIAnalysisRun
        {
            Id = runId,
            RequestedBy = Guid.NewGuid(),
            MediaId = mediaId,
            ExecutionLocation = AIAnalysisRun.Cloud,
            AnalysisType = AnalysisType.DefectDetection,
            Status = AIAnalysisStatus.Processing,
            StartedAt = DateTime.UtcNow
        });
        await context.SaveChangesAsync();

        var callbackResult = await CreateCallbackHandler(context).Handle(new ProcessAiAnalysisResultCommand
        {
            RequestId = runId,
            MediaId = mediaId,
            MissionId = missionId,
            Status = "Completed",
            ModelName = "RF-DETR",
            Detections = new List<DetectionDto>
            {
                new()
                {
                    Id = "emg-det-1",
                    CategoryCode = "WF",
                    ClassName = "Wildfire / Flashover",
                    Confidence = 0.96,
                    BoundingBox = new BoundingBoxDto { X = 0.2, Y = 0.2, Width = 0.3, Height = 0.3 }
                }
            },
            CompletedAt = DateTime.UtcNow
        }, CancellationToken.None);

        callbackResult.SavedDetections.Should().Be(1);
        // Human Owner duyệt 29/11 (gỡ cảnh báo legacy bước 1, FR-013): không còn sinh EmergencyAlert mới.
        callbackResult.CreatedAlerts.Should().Be(0);

        var cloudAnomaly = await context.DetectedAnomalies.SingleAsync(a => a.AnalysisRunId == runId);
        (await context.EmergencyAlerts.AnyAsync(a => a.AnomalyId == cloudAnomaly.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task UploadToMission_ShouldSaveToMinioAndQueueOutboxJob_WithoutMockDetections()
    {
        await using var context = CreateContext();
        var userId = Guid.NewGuid();
        // Standalone đã bỏ: upload AI luôn gắn với một nhiệm vụ.
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-PIPE", ManagerId = userId, CreatedAt = DateTime.UtcNow };
        context.Missions.Add(mission);
        await context.SaveChangesAsync();
        var currentUser = new Mock<ICurrentUserServices>();
        currentUser.Setup(u => u.UserId).Returns(userId);

        var fileStorage = new Mock<IFileStorageService>();
        fileStorage
            .Setup(s => s.SaveImageAsync(It.IsAny<Stream>(), It.IsAny<string>()))
            .ReturnsAsync((Stream _, string fileName) => $"https://minio.local/uavpms-ai/images/2026/11/12/{fileName}");

        var handler = new UploadStandaloneAnalysisCommandHandler(
            new GenericRepository<Mission>(context),
            new GenericRepository<Tower>(context),
            new GenericRepository<InspectionMedia>(context),
            new GenericRepository<AIAnalysisRun>(context),
            fileStorage.Object,
            Mock.Of<IEventPublisher>(),
            currentUser.Object,
            AccessPolicyStub.AllowAll(),
            new UnitOfWork(context),
            Mock.Of<ILogger<UploadStandaloneAnalysisCommandHandler>>(),
            new GenericRepository<OutboxMessage>(context));

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("real-image-binary-payload"));
        var result = await handler.Handle(new UploadStandaloneAnalysisCommand
        {
            MissionId = mission.Id,
            Files = new[]
            {
                new UploadedFileInput
                {
                    Stream = stream,
                    FileName = "insulator_tower_01.jpg",
                    ContentType = "image/jpeg",
                    Length = stream.Length
                }
            },
            AnalysisType = "DefectDetection",
            PreferredModel = "RF-DETR",
            Notes = "Upload thật lên MinIO"
        }, CancellationToken.None);

        result.Status.Should().Be(AIAnalysisStatus.Queued.ToString());
        result.FilesCount.Should().Be(1);
        result.Detections.Should().BeEmpty();
        result.Runs.Should().ContainSingle();
        result.Runs[0].FileUrl.Should().Be("https://minio.local/uavpms-ai/images/2026/11/12/insulator_tower_01.jpg");

        fileStorage.Verify(s => s.SaveImageAsync(It.IsAny<Stream>(), "insulator_tower_01.jpg"), Times.Once);

        var savedMedia = await context.InspectionMedia.SingleAsync();
        savedMedia.FileUrl.Should().Be("https://minio.local/uavpms-ai/images/2026/11/12/insulator_tower_01.jpg");
        savedMedia.Checksum.Should().NotBeNullOrWhiteSpace();

        var savedRun = await context.AIAnalysisRuns.SingleAsync();
        savedRun.MediaId.Should().Be(savedMedia.Id);
        savedRun.Status.Should().Be(AIAnalysisStatus.Queued);
        savedRun.ModelName.Should().Be("RF-DETR");

        var outboxMsg = await context.OutboxMessages.SingleAsync();
        outboxMsg.MessageType.Should().Be(nameof(AIAnalysisRequestedEvent));
        outboxMsg.Payload.Should().Contain(savedRun.Id.ToString());
    }

    private static ProcessAiAnalysisResultCommandHandler CreateCallbackHandler(ApplicationDbContext context)
        => new(
            new GenericRepository<AIAnalysisRun>(context),
            new InspectionMediaRepository(context),
            new GenericRepository<DefectCategory>(context),
            new AnomalyRepository(context),
            new UnitOfWork(context),
            Mock.Of<IInspectionEvaluationClient>(c => c.EvaluateAsync(
                It.IsAny<DetectionEvaluationRequest>(),
                It.IsAny<CancellationToken>()) == Task.FromResult(new DetectionEvaluationResult(
                    "Medium",
                    "PlannedReview",
                    70,
                    false,
                    "Unit test evaluation"))),
            Mock.Of<IEventPublisher>(),
            new GenericRepository<OutboxMessage>(context),
            Mock.Of<ILogger<ProcessAiAnalysisResultCommandHandler>>(),
            new UavPms.AIInspectionService.Infrastructure.Services.SystemSettingService(
                context, Mock.Of<ILogger<UavPms.AIInspectionService.Infrastructure.Services.SystemSettingService>>()),
            new GenericRepository<EmergencyAlert>(context));

    private static ApplicationDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var currentUser = new Mock<ICurrentUserServices>();
        return new ApplicationDbContext(options, currentUser.Object);
    }

    [Fact]
    public async Task CloudReanalysis_ShouldSupersedeEarlierCloudDetections_PreserveReviewedOnes_AndAvoidDuplicateAlerts()
    {
        await using var context = CreateContext();
        var missionId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        var towerId = Guid.NewGuid();
        var run1Id = Guid.NewGuid();
        var run2Id = Guid.NewGuid();

        context.Missions.Add(new Mission
        {
            Id = missionId,
            MissionCode = "MIS-RE-001",
            Title = "Cloud reanalysis mission",
            Status = "InProgress",
            ManagerId = Guid.NewGuid()
        });

        context.InspectionMedia.Add(new InspectionMedia
        {
            Id = mediaId,
            MissionId = missionId,
            TowerId = towerId,
            MediaType = "Image",
            FileUrl = "https://storage.local/missions/mis-re-001/image.jpg",
            CapturedAt = DateTime.UtcNow
        });

        context.DefectCategories.AddRange(
            new DefectCategory
            {
                Id = 4001,
                CategoryCode = "WF",
                CategoryName = "Wildfire / Flashover",
                Description = "Emergency defect",
                SeverityWeight = 5.0,
                IsEmergencyClass = true
            },
            new DefectCategory
            {
                Id = 4002,
                CategoryCode = "CI",
                CategoryName = "Broken Insulator",
                Description = "Standard defect",
                SeverityWeight = 0.9,
                IsEmergencyClass = false
            });

        context.AIAnalysisRuns.Add(new AIAnalysisRun
        {
            Id = run1Id,
            RequestedBy = Guid.NewGuid(),
            MediaId = mediaId,
            ExecutionLocation = AIAnalysisRun.Cloud,
            AnalysisType = AnalysisType.DefectDetection,
            Status = AIAnalysisStatus.Processing,
            StartedAt = DateTime.UtcNow.AddMinutes(-10)
        });
        await context.SaveChangesAsync();

        var callbackHandler = CreateCallbackHandler(context);

        // First cloud run completes with 2 detections: 1 emergency (WF) and 1 normal (CI)
        var firstResult = await callbackHandler.Handle(new ProcessAiAnalysisResultCommand
        {
            RequestId = run1Id,
            MediaId = mediaId,
            MissionId = missionId,
            Status = "Completed",
            ModelName = "RF-DETR",
            Detections = new List<DetectionDto>
            {
                new()
                {
                    Id = "run1-wf",
                    CategoryCode = "WF",
                    Confidence = 0.92,
                    BoundingBox = new BoundingBoxDto { X = 0.1, Y = 0.1, Width = 0.2, Height = 0.2 }
                },
                new()
                {
                    Id = "run1-ci",
                    CategoryCode = "CI",
                    Confidence = 0.85,
                    BoundingBox = new BoundingBoxDto { X = 0.5, Y = 0.5, Width = 0.2, Height = 0.2 }
                }
            },
            CompletedAt = DateTime.UtcNow.AddMinutes(-9)
        }, CancellationToken.None);

        firstResult.SavedDetections.Should().Be(2);
        firstResult.CreatedAlerts.Should().Be(0); // FR-013: không sinh cảnh báo legacy

        var run1Anomalies = await context.DetectedAnomalies.Where(a => a.AnalysisRunId == run1Id).ToListAsync();
        var run1Wf = run1Anomalies.Single(a => a.CategoryId == 4001);
        var run1Ci = run1Anomalies.Single(a => a.CategoryId == 4002);

        // Analyst confirms the CI detection before reanalysis runs
        run1Ci.Confirm(Guid.NewGuid(), "Confirmed by analyst before reanalysis");
        await context.SaveChangesAsync();

        // Second cloud run (reanalysis) produces the same 2 boxes
        context.AIAnalysisRuns.Add(new AIAnalysisRun
        {
            Id = run2Id,
            RequestedBy = Guid.NewGuid(),
            MediaId = mediaId,
            ExecutionLocation = AIAnalysisRun.Cloud,
            AnalysisType = AnalysisType.DefectDetection,
            Status = AIAnalysisStatus.Processing,
            StartedAt = DateTime.UtcNow.AddMinutes(-1)
        });
        await context.SaveChangesAsync();

        var secondResult = await callbackHandler.Handle(new ProcessAiAnalysisResultCommand
        {
            RequestId = run2Id,
            MediaId = mediaId,
            MissionId = missionId,
            Status = "Completed",
            ModelName = "RF-DETR",
            Detections = new List<DetectionDto>
            {
                new()
                {
                    Id = "run2-wf",
                    CategoryCode = "WF",
                    Confidence = 0.95,
                    BoundingBox = new BoundingBoxDto { X = 0.1, Y = 0.1, Width = 0.2, Height = 0.2 }
                },
                new()
                {
                    Id = "run2-ci",
                    CategoryCode = "CI",
                    Confidence = 0.89,
                    BoundingBox = new BoundingBoxDto { X = 0.5, Y = 0.5, Width = 0.2, Height = 0.2 }
                }
            },
            CompletedAt = DateTime.UtcNow
        }, CancellationToken.None);

        // Only the awaiting-review WF detection is replaced; the already-Confirmed CI detection is preserved and not duplicated.
        secondResult.SavedDetections.Should().Be(1);
        secondResult.CreatedAlerts.Should().Be(0);

        var allAnomalies = await context.DetectedAnomalies.ToListAsync();
        allAnomalies.Should().HaveCount(3);

        var reloadedRun1Wf = allAnomalies.Single(a => a.Id == run1Wf.Id);
        var reloadedRun1Ci = allAnomalies.Single(a => a.Id == run1Ci.Id);
        var run2Wf = allAnomalies.Single(a => a.AnalysisRunId == run2Id);

        reloadedRun1Wf.SupersededById.Should().Be(run2Wf.Id);
        run2Wf.SupersededById.Should().BeNull();
        reloadedRun1Ci.SupersededById.Should().BeNull();
        reloadedRun1Ci.ValidationStatus.Should().Be(DetectedAnomaly.StatusConfirmed);

        // FR-013: không có cảnh báo legacy nào được tạo qua hai lượt phân tích.
        (await context.EmergencyAlerts.AnyAsync()).Should().BeFalse();

        // GET /api/v1/missions/{missionId}/ai-analysis/detections returns only the 2 active detections (SupersededById == null).
        var queryHandler = new GetMissionAiDetectionsQueryHandler(
            new InspectionMediaRepository(context),
            new GenericRepository<Mission>(context),
            AccessPolicyStub.AllowAll());
        var mediaDetections = await queryHandler.Handle(new GetMissionAiDetectionsQuery(missionId), CancellationToken.None);

        mediaDetections.Should().ContainSingle();
        mediaDetections[0].DetectionCount.Should().Be(2);
        mediaDetections[0].Detections.Select(d => d.Id).Should().BeEquivalentTo(new[] { run2Wf.Id, reloadedRun1Ci.Id });
    }
}

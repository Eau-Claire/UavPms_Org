using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.AIInspectionService.API.Controllers;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Application.Common.Utilities;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ProcessCallbackResults;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ReviewMissionAiDetection;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Queries.GetMissionAiDetections;
using UavPms.AIInspectionService.Application.Features.FieldReports;
using UavPms.AIInspectionService.Application.Features.MediaReview;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Domain.Contracts;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Enums;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.AIInspectionService.Infrastructure.Repositories;
using UavPms.AIInspectionService.Infrastructure.Services;
using UavPms.AIInspectionService.Tests.Common;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Interfaces;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// BE-REQ-210 Unit Tests (RED -> LOCK -> GREEN):
/// - FR-001: Hàm dùng chung AnomalySeverityRules.IsEmergency theo thứ tự ưu tiên, bỏ SeverityWeight >= 4
/// - FR-002: ProcessAiAnalysisResultCommandHandler bỏ gRPC RequiresImmediateAlert/Critical, giữ chấm điểm vào AnalystNotes
/// - FR-003: Review, ManualAnomaly, AnomaliesController, FieldReports, Mapper dùng chung quy tắc, xóa BoundingBoxCalculations.IsEmergencyClass
/// </summary>
public sealed class Be210EmergencyByCategoryUnitTests
{
    private static ApplicationDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options, Mock.Of<ICurrentUserServices>());
    }

    private static Mock<IGenericRepository<T>> CollectingRepo<T>(List<T> store) where T : class
    {
        var repo = new Mock<IGenericRepository<T>>();
        repo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<T, bool>>>(), It.IsAny<bool>()))
            .ReturnsAsync((Expression<Func<T, bool>> pred, bool _) => store.Where(pred.Compile()).ToList());
        repo.Setup(r => r.AddAsync(It.IsAny<T>()))
            .Callback<T>(store.Add)
            .ReturnsAsync((T item) => item);
        return repo;
    }

    private static Mock<ISystemSettingService> CreateDefaultSettingsMock()
    {
        var settings = new Mock<ISystemSettingService>();
        settings.Setup(s => s.GetIntAsync(SettingKeys.MaintenanceEmergencySlaDays, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        settings.Setup(s => s.GetIntAsync(SettingKeys.MaintenanceStandardSlaDays, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(7);
        settings.Setup(s => s.GetDoubleAsync(SettingKeys.DefectOtherEmergencyRiskScore, It.IsAny<double>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1.0);
        settings.Setup(s => s.GetDoubleAsync(SettingKeys.DefectOtherNormalRiskScore, It.IsAny<double>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0.6);
        return settings;
    }

    [Fact]
    public void FR001_AnomalySeverityRules_And_DetectedAnomaly_FollowPriorityOrder_IgnoreSeverityWeight()
    {
        // 1. OverrideSeverity thắng tất cả
        AnomalySeverityRules.IsEmergency(false, null, "Emergency").Should().BeTrue();
        AnomalySeverityRules.IsEmergency(false, null, "Critical").Should().BeTrue();
        AnomalySeverityRules.IsEmergency(false, null, "Critical Risk").Should().BeTrue();
        AnomalySeverityRules.IsEmergency(false, null, "Urgent").Should().BeTrue();
        AnomalySeverityRules.IsEmergency(true, "Emergency", "Normal").Should().BeFalse();
        AnomalySeverityRules.IsEmergency(true, "Emergency", "Low").Should().BeFalse();
        AnomalySeverityRules.IsEmergency(true, "Emergency", "Medium").Should().BeFalse();
        AnomalySeverityRules.IsEmergency(true, "Emergency", "High").Should().BeFalse();

        // 2. StoredSeverity (OTHER/thủ công/hiện trường) thắng Category.IsEmergencyClass
        AnomalySeverityRules.IsEmergency(false, "Emergency", null).Should().BeTrue();
        AnomalySeverityRules.IsEmergency(true, "Normal", null).Should().BeFalse();
        AnomalySeverityRules.IsEmergency(true, "Low", null).Should().BeFalse();

        // 3. Lỗi AI không có storedSeverity dùng Category.IsEmergencyClass
        AnomalySeverityRules.IsEmergency(true, null, null).Should().BeTrue();
        AnomalySeverityRules.IsEmergency(false, null, null).Should().BeFalse();
        AnomalySeverityRules.IsEmergency(null, null, null).Should().BeFalse();

        // 4. DetectedAnomaly.IsEmergencySeverity bỏ SeverityWeight >= 4
        var aiNormalHighWeight = new DetectedAnomaly
        {
            Category = new DefectCategory { CategoryCode = "BIRD_NEST", IsEmergencyClass = false, SeverityWeight = 5.0 }
        };
        aiNormalHighWeight.IsEmergencySeverity().Should().BeFalse();

        var aiEmergencyLowWeight = new DetectedAnomaly
        {
            Category = new DefectCategory { CategoryCode = "INSULATOR_CRACK", IsEmergencyClass = true, SeverityWeight = 0.2 }
        };
        aiEmergencyLowWeight.IsEmergencySeverity().Should().BeTrue();

        var otherEmergency = new DetectedAnomaly
        {
            Severity = DetectedAnomaly.SeverityEmergency,
            Category = new DefectCategory { CategoryCode = "OTHER", IsEmergencyClass = false, SeverityWeight = 0.2 }
        };
        otherEmergency.IsEmergencySeverity().Should().BeTrue();

        var manualNormalOnEmergencyCat = new DetectedAnomaly
        {
            Severity = DetectedAnomaly.SeverityNormal,
            Category = new DefectCategory { CategoryCode = "INSULATOR_CRACK", IsEmergencyClass = true, SeverityWeight = 5.0 }
        };
        manualNormalOnEmergencyCat.IsEmergencySeverity().Should().BeFalse();
    }

    [Fact]
    public async Task FR002_ProcessAiCallback_IgnoresGrpcCriticalAndRequiresImmediateAlert_KeepsAnalystNotes()
    {
        await using var context = CreateContext();
        var missionId = Guid.NewGuid();
        var mediaNormalId = Guid.NewGuid();
        var mediaEmergencyId = Guid.NewGuid();
        var runNormalId = Guid.NewGuid();
        var runEmergencyId = Guid.NewGuid();

        context.Missions.Add(new Mission
        {
            Id = missionId,
            MissionCode = "MS-210-AI",
            Title = "BE-210 callback test",
            Status = "InProgress",
            ManagerId = Guid.NewGuid()
        });
        context.InspectionMedia.AddRange(
            new InspectionMedia
            {
                Id = mediaNormalId,
                MissionId = missionId,
                MediaType = "Image",
                FileUrl = "https://minio.local/normal.jpg",
                CapturedAt = DateTime.UtcNow
            },
            new InspectionMedia
            {
                Id = mediaEmergencyId,
                MissionId = missionId,
                MediaType = "Image",
                FileUrl = "https://minio.local/emerg.jpg",
                CapturedAt = DateTime.UtcNow
            });
        context.DefectCategories.AddRange(
            new DefectCategory
            {
                Id = 1,
                CategoryCode = "BIRD_NEST",
                CategoryName = "Tổ chim",
                SeverityWeight = 5.0,
                IsEmergencyClass = false
            },
            new DefectCategory
            {
                Id = 2,
                CategoryCode = "BROKEN_WIRE",
                CategoryName = "Đứt sợi dây dẫn",
                SeverityWeight = 0.2,
                IsEmergencyClass = true
            });
        context.AIAnalysisRuns.AddRange(
            new AIAnalysisRun
            {
                Id = runNormalId,
                RequestedBy = Guid.NewGuid(),
                MediaId = mediaNormalId,
                ExecutionLocation = AIAnalysisRun.Cloud,
                AnalysisType = AnalysisType.DefectDetection,
                Status = AIAnalysisStatus.Processing,
                StartedAt = DateTime.UtcNow
            },
            new AIAnalysisRun
            {
                Id = runEmergencyId,
                RequestedBy = Guid.NewGuid(),
                MediaId = mediaEmergencyId,
                ExecutionLocation = AIAnalysisRun.Cloud,
                AnalysisType = AnalysisType.DefectDetection,
                Status = AIAnalysisStatus.Processing,
                StartedAt = DateTime.UtcNow
            });
        await context.SaveChangesAsync();

        var grpcClient = new Mock<IInspectionEvaluationClient>();
        grpcClient.Setup(c => c.EvaluateAsync(
                It.Is<DetectionEvaluationRequest>(r => r.CategoryCode == "BIRD_NEST"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DetectionEvaluationResult("Critical", "Critical Risk", 98, true, "High gRPC score"));
        grpcClient.Setup(c => c.EvaluateAsync(
                It.Is<DetectionEvaluationRequest>(r => r.CategoryCode == "BROKEN_WIRE"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DetectionEvaluationResult("Low", "Low", 12, false, "Low gRPC score"));

        var handler = new ProcessAiAnalysisResultCommandHandler(
            new GenericRepository<AIAnalysisRun>(context),
            new InspectionMediaRepository(context),
            new GenericRepository<DefectCategory>(context),
            new AnomalyRepository(context),
            new UnitOfWork(context),
            grpcClient.Object,
            Mock.Of<IEventPublisher>(),
            new GenericRepository<OutboxMessage>(context),
            Mock.Of<ILogger<ProcessAiAnalysisResultCommandHandler>>(),
            new SystemSettingService(context, Mock.Of<ILogger<SystemSettingService>>()),
            new GenericRepository<EmergencyAlert>(context));

        await handler.Handle(new ProcessAiAnalysisResultCommand
        {
            RequestId = runNormalId,
            MediaId = mediaNormalId,
            MissionId = missionId,
            Status = "Completed",
            Detections = new List<DetectionDto>
            {
                new()
                {
                    Id = "det-norm",
                    CategoryCode = "BIRD_NEST",
                    Confidence = 0.91,
                    BoundingBox = new BoundingBoxDto { X = 0.1, Y = 0.1, Width = 0.2, Height = 0.2 }
                }
            },
            CompletedAt = DateTime.UtcNow
        }, CancellationToken.None);

        await handler.Handle(new ProcessAiAnalysisResultCommand
        {
            RequestId = runEmergencyId,
            MediaId = mediaEmergencyId,
            MissionId = missionId,
            Status = "Completed",
            Detections = new List<DetectionDto>
            {
                new()
                {
                    Id = "det-emerg",
                    CategoryCode = "BROKEN_WIRE",
                    Confidence = 0.85,
                    BoundingBox = new BoundingBoxDto { X = 0.2, Y = 0.2, Width = 0.2, Height = 0.2 }
                }
            },
            CompletedAt = DateTime.UtcNow
        }, CancellationToken.None);

        var outboxEvents = await context.OutboxMessages
            .Where(m => m.MessageType == nameof(AiDetectionCompletedEvent))
            .Select(m => JsonSerializer.Deserialize<AiDetectionCompletedEvent>(m.Payload, (JsonSerializerOptions?)null)!)
            .ToListAsync();

        var normalEvt = outboxEvents.Single(e => e.CategoryCode == "BIRD_NEST");
        normalEvt.IsEmergencyClass.Should().BeFalse();
        normalEvt.Severity.Should().Be("Normal");

        var emergEvt = outboxEvents.Single(e => e.CategoryCode == "BROKEN_WIRE");
        emergEvt.IsEmergencyClass.Should().BeTrue();
        emergEvt.Severity.Should().Be("Emergency");

        var storedNormalAnomaly = await context.DetectedAnomalies.SingleAsync(a => a.AiDetectionId == "det-norm");
        storedNormalAnomaly.AnalystNotes.Should().Contain("AI evaluation:").And.Contain("High gRPC score");
    }

    [Fact]
    public async Task FR003_Review_ManualAnomaly_AnomaliesController_FieldReports_Mapper_And_DeadCodeRemoved()
    {
        // 1. ReviewMissionAiDetectionCommandHandler: IsEmergencyClass quyết định Priority + SLA
        var missionId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var regionId = Guid.NewGuid();
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = regionId, TowerCode = "T-210", IsActive = true };

        async Task<MaintenanceTicket> RunReviewAsync(DefectCategory cat, string? storedSeverity)
        {
            var anomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                MediaId = Guid.NewGuid(),
                Media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = missionId, TowerId = tower.Id },
                Tower = tower,
                TowerId = tower.Id,
                Severity = storedSeverity,
                ValidationStatus = DetectedAnomaly.StatusInReview,
                CategoryId = cat.Id,
                Category = cat
            };
            var anomalyRepo = new Mock<IAnomalyRepository>();
            anomalyRepo.Setup(r => r.GetByIdWithDetailAsync(anomaly.Id)).ReturnsAsync(anomaly);

            var missionRepo = new Mock<IGenericRepository<Mission>>();
            missionRepo.Setup(r => r.GetByIdAsync(missionId, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Mission { Id = missionId, ManagerId = managerId, MissionCode = "MS-210", RegionId = regionId });

            var tickets = new List<MaintenanceTicket>();
            var currentUser = new Mock<ICurrentUserServices>();
            currentUser.Setup(c => c.UserId).Returns(Guid.NewGuid());

            var handler = new ReviewMissionAiDetectionCommandHandler(
                anomalyRepo.Object,
                Mock.Of<IUnitOfWork>(),
                currentUser.Object,
                AccessPolicyStub.AllowAll(),
                CollectingRepo(new List<OutboxMessage>()).Object,
                Mock.Of<IEventPublisher>(),
                ticketRepository: CollectingRepo(tickets).Object,
                missionRepository: missionRepo.Object,
                systemSettingService: CreateDefaultSettingsMock().Object,
                notificationRepository: CollectingRepo(new List<Notification>()).Object);

            await handler.Handle(new ReviewMissionAiDetectionCommand
            {
                MissionId = missionId,
                DetectionId = anomaly.Id,
                Decision = "Confirmed"
            }, CancellationToken.None);

            return tickets.Single();
        }

        var normalCatHighWeight = new DefectCategory { Id = 10, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", IsEmergencyClass = false, SeverityWeight = 5.0 };
        var emergCatLowWeight = new DefectCategory { Id = 11, CategoryCode = "FLASHOVER", CategoryName = "Sứ phóng điện", IsEmergencyClass = true, SeverityWeight = 0.2 };
        var otherCat = new DefectCategory { Id = 12, CategoryCode = "OTHER", CategoryName = "Khác", IsEmergencyClass = false, SeverityWeight = 0.6 };

        var ticketAiNormal = await RunReviewAsync(normalCatHighWeight, null);
        ticketAiNormal.Priority.Should().NotBe(MaintenanceTicket.PriorityEmergency);
        (ticketAiNormal.DueDate!.Value - ticketAiNormal.CreatedAt).TotalDays.Should().BeApproximately(7, 0.01);

        var ticketAiEmerg = await RunReviewAsync(emergCatLowWeight, null);
        ticketAiEmerg.Priority.Should().Be(MaintenanceTicket.PriorityEmergency);
        (ticketAiEmerg.DueDate!.Value - ticketAiEmerg.CreatedAt).TotalDays.Should().BeApproximately(1, 0.01);

        var ticketOtherEmerg = await RunReviewAsync(otherCat, DetectedAnomaly.SeverityEmergency);
        ticketOtherEmerg.Priority.Should().Be(MaintenanceTicket.PriorityEmergency);
        (ticketOtherEmerg.DueDate!.Value - ticketOtherEmerg.CreatedAt).TotalDays.Should().BeApproximately(1, 0.01);

        // 2. CreateManualAnomalyCommandHandler: mức chọn storedSeverity thắng Category.IsEmergencyClass
        async Task<MaintenanceTicket> RunManualAsync(DefectCategory cat, string chosenSeverity)
        {
            var mediaId = Guid.NewGuid();
            var mission = new Mission { Id = missionId, ManagerId = managerId, MissionCode = "MS-MAN", Status = "InProgress", RegionId = regionId };
            var media = new InspectionMedia { Id = mediaId, MissionId = missionId, MediaType = "Image", FileUrl = "https://minio.local/m.jpg", ReviewStatus = "Pending" };

            var missionRepo = new Mock<IGenericRepository<Mission>>();
            missionRepo.Setup(r => r.GetByIdAsync(missionId, false, It.IsAny<CancellationToken>())).ReturnsAsync(mission);

            var mediaRepo = new Mock<IGenericRepository<InspectionMedia>>();
            mediaRepo.Setup(r => r.GetByIdAsync(mediaId, true, It.IsAny<CancellationToken>())).ReturnsAsync(media);

            var towerRepo = new Mock<IGenericRepository<Tower>>();
            towerRepo.Setup(r => r.GetByIdAsync(tower.Id, false, It.IsAny<CancellationToken>())).ReturnsAsync(tower);

            var catRepo = new Mock<IGenericRepository<DefectCategory>>();
            catRepo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<DefectCategory, bool>>>(), false))
                .ReturnsAsync(new List<DefectCategory> { cat });

            var tickets = new List<MaintenanceTicket>();
            var currentUser = new Mock<ICurrentUserServices>();
            currentUser.Setup(c => c.UserId).Returns(Guid.NewGuid());

            var handler = new CreateManualAnomalyCommandHandler(
                missionRepo.Object,
                mediaRepo.Object,
                Mock.Of<IAnomalyRepository>(),
                towerRepo.Object,
                Mock.Of<IGenericRepository<Span>>(),
                Mock.Of<IGenericRepository<TransmissionLine>>(),
                catRepo.Object,
                CollectingRepo(tickets).Object,
                Mock.Of<IUserRepository>(),
                CollectingRepo(new List<Notification>()).Object,
                CollectingRepo(new List<OutboxMessage>()).Object,
                currentUser.Object,
                AccessPolicyStub.AllowAll(),
                CreateDefaultSettingsMock().Object,
                Mock.Of<IUnitOfWork>());

            await handler.Handle(new CreateManualAnomalyCommand(
                missionId, mediaId, "Tower", tower.Id, null, cat.CategoryCode, chosenSeverity, "Lỗi kiểm tra thủ công dài hơn 10 ký tự"), CancellationToken.None);

            return tickets.Single();
        }

        var manualNormalOnEmergCat = await RunManualAsync(emergCatLowWeight, "Normal");
        manualNormalOnEmergCat.Priority.Should().NotBe(MaintenanceTicket.PriorityEmergency);
        (manualNormalOnEmergCat.DueDate!.Value - manualNormalOnEmergCat.CreatedAt).TotalDays.Should().BeApproximately(7, 0.01);

        var manualEmergOnNormalCat = await RunManualAsync(normalCatHighWeight, "Emergency");
        manualEmergOnNormalCat.Priority.Should().Be(MaintenanceTicket.PriorityEmergency);
        (manualEmergOnNormalCat.DueDate!.Value - manualEmergOnNormalCat.CreatedAt).TotalDays.Should().BeApproximately(1, 0.01);

        // 3. AnomaliesController.GetAnomalyById: isEmergency không bị đánh lừa bởi SeverityWeight = 5.0
        var controllerAnomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(),
            BoundingBox = "{}",
            ValidationStatus = DetectedAnomaly.StatusInReview,
            Category = normalCatHighWeight
        };
        var ctrlRepo = new Mock<IAnomalyRepository>();
        ctrlRepo.Setup(r => r.GetByIdWithDetailAsync(controllerAnomaly.Id)).ReturnsAsync(controllerAnomaly);
        var ctrl = new AnomaliesController(ctrlRepo.Object, Mock.Of<ISender>(), AccessPolicyStub.AllowAll());
        var ctrlResult = Assert.IsType<OkObjectResult>(await ctrl.GetAnomalyById(controllerAnomaly.Id));
        var ctrlBody = Assert.IsType<ApiResponse>(ctrlResult.Value);
        using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(ctrlBody.Data)))
        {
            doc.RootElement.GetProperty("isEmergency").GetBoolean().Should().BeFalse();
            doc.RootElement.GetProperty("priority").GetString().Should().Be(MaintenanceTicket.PriorityHigh);
        }

        // 4. GetFieldReportsQueryHandler: fallback Severity dùng IsEmergencySeverity (không dùng SeverityWeight >= 4)
        var frAnomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(),
            TargetAssetType = DetectedAnomaly.AssetTypeTower,
            TowerId = tower.Id,
            Tower = tower,
            CategoryId = normalCatHighWeight.Id,
            Category = normalCatHighWeight,
            Severity = null,
            ValidationStatus = DetectedAnomaly.StatusInReview,
            ReportedById = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow
        };
        var frRepo = new Mock<IAnomalyRepository>();
        frRepo.Setup(r => r.GetFieldReportsPagedAsync(
                It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<int>(), It.IsAny<int>(),
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((new[] { frAnomaly }, 1));
        var adminUser = new Mock<ICurrentUserServices>();
        adminUser.SetupGet(u => u.Roles).Returns(new[] { UserRoles.SystemAdmin });
        var frHandler = new GetFieldReportsQueryHandler(frRepo.Object, Mock.Of<IGenericRepository<UserGeographicScope>>(), adminUser.Object);
        var frPage = await frHandler.Handle(new GetFieldReportsQuery(), CancellationToken.None);
        frPage.Items.Single().Severity.Should().Be(FieldReportRules.SeverityNormal);

        // 5. MissionAiDetectionMapper.MapDetection: OTHER Emergency -> IsEmergencyClass = true
        var mapperOther = new DetectedAnomaly
        {
            Id = Guid.NewGuid(),
            Severity = DetectedAnomaly.SeverityEmergency,
            Category = otherCat,
            BoundingBox = "{}"
        };
        MissionAiDetectionMapper.MapDetection(mapperOther).IsEmergencyClass.Should().BeTrue();

        // 6. Dead code BoundingBoxCalculations.IsEmergencyClass phải bị xóa
        typeof(BoundingBoxCalculations).GetMethod("IsEmergencyClass").Should().BeNull();
    }
}

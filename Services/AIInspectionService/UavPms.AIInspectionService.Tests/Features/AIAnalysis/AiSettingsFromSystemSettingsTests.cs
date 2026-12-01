using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Grpc;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.AIInspectionService.Infrastructure.Services;
using UavPms.Grpc.InspectionEvaluation;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Settings;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// P1-4: ngưỡng chấm Ai:* Admin chỉnh trên System Settings phải tới được InspectionEvaluationService (gửi kèm request gRPC),
/// và AIInspectionService đọc setting không qua cache RAM 60 giây (Ops ghi DB, không xóa được cache của service này).
/// </summary>
public class AiSettingsFromSystemSettingsTests
{
    [Fact]
    public async Task EvaluationRequest_CarriesThresholdsFromSystemSettings()
    {
        EvaluateDetectionRequest? sent = null;
        var grpc = new Mock<InspectionEvaluation.InspectionEvaluationClient>();
        grpc.Setup(c => c.EvaluateDetectionAsync(It.IsAny<EvaluateDetectionRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Callback<EvaluateDetectionRequest, Metadata, DateTime?, CancellationToken>((r, _, _, _) => sent = r)
            .Returns(new AsyncUnaryCall<EvaluateDetectionResponse>(
                Task.FromResult(new EvaluateDetectionResponse { Severity = "Critical", RiskLevel = "ImmediateAction" }),
                Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { }));
        var settings = new Mock<ISystemSettingService>();
        settings.Setup(s => s.GetAiEvaluationSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiEvaluationSettingsDto(0.7, 50, 40, 30, 40, 60));
        var client = new GrpcInspectionEvaluationClient(grpc.Object, Mock.Of<ILogger<GrpcInspectionEvaluationClient>>(), settings.Object);

        await client.EvaluateAsync(new DetectionEvaluationRequest("RUST", "Rust", 0.9, false, Guid.NewGuid(), Guid.NewGuid(), "d1"), CancellationToken.None);

        sent!.Thresholds.Should().NotBeNull();
        sent.Thresholds.EmergencyConfidenceThreshold.Should().Be(0.7);
        sent.Thresholds.CriticalScoreThreshold.Should().Be(50);
        sent.Thresholds.HighScoreThreshold.Should().Be(40);
        sent.Thresholds.MediumScoreThreshold.Should().Be(30);
        sent.Thresholds.EmergencyWeight.Should().Be(40);
        sent.Thresholds.MaxConfidenceWeight.Should().Be(60);
    }

    [Fact]
    public async Task SettingChangedByOperationsService_IsReadImmediately()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new ApplicationDbContext(options, Mock.Of<ICurrentUserServices>());
        db.SystemSettings.Add(new SystemSetting { Id = Guid.NewGuid(), Key = SettingKeys.AiCriticalScoreThreshold, Value = "90" });
        await db.SaveChangesAsync();
        var service = new SystemSettingService(db, Mock.Of<ILogger<SystemSettingService>>());
        (await service.GetAiEvaluationSettingsAsync()).CriticalScoreThreshold.Should().Be(90);

        await using (var other = new ApplicationDbContext(options, Mock.Of<ICurrentUserServices>()))
        {
            (await other.SystemSettings.SingleAsync(s => s.Key == SettingKeys.AiCriticalScoreThreshold)).Value = "60";
            await other.SaveChangesAsync();
        }

        (await service.GetAiEvaluationSettingsAsync()).CriticalScoreThreshold.Should().Be(60);
    }
}

using Microsoft.Extensions.Options;
using UavPms.AIInspectionService.Application.Common.Options;
using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.AIInspectionService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Settings;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>Checks live Ai:* configuration without the old gRPC transport.</summary>
public class AiSettingsFromSystemSettingsTests
{
    [Fact]
    public async Task Evaluation_UsesFreshThresholdsFromSystemSettings()
    {
        var settings = new Mock<ISystemSettingService>();
        settings.SetupSequence(s => s.GetAiEvaluationSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiEvaluationSettingsDto(0.7, 50, 40, 30, 40, 60))
            .ReturnsAsync(new AiEvaluationSettingsDto(0.8, 95, 75, 50, 45, 55));
        var evaluator = new LocalInspectionEvaluationClient(
            Options.Create(new EvaluationThresholdOptions()), Mock.Of<ILogger<LocalInspectionEvaluationClient>>(), settings.Object);
        var request = new DetectionEvaluationRequest("RUST", "Rust", 0.9, true, Guid.NewGuid(), Guid.NewGuid(), "d1");

        var first = await evaluator.EvaluateAsync(request, CancellationToken.None);
        var second = await evaluator.EvaluateAsync(request, CancellationToken.None);

        first.PriorityScore.Should().Be(94);
        first.Severity.Should().Be("Critical");
        first.RiskLevel.Should().Be("ImmediateAction");
        first.RequiresImmediateAlert.Should().BeTrue();
        second.PriorityScore.Should().Be(95);
        second.Severity.Should().Be("Critical");
        settings.Verify(s => s.GetAiEvaluationSettingsAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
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

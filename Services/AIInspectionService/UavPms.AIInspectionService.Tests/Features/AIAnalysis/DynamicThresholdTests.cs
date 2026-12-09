using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using UavPms.AIInspectionService.Application.Common.Options;
using UavPms.AIInspectionService.Infrastructure.Services;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Settings;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

public class DynamicThresholdTests
{
    [Fact]
    public async Task ThresholdsFromSystemSettings_OverrideStaticOptions()
    {
        var response = await Evaluate(new AiEvaluationSettingsDto(0.8, 50, 40, 30, 45, 55));

        response.Severity.Should().Be("Critical");
        response.PriorityScore.Should().Be(52);
    }

    [Fact]
    public async Task MissingOrInvalidThresholds_FallBackToStaticOptions()
    {
        (await Evaluate(null)).Severity.Should().Be("Medium");
        (await Evaluate(new AiEvaluationSettingsDto(1.5, 50, 40, 30, 45, 55))).Severity.Should().Be("Medium");
    }

    private static Task<DetectionEvaluationResult> Evaluate(AiEvaluationSettingsDto? thresholds)
    {
        Mock<ISystemSettingService>? settings = null;
        if (thresholds is not null)
        {
            settings = new Mock<ISystemSettingService>();
            settings.Setup(s => s.GetAiEvaluationSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(thresholds);
        }
        var evaluator = new LocalInspectionEvaluationClient(
            Options.Create(new EvaluationThresholdOptions()),
            Mock.Of<ILogger<LocalInspectionEvaluationClient>>(), settings?.Object);
        var request = new DetectionEvaluationRequest("RUST_01", "", 0.95, false, null, Guid.Empty, "det-dyn");
        return evaluator.EvaluateAsync(request, CancellationToken.None);
    }
}
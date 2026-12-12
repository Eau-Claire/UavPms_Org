using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UavPms.AIInspectionService.Application.Common.Options;
using UavPms.AIInspectionService.Application.Common.Utilities;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Queries.GetMissionAiDetections;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// BE-REQ-228 FR-007/FR-008/FR-009: AI vẫn chấm điểm/Severity như cũ nhưng không còn cờ cảnh báo khẩn tức thì
/// và không còn phần sót EmergencyAlert (entity/enum/DTO/khoá cấu hình).
/// </summary>
[Trait("Spec", "BE-REQ-228")]
public class Be228EmergencyAlertRemovalTests
{
    [Fact]
    [Trait("Req", "FR-007")]
    public async Task FR007_Evaluation_KeepsSeverityAndScore_WithoutImmediateAlertFlag()
    {
        var client = new LocalInspectionEvaluationClient(Options.Create(new EvaluationThresholdOptions()),
            NullLogger<LocalInspectionEvaluationClient>.Instance);

        var result = await client.EvaluateAsync(
            new DetectionEvaluationRequest("FIRE_01", "", 0.95, true, null, Guid.Empty, "det-1"), CancellationToken.None);

        result.Severity.Should().Be("Critical");
        result.RiskLevel.Should().Be("ImmediateAction");
        result.PriorityScore.Should().Be(97);
        typeof(DetectionEvaluationResult).GetProperty("RequiresImmediateAlert").Should().BeNull();
        typeof(DetectionEvaluationEngine.EvaluationResult).GetProperty("RequiresImmediateAlert").Should().BeNull();
        typeof(EvaluationThresholdOptions).GetProperty("EmergencyConfidenceThreshold").Should().BeNull();
    }

    [Fact]
    [Trait("Req", "FR-008")]
    public void FR008_NoEmergencyAlertTypesOrDtoFields()
    {
        typeof(DetectedAnomaly).Assembly.GetTypes().Select(t => t.Name)
            .Should().NotContain(n => n.StartsWith("EmergencyAlert", StringComparison.Ordinal));
        typeof(MissionAiDetectionDto).Assembly.GetTypes()
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Select(p => p.Name).Should().NotContain("EmergencyAlertId");
        typeof(UserRoles).Assembly.GetTypes().Select(t => t.Name).Should().NotContain("EmergencyAlertStatus");
    }

    [Fact]
    [Trait("Req", "FR-009")]
    public void FR009_ImmediateAlertSettingKey_IsRemoved_SeverityKeysKept()
    {
        var keys = typeof(SettingKeys).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => f.GetValue(null) as string).ToList();
        keys.Should().NotContain("Ai:EmergencyConfidenceThreshold");
        keys.Should().Contain("Ai:EmergencyWeight").And.Contain("Maintenance:EmergencySlaDays")
            .And.Contain("Reminder:EmergencyReviewMinutes");
    }
}

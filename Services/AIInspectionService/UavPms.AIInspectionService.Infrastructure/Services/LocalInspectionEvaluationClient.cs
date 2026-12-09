using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UavPms.AIInspectionService.Application.Common.Options;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Application.Common.Utilities;
using UavPms.Shared.Contracts.Interfaces;

namespace UavPms.AIInspectionService.Infrastructure.Services;

public sealed class LocalInspectionEvaluationClient(
    IOptions<EvaluationThresholdOptions> options,
    ILogger<LocalInspectionEvaluationClient> logger,
    ISystemSettingService? systemSettingService = null) : IInspectionEvaluationClient
{
    public async Task<DetectionEvaluationResult> EvaluateAsync(
        DetectionEvaluationRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var thresholds = await ResolveThresholdsAsync(cancellationToken);
        var result = DetectionEvaluationEngine.Evaluate(
            request.CategoryCode, request.Confidence, request.IsEmergencyClass, thresholds);
        return new DetectionEvaluationResult(
            result.Severity.ToString(), result.RiskLevel.ToString(), result.PriorityScore,
            result.RequiresImmediateAlert, result.Reason);
    }

    private async Task<EvaluationThresholdOptions> ResolveThresholdsAsync(CancellationToken cancellationToken)
    {
        if (systemSettingService is null)
            return options.Value;

        var settings = await systemSettingService.GetAiEvaluationSettingsAsync(cancellationToken);
        var candidate = new EvaluationThresholdOptions
        {
            EmergencyConfidenceThreshold = settings.EmergencyConfidenceThreshold,
            CriticalScoreThreshold = settings.CriticalScoreThreshold,
            HighScoreThreshold = settings.HighScoreThreshold,
            MediumScoreThreshold = settings.MediumScoreThreshold,
            EmergencyWeight = settings.EmergencyWeight,
            MaxConfidenceWeight = settings.MaxConfidenceWeight
        };
        if (Validator.TryValidateObject(candidate, new ValidationContext(candidate), null, validateAllProperties: true))
            return candidate;

        logger.LogWarning("Ignoring out-of-range AI evaluation thresholds; using configured defaults.");
        return options.Value;
    }
}

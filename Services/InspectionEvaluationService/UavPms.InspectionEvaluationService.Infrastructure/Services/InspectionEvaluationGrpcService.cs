using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UavPms.Grpc.InspectionEvaluation;
using UavPms.InspectionEvaluationService.Application.Common.Options;
using UavPms.InspectionEvaluationService.Application.Common.Utilities;

namespace UavPms.InspectionEvaluationService.Infrastructure.Services;

public class InspectionEvaluationGrpcService : InspectionEvaluation.InspectionEvaluationBase
{
    private readonly EvaluationThresholdOptions _options;
    private readonly ILogger<InspectionEvaluationGrpcService> _logger;

    public InspectionEvaluationGrpcService(
        IOptions<EvaluationThresholdOptions> options,
        ILogger<InspectionEvaluationGrpcService> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public override Task<EvaluateDetectionResponse> EvaluateDetection(
        EvaluateDetectionRequest request,
        ServerCallContext context)
    {
        var result = DetectionEvaluationEngine.Evaluate(
            request.CategoryCode,
            request.Confidence,
            request.IsEmergencyClass,
            ThresholdsFor(request));

        _logger.LogInformation(
            "Evaluated detection {DetectionId}: Category={CategoryCode}, Confidence={Confidence:P1}, Severity={Severity}, Risk={RiskLevel}, Score={PriorityScore}",
            request.DetectionId,
            request.CategoryCode,
            request.Confidence,
            result.Severity,
            result.RiskLevel,
            result.PriorityScore);

        return Task.FromResult(new EvaluateDetectionResponse
        {
            Severity = result.Severity.ToString(),
            RiskLevel = result.RiskLevel.ToString(),
            PriorityScore = result.PriorityScore,
            RequiresImmediateAlert = result.RequiresImmediateAlert,
            Reason = result.Reason
        });
    }

    /// <summary>
    /// Ngưỡng Ai:* do AIInspectionService gửi kèm (đọc SystemSettings) được ưu tiên để Admin chỉnh là có hiệu lực ngay;
    /// không gửi hoặc ngoài khoảng hợp lệ thì dùng cấu hình tĩnh, tránh chấm sai vì một giá trị nhập nhầm.
    /// </summary>
    private EvaluationThresholdOptions ThresholdsFor(EvaluateDetectionRequest request)
    {
        var t = request.Thresholds;
        if (t == null)
            return _options;

        var candidate = new EvaluationThresholdOptions
        {
            EmergencyConfidenceThreshold = t.EmergencyConfidenceThreshold,
            CriticalScoreThreshold = t.CriticalScoreThreshold,
            HighScoreThreshold = t.HighScoreThreshold,
            MediumScoreThreshold = t.MediumScoreThreshold,
            EmergencyWeight = t.EmergencyWeight,
            MaxConfidenceWeight = t.MaxConfidenceWeight
        };
        var context = new ValidationContext(candidate);
        if (Validator.TryValidateObject(candidate, context, null, validateAllProperties: true))
            return candidate;

        _logger.LogWarning("Ignoring out-of-range evaluation thresholds from request {DetectionId}; using configured defaults.", request.DetectionId);
        return _options;
    }
}
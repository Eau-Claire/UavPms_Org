using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using UavPms.Grpc.InspectionEvaluation;
using UavPms.InspectionEvaluationService.Application.Common.Options;
using UavPms.InspectionEvaluationService.Infrastructure.Services;
using Xunit;

namespace UavPms.InspectionEvaluationService.Tests;

/// <summary>
/// P1-4: ngưỡng Ai:* Admin chỉnh trên System Settings đi kèm request (AIInspectionService đọc DB) và được dùng thay cấu hình
/// tĩnh; ngưỡng không hợp lệ (ngoài khoảng) bị bỏ qua để không chấm sai.
/// </summary>
public class DynamicThresholdTests
{
    private readonly InspectionEvaluationGrpcService _service =
        new(Options.Create(new EvaluationThresholdOptions()), Mock.Of<ILogger<InspectionEvaluationGrpcService>>());

    [Fact]
    public async Task ThresholdsInRequest_OverrideStaticOptions()
    {
        // Mặc định (Critical ≥ 90) điểm 52 chỉ là Medium; Admin hạ Critical xuống 50 thì phải là Critical.
        var response = await _service.EvaluateDetection(Request(new EvaluationThresholds
        {
            EmergencyConfidenceThreshold = 0.8, CriticalScoreThreshold = 50, HighScoreThreshold = 40,
            MediumScoreThreshold = 30, EmergencyWeight = 45, MaxConfidenceWeight = 55
        }), null!);

        response.Severity.Should().Be("Critical");
        response.PriorityScore.Should().Be(52);
    }

    [Fact]
    public async Task MissingOrInvalidThresholds_FallBackToStaticOptions()
    {
        (await _service.EvaluateDetection(Request(null), null!)).Severity.Should().Be("Medium");

        var invalid = new EvaluationThresholds
        {
            EmergencyConfidenceThreshold = 1.5, CriticalScoreThreshold = 50, HighScoreThreshold = 40,
            MediumScoreThreshold = 30, EmergencyWeight = 45, MaxConfidenceWeight = 55
        };
        (await _service.EvaluateDetection(Request(invalid), null!)).Severity.Should().Be("Medium");
    }

    private static EvaluateDetectionRequest Request(EvaluationThresholds? thresholds) => new()
    {
        DetectionId = "det-dyn", CategoryCode = "RUST_01", Confidence = 0.95, IsEmergencyClass = false,
        Thresholds = thresholds
    };
}

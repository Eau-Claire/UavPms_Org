using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Application.Common.Options;
using UavPms.AIInspectionService.Infrastructure.Services;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

public class LocalInspectionEvaluationScoringTests
{
    private readonly Mock<ILogger<LocalInspectionEvaluationClient>> _loggerMock;
    private readonly LocalInspectionEvaluationClient _service;

    public LocalInspectionEvaluationScoringTests()
    {
        _loggerMock = new Mock<ILogger<LocalInspectionEvaluationClient>>();
        var options = Options.Create(new EvaluationThresholdOptions());
        _service = new LocalInspectionEvaluationClient(options, _loggerMock.Object);
    }

    [Fact]
    public async Task EvaluateDetection_EmergencyClassWithHighConfidence_ReturnsCriticalSeverityAndImmediateAction()
    {
        // Arrange
        var request = new DetectionEvaluationRequest("FIRE_01", "", 0.95f, true, null, Guid.Empty, "det-1");

        // Act
        var response = await _service.EvaluateAsync(request, CancellationToken.None);

        // Assert
        response.Should().NotBeNull();
        response.Severity.Should().Be("Critical");
        response.RiskLevel.Should().Be("ImmediateAction");
        response.PriorityScore.Should().Be(97);
        response.RequiresImmediateAlert.Should().BeTrue();
        response.Reason.Should().Contain("Emergency category FIRE_01 exceeded confidence threshold");
    }

    [Fact]
    public async Task EvaluateDetection_NonEmergencyClassWithLowConfidence_ReturnsLowSeverityAndMonitor()
    {
        // Arrange
        var request = new DetectionEvaluationRequest("RUST_01", "", 0.30f, false, null, Guid.Empty, "det-2");

        // Act
        var response = await _service.EvaluateAsync(request, CancellationToken.None);

        // Assert
        response.Should().NotBeNull();
        response.Severity.Should().Be("Low");
        response.RiskLevel.Should().Be("Monitor");
        response.PriorityScore.Should().Be(17);
        response.RequiresImmediateAlert.Should().BeFalse();
        response.Reason.Should().Contain("Category RUST_01 evaluated with confidence");
    }
}

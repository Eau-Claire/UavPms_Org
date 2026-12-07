using FluentAssertions;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Media;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.MediaReview;

/// <summary>
/// BE-REQ-205 Unit Tests: hàm đồng bộ ValidationStatus legacy duy nhất (Q2),
/// quy tắc trạng thái Mission cho phép Analyst thao tác (7b), và quy tắc media cha Video cho cắt frame (Q4).
/// </summary>
public class Be205AnalystMediaRulesUnitTests
{
    [Theory]
    [InlineData(InspectionMediaStates.AiQueued, InspectionMediaStates.ReviewPending, "PendingReview")]
    [InlineData(InspectionMediaStates.AiProcessing, InspectionMediaStates.ReviewPending, "Processing")]
    [InlineData(InspectionMediaStates.AiCompleted, InspectionMediaStates.ReviewPending, "Completed")]
    [InlineData(InspectionMediaStates.AiFailed, InspectionMediaStates.ReviewPending, "Failed")]
    [InlineData(InspectionMediaStates.AiSkipped, InspectionMediaStates.ReviewPending, "Skipped")]
    [InlineData(InspectionMediaStates.AiCompleted, InspectionMediaStates.ReviewClean, "Clean")]
    [InlineData(InspectionMediaStates.AiFailed, InspectionMediaStates.ReviewClean, "Clean")]
    [InlineData(InspectionMediaStates.AiSkipped, InspectionMediaStates.ReviewHasAnomalies, "HasAnomalies")]
    [InlineData(InspectionMediaStates.AiCompleted, InspectionMediaStates.ReviewHasAnomalies, "HasAnomalies")]
    public void FR001_Q2_SyncLegacyValidationStatus_MapsSingleSourceConsistently(
        string aiStatus, string reviewStatus, string expectedLegacy)
    {
        InspectionMediaStates.SyncLegacyValidationStatus(aiStatus, reviewStatus).Should().Be(expectedLegacy);
    }

    [Theory]
    [InlineData("InProgress")]
    [InlineData("Suspended")]
    [InlineData("Completed")]
    public void Decision7b_ValidateMissionStatusForAnalyst_AllowsInProgressSuspendedAndCompleted(string status)
    {
        InspectionMediaStates.ValidateMissionStatusForAnalyst(status).Should().BeNull();
    }

    [Fact]
    public void Decision7b_ValidateMissionStatusForAnalyst_BlocksCancelledAndPreFlightStatuses()
    {
        var cancelled = InspectionMediaStates.ValidateMissionStatusForAnalyst("Cancelled");
        cancelled.Should().NotBeNull();
        cancelled!.Value.ErrorCode.Should().Be(ConflictErrorCodes.MissionCancelled);

        foreach (var preFlight in new[] { "Draft", "PendingAcceptance", "Postponed", "Confirmed", "Ready" })
        {
            var err = InspectionMediaStates.ValidateMissionStatusForAnalyst(preFlight);
            err.Should().NotBeNull($"mission status '{preFlight}' must be rejected");
            err!.Value.ErrorCode.Should().Be("INVALID_MISSION_STATE");
        }
    }

    [Fact]
    public void Q4_ValidateCapturedFrameParent_RequiresVideoSourceNotManualFrameAndValidTimestamp()
    {
        InspectionMediaStates.ValidateCapturedFrameParent("Video", "UavFlight", 12.5, 60.0).Should().BeNull();

        var fromImage = InspectionMediaStates.ValidateCapturedFrameParent("Image", "UavFlight", 0, null);
        fromImage.Should().NotBeNull();
        fromImage!.Value.ErrorCode.Should().Be("PARENT_MEDIA_NOT_VIDEO");

        var fromChildFrame = InspectionMediaStates.ValidateCapturedFrameParent("Image", "ManualFrame", 5, null);
        fromChildFrame.Should().NotBeNull();
        fromChildFrame!.Value.ErrorCode.Should().Be("PARENT_MEDIA_NOT_VIDEO");

        var negativeTs = InspectionMediaStates.ValidateCapturedFrameParent("Video", "UavFlight", -0.5, 60.0);
        negativeTs.Should().NotBeNull();
        negativeTs!.Value.ErrorCode.Should().Be("INVALID_TIMESTAMP");

        var pastEndTs = InspectionMediaStates.ValidateCapturedFrameParent("Video", "UavFlight", 61.0, 60.0);
        pastEndTs.Should().NotBeNull();
        pastEndTs!.Value.ErrorCode.Should().Be("INVALID_TIMESTAMP");
    }
}

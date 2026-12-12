using FluentAssertions;
using UavPms.OperationsService.Application.Features.Projects;

namespace UavPms.OperationsService.Tests.Features.Projects;

/// <summary>
/// BE-REQ-226 FR-004/FR-005: luật "đoạn cột liền nhau" thuần, xét trên thứ tự (SequenceOrder) các cột đang hoạt động của tuyến.
/// </summary>
[Trait("Spec", "BE-REQ-226")]
public sealed class Be226ContiguousTowerRuleUnitTests
{
    private static readonly int[] FullLine = [1, 2, 3, 4, 5];

    [Theory]
    [Trait("Req", "FR-004")]
    [InlineData(new[] { 3 })]
    [InlineData(new[] { 2, 3, 4 })]
    [InlineData(new[] { 4, 2, 3 })]
    [InlineData(new[] { 1, 2, 3, 4, 5 })]
    public void FR004_ContiguousSelection_IsAccepted(int[] selected) =>
        ProjectRules.IsContiguousOnLine(selected, FullLine).Should().BeTrue();

    [Theory]
    [Trait("Req", "FR-004")]
    [InlineData(new[] { 1, 3 })]
    [InlineData(new[] { 2, 5 })]
    [InlineData(new int[0])]
    [InlineData(new[] { 2, 2 })]
    [InlineData(new[] { 5, 6 })]
    public void FR004_GapEmptyDuplicateOrOffLine_IsRejected(int[] selected) =>
        ProjectRules.IsContiguousOnLine(selected, FullLine).Should().BeFalse();

    [Fact]
    [Trait("Req", "FR-004")]
    public void FR004_InactiveTowerInMiddle_DoesNotBreakContiguity()
    {
        // Cột thứ tự 3 ngừng hoạt động nên không nằm trong danh sách cột hoạt động của tuyến.
        int[] activeLine = [1, 2, 4, 5];

        ProjectRules.IsContiguousOnLine([2, 4], activeLine).Should().BeTrue();
        ProjectRules.IsContiguousOnLine([1, 4], activeLine).Should().BeFalse();
        ProjectRules.IsContiguousOnLine([3], activeLine).Should().BeFalse("cột ngừng hoạt động không được chọn");
    }
}

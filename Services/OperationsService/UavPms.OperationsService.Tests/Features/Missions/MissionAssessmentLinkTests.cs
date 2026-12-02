using FluentAssertions;
using Moq;
using UavPms.OperationsService.Application.Features.Missions.Queries.GetMissionDetails;
using UavPms.OperationsService.Application.Features.Missions.Queries.GetMyMissions;
using UavPms.OperationsService.Application.Features.Missions.Queries.ListMissions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Domain.Interfaces.Services;

namespace UavPms.OperationsService.Tests.Features.Missions;

/// <summary>
/// Bug FE 02/12: GET /missions/{id} (và danh sách) không trả hồ sơ đánh giá liên kết dù Missions.PreMissionAssessmentId
/// đã lưu, nên màn chi tiết báo "Không có hồ sơ đánh giá liên kết". DTO phải mang preMissionAssessmentId và mã
/// PMA-XXXXXXXX (cùng công thức với API hồ sơ đánh giá); nhiệm vụ không có hồ sơ (vd. đã hủy) trả null.
/// </summary>
public class MissionAssessmentLinkTests
{
    private static readonly Guid AssessmentId = Guid.Parse("3f2a9c1e-0000-4000-8000-000000000001");

    [Fact]
    public async Task Details_ReturnsLinkedAssessmentIdAndCode()
    {
        var mission = Mission(AssessmentId);
        var repository = new Mock<IMissionRepository>();
        repository.Setup(r => r.GetMissionDetailsByIdAsync(mission.Id)).ReturnsAsync(mission);

        var dto = await new GetMissionDetailsQueryHandler(repository.Object).Handle(new GetMissionDetailsQuery(mission.Id), CancellationToken.None);

        dto.PreMissionAssessmentId.Should().Be(AssessmentId);
        dto.PreMissionAssessmentCode.Should().Be("PMA-3F2A9C1E");
    }

    [Fact]
    public async Task Details_WithoutAssessment_ReturnsNulls()
    {
        var mission = Mission(null);
        var repository = new Mock<IMissionRepository>();
        repository.Setup(r => r.GetMissionDetailsByIdAsync(mission.Id)).ReturnsAsync(mission);

        var dto = await new GetMissionDetailsQueryHandler(repository.Object).Handle(new GetMissionDetailsQuery(mission.Id), CancellationToken.None);

        dto.PreMissionAssessmentId.Should().BeNull();
        dto.PreMissionAssessmentCode.Should().BeNull();
    }

    [Fact]
    public async Task ListAndMyMissions_ReturnLinkedAssessment()
    {
        var mission = Mission(AssessmentId);
        var userId = Guid.NewGuid();
        var repository = new Mock<IMissionRepository>();
        repository.Setup(r => r.GetMissionsPagedAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(),
                It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<string?>()))
            .ReturnsAsync((new List<Mission> { mission }, 1));
        repository.Setup(r => r.GetMissionsByAssignedUserAsync(userId)).ReturnsAsync(new List<Mission> { mission });
        var user = new Mock<ICurrentUserServices>();
        user.Setup(u => u.UserId).Returns(userId);

        var page = await new ListMissionsQueryHandler(repository.Object).Handle(new ListMissionsQuery(1, 20, null, null), CancellationToken.None);
        var mine = await new GetMyMissionsQueryHandler(repository.Object, user.Object).Handle(new GetMyMissionsQuery(), CancellationToken.None);

        page.Items.Single().PreMissionAssessmentCode.Should().Be("PMA-3F2A9C1E");
        mine.Single().PreMissionAssessmentId.Should().Be(AssessmentId);
    }

    private static Mission Mission(Guid? assessmentId) => new()
    {
        Id = Guid.NewGuid(), MissionCode = "MS-PMA-1", Title = "Linked", Status = MissionStatus.Confirmed, PreMissionAssessmentId = assessmentId
    };
}

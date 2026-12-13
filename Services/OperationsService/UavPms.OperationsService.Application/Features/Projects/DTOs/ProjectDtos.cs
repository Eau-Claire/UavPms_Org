using UavPms.OperationsService.Application.Common.DTOs;

namespace UavPms.OperationsService.Application.Features.Projects.DTOs;

public record CreateInspectionProjectRequest(
    string ProjectCode,
    string Name,
    string? Description,
    Guid RegionId,
    DateTime StartDate,
    DateTime EndDate,
    IReadOnlyList<Guid>? TransmissionLineIds = null);

/// <summary>TransmissionLineIds null = giữ tập tuyến hiện tại; dự án Active chỉ được thêm tuyến (BE-REQ-230 FR-002).</summary>
public record UpdateInspectionProjectRequest(
    string ProjectCode,
    string Name,
    string? Description,
    Guid RegionId,
    DateTime StartDate,
    DateTime EndDate,
    IReadOnlyList<Guid>? TransmissionLineIds = null);

public record CompleteInspectionProjectRequest(string? EarlyCloseReason = null);

public record CancelInspectionProjectRequest(string? Reason = null);

/// <summary>BE-REQ-228 FR-003: tiến độ dự án chỉ theo nhiệm vụ; MissionProgressPercent null khi chưa có nhiệm vụ đủ điều kiện.</summary>
public abstract record ProjectProgressDto
{
    public int CompletedMissionCount { get; init; }
    public int EligibleMissionCount { get; init; }
    public int CancelledMissionCount { get; init; }
    public int DraftMissionCount { get; init; }
    public double? MissionProgressPercent { get; init; }
    public bool CanComplete { get; init; }
    public bool RequiresScopeReductionReason { get; init; }
}

public record InspectionProjectDto(
    Guid Id,
    string ProjectCode,
    string Name,
    string? Description,
    Guid RegionId,
    string? RegionName,
    IReadOnlyList<ProjectLineDto> TransmissionLines,
    Guid ManagerId,
    string? ManagerName,
    string Status,
    DateTime StartDate,
    DateTime EndDate,
    string? EarlyCloseReason,
    DateTime? ClosedAt,
    Guid? ClosedById,
    int TowerCount,
    int ActiveMissionCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt) : ProjectProgressDto;

/// <summary>Tuyến của dự án (BE-REQ-230 FR-006).</summary>
public record ProjectLineDto(Guid Id, string LineCode, string Name);

public record ProjectTowerDto(
    Guid TowerId,
    string TowerCode,
    Guid? TransmissionLineId,
    string? TransmissionLineCode,
    int SequenceOrder,
    string? TowerType);

public record ProjectMissionSummaryDto(
    Guid Id,
    string MissionCode,
    string Title,
    string Status,
    DateTime? PlannedStart,
    DateTime? PlannedEnd,
    DateTime CreatedAt);

public record InspectionProjectDetailDto(
    Guid Id,
    string ProjectCode,
    string Name,
    string? Description,
    Guid RegionId,
    string? RegionName,
    IReadOnlyList<ProjectLineDto> TransmissionLines,
    Guid ManagerId,
    string? ManagerName,
    string Status,
    DateTime StartDate,
    DateTime EndDate,
    string? EarlyCloseReason,
    DateTime? ClosedAt,
    Guid? ClosedById,
    int TowerCount,
    int ActiveMissionCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<ProjectTowerDto> Towers,
    IReadOnlyList<ProjectMissionSummaryDto> Missions) : ProjectProgressDto;

public record PaginatedProjectsResponse(
    List<InspectionProjectDto> Items,
    PaginationMetaData Pagination);

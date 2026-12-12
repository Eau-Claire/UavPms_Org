using UavPms.OperationsService.Application.Common.DTOs;

namespace UavPms.OperationsService.Application.Features.Projects.DTOs;

public record CreateInspectionProjectRequest(
    string ProjectCode,
    string Name,
    string? Description,
    Guid RegionId,
    DateTime StartDate,
    DateTime EndDate,
    IReadOnlyCollection<Guid>? TransmissionLineIds = null,
    IReadOnlyCollection<Guid>? TowerIds = null);

public record UpdateInspectionProjectRequest(
    string ProjectCode,
    string Name,
    string? Description,
    Guid RegionId,
    DateTime StartDate,
    DateTime EndDate);

public record UpdateProjectTowersRequest(
    IReadOnlyCollection<Guid>? TransmissionLineIds = null,
    IReadOnlyCollection<Guid>? TowerIds = null);

public record CompleteInspectionProjectRequest(string? EarlyCloseReason = null);

public record CancelInspectionProjectRequest(string? Reason = null);

public abstract record ProjectProgressDto
{
    public string ProgressBasis { get; init; } = "tower";
    public int? CompletedMissionCount { get; init; }
    public int? EligibleMissionCount { get; init; }
    public int? CancelledMissionCount { get; init; }
    public int? DraftMissionCount { get; init; }
    public double? MissionProgressPercent { get; init; }
    public bool? CanComplete { get; init; }
    public bool? RequiresScopeReductionReason { get; init; }
}

public record InspectionProjectDto(
    Guid Id,
    string ProjectCode,
    string Name,
    string? Description,
    Guid RegionId,
    string? RegionName,
    Guid ManagerId,
    string? ManagerName,
    string Status,
    DateTime StartDate,
    DateTime EndDate,
    string? EarlyCloseReason,
    DateTime? ClosedAt,
    Guid? ClosedById,
    int TotalScopeTowerCount,
    int InspectedTowerCount,
    double ProgressPercent,
    int ActiveMissionCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt) : ProjectProgressDto;

public record ProjectTowerDto(
    Guid TowerId,
    string TowerCode,
    Guid? TransmissionLineId,
    string? TransmissionLineCode,
    int SequenceOrder,
    string? TowerType,
    bool IsInspected,
    DateTime? LastConfirmedAt);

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
    Guid ManagerId,
    string? ManagerName,
    string Status,
    DateTime StartDate,
    DateTime EndDate,
    string? EarlyCloseReason,
    DateTime? ClosedAt,
    Guid? ClosedById,
    int TotalScopeTowerCount,
    int InspectedTowerCount,
    double ProgressPercent,
    int ActiveMissionCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<ProjectTowerDto> Towers,
    IReadOnlyList<ProjectMissionSummaryDto> Missions) : ProjectProgressDto;

public record ProjectMakeupTowerDto(
    Guid TowerId,
    string TowerCode,
    Guid? TransmissionLineId,
    string? TransmissionLineCode,
    int SequenceOrder,
    string? TowerType,
    string LastStatus,
    string? LastSkippedReason,
    string? LastSkippedMissionCode,
    DateTime? LastSkippedAt,
    DateTime CreatedAt);

public record PaginatedProjectsResponse(
    List<InspectionProjectDto> Items,
    PaginationMetaData Pagination);

public record PaginatedMakeupTowersResponse(
    List<ProjectMakeupTowerDto> Items,
    PaginationMetaData Pagination);

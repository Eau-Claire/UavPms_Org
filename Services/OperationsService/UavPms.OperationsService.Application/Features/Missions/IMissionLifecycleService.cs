using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Events;

namespace UavPms.OperationsService.Application.Features.Missions;

public record MissionAssignmentItemRequest(Guid UserId, string? Role = null, bool? IsRequired = true);

public record Mf01Assignment(Guid UserId, string AssignmentRole, bool IsRequired = true);

public interface IMissionLifecycleService
{
    Task<IReadOnlyList<Tower>> ResolveScopeAsync(Guid missionId, string boundaryWkt, CancellationToken ct);
    Task ConfirmAssetsAsync(Guid missionId, string boundaryWkt, IReadOnlyCollection<Guid> towerIds, CancellationToken ct);
    Task<MissionAssignment> AssignAsync(Guid missionId, Mf01Assignment request, CancellationToken ct);
    Task RemoveAssignmentAsync(Guid missionId, Guid assignmentId, CancellationToken ct);
    Task AssignDroneAsync(Guid missionId, Guid droneId, CancellationToken ct);
    /// <summary>FR-007: check-in bắt buộc GPS hữu hạn trong bán kính cột mục tiêu đầu tiên.</summary>
    Task<MissionCheckIn> CheckInAsync(Guid missionId, double? latitude, double? longitude, CancellationToken ct);
    Task<MissionAssignment> AcceptAssignmentAsync(Guid missionId, CancellationToken ct);
    Task<MissionAssignment> PostponeAssignmentAsync(Guid missionId, string reason, CancellationToken ct);
    Task StartAsync(Guid missionId, CancellationToken ct);
    /// <summary>UC-MF03-04: đánh dấu cột mục tiêu Inspected/Skipped khi nhiệm vụ đang bay.</summary>
    Task<UavPms.OperationsService.Application.Features.Missions.DTOs.MissionTargetProgressDto> RecordTargetProgressAsync(Guid missionId, Guid towerId, string status, string? skipReason, CancellationToken ct);
    Task CompleteAsync(Guid missionId, CancellationToken ct);

    // MF02 Realtime Lifecycle Methods
    Task<Mission> ConfirmMissionAsync(Guid missionId, string? reason, CancellationToken ct);
    Task<Mission> SuspendMissionAsync(Guid missionId, string reason, CancellationToken ct);
    Task<Mission> ResumeMissionAsync(Guid missionId, string? reason, CancellationToken ct);
    Task<Mission> PostponeMissionAsync(Guid missionId, string reason, CancellationToken ct);
    Task<RescheduledMission> RescheduleAsync(Guid missionId, DateTime plannedStart, DateTime plannedEnd, CancellationToken ct);
    Task<Mission> CancelMissionAsync(Guid missionId, string? reason, CancellationToken ct);
    Task RemindMissionAsync(Guid missionId, string? reason, CancellationToken ct);
    Task<MissionAssignment> ReassignAsync(Guid missionId, Guid? assignmentId, Guid newUserId, string? role, string? reason, CancellationToken ct);
    Task<MissionAssignment> ReassignAsync(Guid missionId, ReassignAssignmentRequest request, CancellationToken ct = default);
    Task<MissionCommunicationLogDto> AddCommunicationAsync(Guid missionId, string message, CancellationToken ct);
    Task<IReadOnlyList<MissionCommunicationLogDto>> GetCommunicationsAsync(Guid missionId, CancellationToken ct);

    // MF02 Linear Workflow & Extended APIs
    Task<IReadOnlyList<UavPms.OperationsService.Application.Features.Missions.DTOs.MissionDetectionDto>> GetMissionDetectionsAsync(Guid missionId, string? status, string? mediaType, bool? isEmergency, CancellationToken ct);
    Task<UavPms.OperationsService.Application.Features.Missions.DTOs.ReviewDetectionResultDto> ReviewDetectionAsync(Guid missionId, Guid detectionId, UavPms.OperationsService.Application.Features.Missions.DTOs.ReviewDetectionRequest request, CancellationToken ct);
    Task<IReadOnlyList<UavPms.OperationsService.Application.Features.Missions.DTOs.MissionMaintenanceTaskDto>> GetMissionMaintenanceTasksAsync(Guid missionId, CancellationToken ct);
    Task<IReadOnlyList<UavPms.OperationsService.Application.Features.Missions.DTOs.MissionActivityDto>> GetActivitiesAsync(Guid missionId, CancellationToken ct);
    Task<UavPms.OperationsService.Application.Features.Missions.DTOs.MissionActivityDto> AddActivityAsync(Guid missionId, UavPms.OperationsService.Application.Features.Missions.DTOs.CreateMissionActivityRequest request, CancellationToken ct);
    Task<UavPms.OperationsService.Application.Features.Missions.DTOs.MissionAssignmentsOverviewDto> GetAssignmentsOverviewAsync(Guid missionId, CancellationToken ct);

    // MF03 Field Execution, Flight Logs & Incident Reports
    Task<MissionFlightLog> UploadFlightLogAsync(Guid missionId, UavPms.OperationsService.Application.Features.Missions.DTOs.UploadFlightLogRequest request, CancellationToken ct);
    Task<IReadOnlyList<MissionFlightLog>> GetFlightLogsAsync(Guid missionId, CancellationToken ct);
    Task<IncidentReport> SubmitIncidentReportAsync(Guid missionId, UavPms.OperationsService.Application.Features.Missions.DTOs.SubmitIncidentReportRequest request, CancellationToken ct);
    Task<IReadOnlyList<IncidentReport>> GetIncidentReportsAsync(Guid missionId, CancellationToken ct);

    // MF02 Mission Priority & Scheduling Rules
    Task<Mission> UpdatePriorityAsync(Guid missionId, UpdateMissionPriorityRequest request, CancellationToken ct);
    Task<CheckResourceConflictsResponse> CheckResourceConflictsAsync(CheckResourceConflictsRequest request, CancellationToken ct);
}

public sealed record RescheduledMission(
    Guid Id, Guid PreMissionAssessmentId, string Status,
    DateTime PlannedStart, DateTime PlannedEnd, DateTime ConfirmationDeadline);

public record UpdateMissionPriorityRequest(
    MissionPriority Priority,
    InspectionObjective? Objective = null,
    IReadOnlyList<string>? PriorityDefects = null,
    string? EmergencyReason = null);

public record CheckResourceConflictsRequest(
    DateTime StartAt,
    DateTime EndAt,
    IReadOnlyList<Guid>? UserIds = null,
    IReadOnlyList<Guid>? DroneIds = null,
    Guid? ExcludeMissionId = null);

public record ResourceConflictItemDto(
    string ResourceType,
    Guid ResourceId,
    string? ResourceName,
    Guid ConflictingMissionId,
    string ConflictingMissionCode,
    string ConflictingMissionTitle,
    DateTime ConflictStart,
    DateTime ConflictEnd,
    MissionPriority ConflictingMissionPriority);

public record ResourceAvailabilityWarningDto(
    Guid ResourceId,
    string ResourceType,
    string ResourceName,
    string WarningType,
    string Message);

public record CheckResourceConflictsResponse(
    bool HasConflict,
    IReadOnlyList<ResourceConflictItemDto> Conflicts,
    IReadOnlyList<ResourceAvailabilityWarningDto> Warnings);

public record ReassignAssignmentRequest(
    Guid? AssignmentId,
    Guid NewUserId,
    string? Role = null,
    string? Reason = null);

using MediatR;
using UavPms.OperationsService.Application.Features.Missions.DTOs;
using UavPms.OperationsService.Application.Features.Assessments;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Domain.Interfaces.Services;

namespace UavPms.OperationsService.Application.Features.Missions.Queries.GetMyMissions;

public class GetMyMissionsQueryHandler : IRequestHandler<GetMyMissionsQuery, List<MissionDto>>
{
    private readonly IMissionRepository _missionRepository;
    private readonly ICurrentUserServices _currentUserServices;

    public GetMyMissionsQueryHandler(
        IMissionRepository missionRepository,
        ICurrentUserServices currentUserServices)
    {
        _missionRepository = missionRepository;
        _currentUserServices = currentUserServices;
    }
    
    public async Task<List<MissionDto>> Handle(GetMyMissionsQuery request, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUserServices.UserId;
        if (currentUserId == Guid.Empty)
        {
            return new List<MissionDto>();
        }

        var items = await _missionRepository.GetMissionsByAssignedUserAsync(currentUserId);
        
        return items.Select(mission => new MissionDto
        {
            Id = mission.Id,
            MissionCode = mission.MissionCode,
            Title = mission.Title,
            PreMissionAssessmentId = mission.PreMissionAssessmentId,
            PreMissionAssessmentCode = mission.PreMissionAssessmentId is Guid assessmentId
                ? AssessmentMappingExtensions.AssessmentCode(assessmentId)
                : null,
            AssignedToUserId = mission.AssignedToUserId != Guid.Empty
                ? mission.AssignedToUserId
                : (mission.PrimaryInspectorIdOrNull() ?? currentUserId),
            AssignedToEmail = mission.PrimaryInspector()?.Email ?? mission.AssignedToUser?.Email ?? string.Empty,
            AssignedToUsername = NonBlank(mission.PrimaryInspector()?.FullName)
                ?? mission.AssignedToUser?.FullName ?? mission.PrimaryInspector()?.Email ?? string.Empty,
            DroneId = mission.UavId != Guid.Empty ? mission.UavId : (Guid?)null,
            DroneCode = mission.Uav?.UavCode ?? mission.DroneCode ?? string.Empty,
            InspectorId = mission.PrimaryInspectorIdOrNull(),
            InspectorEmail = mission.PrimaryInspector()?.Email ?? string.Empty,
            UavId = mission.UavId != Guid.Empty ? mission.UavId : (Guid?)null,
            ScheduledStartAt = mission.PlannedStart,
            PlannedStart = mission.PlannedStart,
            PlannedEnd = mission.PlannedEnd,
            ConfirmationDeadline = mission.ConfirmationDeadline,
            ManagerInstructions = mission.ManagerInstructions,
            ProjectId = mission.ProjectId,
            ProjectCode = mission.Project?.ProjectCode,
            ProjectName = mission.Project?.Name,
            RegionId = mission.RegionId,
            RegionName = mission.Region?.Name,
            MissionType = mission.MissionType.ToString(),
            TriggerReason = mission.TriggerReason,
            BoundaryWkt = mission.Boundary?.AsText(),
            Team = mission.Assignments.Where(a => a.Status == MissionAssignmentStatus.Active).Select(a => new MissionAssignmentDto(
                a.Id,
                a.UserId,
                a.User?.FullName ?? a.User?.Email ?? string.Empty,
                a.AssignmentRole,
                a.Status.ToString(),
                a.ResponseStatus.ToString(),
                null)).ToList(),
            Status = mission.Status.ToString(),
            Priority = mission.Priority.ToString(),
            Objective = mission.Objective.ToString(),
            PriorityDefects = mission.PriorityDefectCodes(),
            EmergencyReason = mission.TriggerReason,
            IsImmediate = mission.IsImmediate,
            Description = mission.Description,
            ManagerId = mission.ManagerId != Guid.Empty ? mission.ManagerId : (Guid?)null,
            ManagerEmail = mission.Manager?.Email ?? string.Empty,
            CreatedAt = mission.CreatedAt,
            UpdatedAt = mission.UpdatedAt
        }).ToList();
    }

    // Tên rỗng/khoảng trắng coi như chưa có để rơi xuống nguồn tên kế tiếp.
    private static string? NonBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

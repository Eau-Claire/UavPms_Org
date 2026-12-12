using MediatR;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Missions.DTOs;
using UavPms.OperationsService.Application.Features.Assessments;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.Application.Features.Missions.Queries.GetMissionDetails;

public class GetMissionDetailsQueryHandler : IRequestHandler<GetMissionDetailsQuery, MissionDto>
{
    private readonly IMissionRepository _missionRepository;
    private readonly ICurrentUserServices? _current;

    public GetMissionDetailsQueryHandler(IMissionRepository missionRepository, ICurrentUserServices? current = null)
    {
        _missionRepository = missionRepository;
        _current = current;
    }
    
    public async Task<MissionDto> Handle(GetMissionDetailsQuery request, CancellationToken cancellationToken)
    {
        if (_current is { IsAuthenticated: true } && !await _missionRepository.CurrentUserCanViewAsync(request.Id, cancellationToken))
            throw new ForbiddenException("MISSION_ACCESS_DENIED");
        var mission = await _missionRepository.GetMissionDetailsByIdAsync(request.Id);
        if (mission  == null)
        {
            throw new NotFoundException("Mission", request.Id);
        }

        return new MissionDto
        {
            Id = mission.Id,
            MissionCode = mission.MissionCode,
            Title = mission.Title,
            PreMissionAssessmentId = mission.PreMissionAssessmentId,
            PreMissionAssessmentCode = mission.PreMissionAssessmentId is Guid assessmentId
                ? AssessmentMappingExtensions.AssessmentCode(assessmentId)
                : null,
            RouteData = string.Empty,
            AssignedToUserId = mission.PrimaryInspectorId() ?? Guid.Empty,
            AssignedToEmail = mission.PrimaryInspector()?.Email ?? string.Empty,
            DroneCode = mission.Uav?.UavCode ?? string.Empty,
            InspectorId = mission.PrimaryInspectorId(),
            InspectorEmail = mission.PrimaryInspector()?.Email ?? string.Empty,
            UavId = mission.UavId,
            ScheduledStartAt = mission.PlannedStart,
            ProjectId = mission.ProjectId,
            ProjectCode = mission.Project?.ProjectCode,
            ProjectName = mission.Project?.Name,
            RegionId = mission.RegionId,
            RegionName = mission.Region?.Name,
            ScheduleId = mission.ScheduleId,
            ScheduleName = null, // Compatibility field; the legacy schedules table is retired.
            MissionType = mission.MissionType.ToString(),
            TriggerReason = mission.TriggerReason,
            PlannedStart = mission.PlannedStart,
            PlannedEnd = mission.PlannedEnd,
            ConfirmationDeadline = mission.ConfirmationDeadline,
            ActualStart = mission.StartedAt,
            ActualCompleted = mission.EndedAt,
            BoundaryWkt = mission.Boundary?.AsText(),
            Team = mission.Assignments.Select(a => new MissionAssignmentDto(a.Id, a.UserId, a.User?.FullName ?? "", a.AssignmentRole,
                a.Status.ToString(), a.ResponseStatus.ToString(), mission.CheckIns.Where(c => c.UserId == a.UserId && c.Status == MissionCheckInStatus.CheckedIn).Select(c => (DateTime?)c.CheckedInAt).FirstOrDefault())).ToList(),
            Status = mission.Status.ToString(),
            Priority = mission.Priority.ToString(),
            Objective = mission.Objective.ToString(),
            PriorityDefects = mission.PriorityDefectCodes(),
            EmergencyReason = mission.TriggerReason,
            IsImmediate = mission.IsImmediate,
            Description = mission.Description,
            ManagerId = mission.ManagerId,
            ManagerEmail = mission.Manager?.Email ?? string.Empty,
            Targets = mission.MissionTargets
                .OrderBy(target => target.Sequence)
                .Select(target => new MissionTargetDto
                {
                    TowerId = target.TowerId,
                    TowerCode = target.Tower?.TowerCode ?? string.Empty,
                    Sequence = target.Sequence,
                    InspectionStatus = target.InspectionStatus.ToString(),
                    Latitude = target.Tower?.Geom?.Coordinate.Y,
                    Longitude = target.Tower?.Geom?.Coordinate.X,
                    RegionId = target.Tower?.RegionId
                })
                .ToList(),
            Spans = mission.MissionSpans
                .Where(s => !s.IsDeleted)
                .OrderBy(s => s.SequenceOrder)
                .ThenBy(s => s.SpanCodeSnapshot)
                .Select(MissionSpanDto.From)
                .ToList(),
            CreatedAt = mission.CreatedAt,
            UpdatedAt = mission.UpdatedAt
        };
    }
}

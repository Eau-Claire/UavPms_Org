using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using UavPms.OperationsService.Application.Features.Missions.DTOs;
using UavPms.OperationsService.Application.Features.Assessments;
using UavPms.OperationsService.Application.Common.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;

namespace UavPms.OperationsService.Application.Features.Missions.Queries.ListMissions;

public class ListMissionsQueryHandler : IRequestHandler<ListMissionsQuery, PaginatedMissionsResponse>
{
    private readonly IMissionRepository _missionRepository;

    public ListMissionsQueryHandler(IMissionRepository missionRepository)
    {
        _missionRepository = missionRepository;
    }

    public async Task<PaginatedMissionsResponse> Handle(ListMissionsQuery request, CancellationToken cancellationToken)
    {
        // Phạm vi xem (theo role, theo vùng) do repository áp dụng bằng MissionScope của người gọi.
        var (items, totalCount) = await _missionRepository.GetMissionsPagedAsync(
            request.Page,
            request.PageSize,
            request.Search,
            request.Status,
            request.SortBy,
            request.SortDescending,
            request.Priority);

        var dtos = items.Select(mission => new MissionDto
        {
            Id = mission.Id,
            MissionCode = mission.MissionCode,
            Title = mission.Title,
            ProjectId = mission.ProjectId,
            ProjectCode = mission.Project?.ProjectCode,
            ProjectName = mission.Project?.Name,
            RegionId = mission.RegionId,
            RegionName = mission.Region?.Name,
            PreMissionAssessmentId = mission.PreMissionAssessmentId,
            PreMissionAssessmentCode = mission.PreMissionAssessmentId is Guid assessmentId
                ? AssessmentMappingExtensions.AssessmentCode(assessmentId)
                : null,
            RouteData = string.Empty,
            AssignedToUserId = mission.PrimaryInspectorId() ?? Guid.Empty,
            AssignedToEmail = mission.PrimaryInspector()?.Email ?? string.Empty,
            DroneCode = string.Empty,
            InspectorId = mission.PrimaryInspectorId(),
            InspectorEmail = mission.PrimaryInspector()?.Email ?? string.Empty,
            UavId = mission.UavId,
            ScheduledStartAt = mission.PlannedStart,
            PlannedStart = mission.PlannedStart,
            PlannedEnd = mission.PlannedEnd,
            Status = mission.Status.ToString(),
            Priority = mission.Priority.ToString(),
            Objective = mission.Objective.ToString(),
            PriorityDefects = mission.PriorityDefectCodes(),
            EmergencyReason = mission.TriggerReason,
            IsImmediate = mission.IsImmediate,
            Description = mission.Description,
            ManagerId = mission.ManagerId,
            ManagerEmail = mission.Manager?.Email ?? string.Empty,
            CreatedAt = mission.CreatedAt,
            UpdatedAt = mission.UpdatedAt
        }).ToList();

        var totalPages = (int)Math.Ceiling((double)totalCount / request.PageSize);
        var metaData = new PaginationMetaData(request.Page, request.PageSize, totalCount, totalPages);

        return new PaginatedMissionsResponse(dtos, metaData);
    }
}

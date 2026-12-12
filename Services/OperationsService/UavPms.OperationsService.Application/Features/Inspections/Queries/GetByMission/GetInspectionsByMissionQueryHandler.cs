using UavPms.OperationsService.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Inspections.DTOs;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.OperationsService.Application.Features.Inspections.Queries.GetByMission;

public class GetInspectionsByMissionQueryHandler
    : IRequestHandler<GetInspectionsByMissionQuery, IReadOnlyList<InspectionReportDto>>
{
    private readonly IInspectionMediaRepository _inspectionMediaRepository;
    private readonly IMissionRepository? _missionRepository;
    private readonly ICurrentUserServices? _currentUser;
    private readonly IMediaUrlSigner _urlSigner;

    public GetInspectionsByMissionQueryHandler(
        IInspectionMediaRepository inspectionMediaRepository,
        IMissionRepository? missionRepository = null,
        ICurrentUserServices? currentUser = null,
        IMediaUrlSigner? urlSigner = null)
    {
        _inspectionMediaRepository = inspectionMediaRepository;
        _missionRepository = missionRepository;
        _currentUser = currentUser;
        _urlSigner = urlSigner ?? NoOpMediaUrlSigner.Instance;
    }

    public async Task<IReadOnlyList<InspectionReportDto>> Handle(
        GetInspectionsByMissionQuery request,
        CancellationToken cancellationToken)
    {
        if (_currentUser is { IsAuthenticated: true } && _missionRepository != null)
        {
            var canAccess = await _missionRepository.CurrentUserCanViewAsync(request.MissionId, cancellationToken);

            if (!canAccess)
            {
                throw new ForbiddenException("MISSION_ACCESS_DENIED");
            }
        }

        var mediaList = await _inspectionMediaRepository.GetByMissionIdWithDetailsAsync(request.MissionId);

        return mediaList.Select(m =>
        {
            var dto = InspectionReportDto.FromEntity(m);
            dto.FileUrl = _urlSigner.Sign(dto.FileUrl) ?? dto.FileUrl;
            return dto;
        }).ToList();
    }
}

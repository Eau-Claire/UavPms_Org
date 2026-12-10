using UavPms.OperationsService.Domain.Entities;
using System;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Inspections.DTOs;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Application.Features.Inspections.Queries.GetReportById;

public class GetInspectionReportByIdQueryHandler
    : IRequestHandler<GetInspectionReportByIdQuery, InspectionReportDto>
{
    private readonly IInspectionMediaRepository _inspectionMediaRepository;
    private readonly IMissionRepository? _missionRepository;
    private readonly ICurrentUserServices? _currentUser;

    public GetInspectionReportByIdQueryHandler(
        IInspectionMediaRepository inspectionMediaRepository,
        IMissionRepository? missionRepository = null,
        ICurrentUserServices? currentUser = null)
    {
        _inspectionMediaRepository = inspectionMediaRepository;
        _missionRepository = missionRepository;
        _currentUser = currentUser;
    }

    public async Task<InspectionReportDto> Handle(
        GetInspectionReportByIdQuery request,
        CancellationToken cancellationToken)
    {
        if (!await _inspectionMediaRepository.ExistsAsync(request.Id))
        {
            throw new NotFoundException("InspectionMedia", request.Id);
        }

        var media = await _inspectionMediaRepository.GetByIdWithDetailsAsync(request.Id);
        if (media == null)
        {
            throw new NotFoundException("InspectionMedia", request.Id);
        }

        if (_currentUser is { IsAuthenticated: true } && _missionRepository != null)
        {
            var canAccess = await _missionRepository.CurrentUserCanViewAsync(media.MissionId ?? Guid.Empty, cancellationToken);

            if (!canAccess)
            {
                throw new NotFoundException("InspectionMedia", request.Id);
            }
        }

        return InspectionReportDto.FromEntity(media);
    }
}

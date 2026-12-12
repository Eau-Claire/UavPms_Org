using MediatR;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Application.Features.Monitor.DTOs;
using UavPms.OperationsService.Application.Common.DTOs;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.OperationsService.Application.Features.Monitor.Queries.GetInspectionHistory;

public class GetInspectionHistoryQueryHandler : IRequestHandler<GetInspectionHistoryQuery, InspectionHistoryResponse>
{
    private readonly IMonitorRepository _monitorRepository;
    private readonly IMediaUrlSigner _urlSigner;

    public GetInspectionHistoryQueryHandler(IMonitorRepository monitorRepository, IMediaUrlSigner? urlSigner = null)
    {
        _monitorRepository = monitorRepository;
        _urlSigner = urlSigner ?? NoOpMediaUrlSigner.Instance;
    }

    public async Task<InspectionHistoryResponse> Handle(GetInspectionHistoryQuery request, CancellationToken cancellationToken)
    {
        var (items, totalCount) = await _monitorRepository.GetInspectionHistoryAsync(
            request.MissionId, 
            request.IsDefect, 
            request.FromDate, 
            request.ToDate, 
            request.Page, 
            request.PageSize,
            cancellationToken);

        var dtos = items.Select(x => new InspectionHistoryDto(
            x.InspectionId,
            x.MissionId,
            x.MissionTitle,
            _urlSigner.Sign(x.ImageUrl) ?? string.Empty,
            x.IsDefect,
            x.DefectType,
            x.DetectedAt))
            .ToList();

        var totalPages = request.PageSize > 0 ? 
        ((int)Math.Ceiling((double)totalCount / request.PageSize)) : 0;

        var pagination = new PaginationMetaData(
            request.Page,
            request.PageSize,
            totalCount,
            totalPages
        );

        return new InspectionHistoryResponse(dtos, pagination);
    }
}

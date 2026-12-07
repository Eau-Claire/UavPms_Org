using MediatR;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UavPms.OperationsService.Application.Common.DTOs;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Regions.DTOs;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Application.Features.Regions.Queries.GetRegions;

public class GetRegionsQueryHandler : IRequestHandler<GetRegionsQuery, PaginatedRegionsResponse>
{
    private readonly IRegionRepository _regionRepository;

    public GetRegionsQueryHandler(IRegionRepository regionRepository)
    {
        _regionRepository = regionRepository;
    }

    public async Task<PaginatedRegionsResponse> Handle(GetRegionsQuery request, CancellationToken cancellationToken)
    {
        string? normalizedType = null;
        if (!string.IsNullOrWhiteSpace(request.Type))
        {
            if (!RegionTypes.TryNormalize(request.Type, out var parsedType))
            {
                throw new BusinessRuleException(
                    RegionOperationalRules.TypeInvalidError,
                    "Loại khu vực lọc không hợp lệ. Chỉ chấp nhận City, Province, Ward hoặc Commune.");
            }

            normalizedType = parsedType;
        }

        var (regions, totalCount) = await _regionRepository.GetRegionsPagedAsync(
            request.Page,
            request.PageSize,
            request.SearchTerm,
            request.IncludeInactive,
            normalizedType,
            request.ParentId
        );

        var dtos = regions.Select(RegionDto.From).ToList();

        var totalPages = (int)Math.Ceiling((double)totalCount / request.PageSize);
        var pagination = new PaginationMetaData(request.Page, request.PageSize, totalCount, totalPages);

        return new PaginatedRegionsResponse(dtos, pagination);
    }
}

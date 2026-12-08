using FluentValidation;
using MediatR;
using UavPms.OperationsService.Application.Common.DTOs;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.Validation;
using UavPms.OperationsService.Application.Features.TransmissionLines.DTOs;
using UavPms.OperationsService.Domain.Interfaces.Repositories;

namespace UavPms.OperationsService.Application.Features.TransmissionLines.Queries;

public record GetTransmissionLinesQuery(
    int Page = 1,
    int PageSize = 10,
    Guid? RegionId = null,
    bool? IsActive = null,
    string? Search = null,
    string? SortBy = null,
    string? SortOrder = null,
    bool IncludeInactive = false) : IRequest<PaginatedTransmissionLinesResponse>;

public record GetTransmissionLineByIdQuery(Guid Id, bool IncludeInactive = false) : IRequest<TransmissionLineDetailDto>;

public sealed class GetTransmissionLinesQueryValidator : AbstractValidator<GetTransmissionLinesQuery>
{
    public GetTransmissionLinesQueryValidator() => PaginationRules.Apply(this, q => q.Page, q => q.PageSize);
}

public sealed class GetTransmissionLinesQueryHandler : IRequestHandler<GetTransmissionLinesQuery, PaginatedTransmissionLinesResponse>
{
    private readonly ITransmissionLineRepository _lineRepository;

    public GetTransmissionLinesQueryHandler(ITransmissionLineRepository lineRepository) => _lineRepository = lineRepository;

    public async Task<PaginatedTransmissionLinesResponse> Handle(GetTransmissionLinesQuery request, CancellationToken cancellationToken)
    {
        var (lines, totalCount) = await _lineRepository.GetPagedAsync(
            request.Page,
            request.PageSize,
            request.RegionId,
            request.IsActive,
            request.Search,
            request.SortBy,
            request.SortOrder,
            cancellationToken,
            request.IncludeInactive);

        var totalPages = (int)Math.Ceiling((double)totalCount / request.PageSize);
        return new PaginatedTransmissionLinesResponse(
            lines.Select(TransmissionLineDto.From).ToList(),
            new PaginationMetaData(request.Page, request.PageSize, totalCount, totalPages));
    }
}

public sealed class GetTransmissionLineByIdQueryHandler : IRequestHandler<GetTransmissionLineByIdQuery, TransmissionLineDetailDto>
{
    private readonly ITransmissionLineRepository _lineRepository;

    public GetTransmissionLineByIdQueryHandler(ITransmissionLineRepository lineRepository) => _lineRepository = lineRepository;

    public async Task<TransmissionLineDetailDto> Handle(GetTransmissionLineByIdQuery request, CancellationToken cancellationToken)
    {
        var line = await _lineRepository.GetAccessibleDetailByIdAsync(request.Id, cancellationToken);
        return line == null
            ? throw new NotFoundException("TransmissionLine", request.Id)
            : TransmissionLineDetailDto.From(line, request.IncludeInactive);
    }
}

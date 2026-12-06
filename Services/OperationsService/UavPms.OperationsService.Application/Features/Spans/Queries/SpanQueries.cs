using FluentValidation;
using MediatR;
using UavPms.OperationsService.Application.Common.DTOs;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.Validation;
using UavPms.OperationsService.Application.Features.Spans.DTOs;
using UavPms.OperationsService.Domain.Interfaces.Repositories;

namespace UavPms.OperationsService.Application.Features.Spans.Queries;

public record GetSpansQuery(
    int Page = 1,
    int PageSize = 10,
    Guid? RegionId = null,
    Guid? TransmissionLineId = null,
    bool IncludeInactive = false,
    string? Search = null,
    string? SortBy = null,
    string? SortOrder = null) : IRequest<PaginatedSpansResponse>;

public record GetSpanByIdQuery(Guid Id) : IRequest<SpanDto>;

public sealed class GetSpansQueryValidator : AbstractValidator<GetSpansQuery>
{
    public GetSpansQueryValidator() => PaginationRules.Apply(this, q => q.Page, q => q.PageSize);
}

public class GetSpansQueryHandler : IRequestHandler<GetSpansQuery, PaginatedSpansResponse>
{
    private readonly ISpanRepository _spanRepository;

    public GetSpansQueryHandler(ISpanRepository spanRepository) => _spanRepository = spanRepository;

    public async Task<PaginatedSpansResponse> Handle(GetSpansQuery request, CancellationToken cancellationToken)
    {
        var (spans, totalCount) = await _spanRepository.GetPagedAsync(
            request.Page,
            request.PageSize,
            request.RegionId,
            request.TransmissionLineId,
            request.IncludeInactive,
            request.Search,
            request.SortBy,
            request.SortOrder,
            cancellationToken);

        var totalPages = (int)Math.Ceiling((double)totalCount / request.PageSize);
        return new PaginatedSpansResponse(
            spans.Select(SpanDto.From).ToList(),
            new PaginationMetaData(request.Page, request.PageSize, totalCount, totalPages));
    }
}

public class GetSpanByIdQueryHandler : IRequestHandler<GetSpanByIdQuery, SpanDto>
{
    private readonly ISpanRepository _spanRepository;

    public GetSpanByIdQueryHandler(ISpanRepository spanRepository) => _spanRepository = spanRepository;

    public async Task<SpanDto> Handle(GetSpanByIdQuery request, CancellationToken cancellationToken)
    {
        var span = await _spanRepository.GetAccessibleByIdAsync(request.Id, cancellationToken);
        return span == null ? throw new NotFoundException("Span", request.Id) : SpanDto.From(span);
    }
}

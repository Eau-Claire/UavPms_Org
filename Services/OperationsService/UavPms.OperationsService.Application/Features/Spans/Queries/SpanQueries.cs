using FluentValidation;
using MediatR;
using UavPms.OperationsService.Application.Common.DTOs;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.Validation;
using UavPms.OperationsService.Application.Features.Spans.DTOs;
using UavPms.OperationsService.Application.Features.Towers.Queries;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Settings;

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

/// <summary>
/// Trang chi tiết khoảng cột: bất thường gắn SpanId (bỏ bản đã bị thay thế) và phiếu bảo trì của chúng.
/// Bộ lọc giống lịch sử cột: validationStatus cho bất thường, from/to theo thời điểm tạo.
/// </summary>
public record GetSpanHistoryQuery(
    Guid Id,
    int Page = 1,
    int PageSize = 20,
    string? ValidationStatus = null,
    DateTime? From = null,
    DateTime? To = null) : IRequest<SpanHistoryDto>;

public sealed class GetSpansQueryValidator : AbstractValidator<GetSpansQuery>
{
    public GetSpansQueryValidator() => PaginationRules.Apply(this, q => q.Page, q => q.PageSize);
}

public sealed class GetSpanHistoryQueryValidator : AbstractValidator<GetSpanHistoryQuery>
{
    public GetSpanHistoryQueryValidator()
    {
        PaginationRules.Apply(this, query => query.Page, query => query.PageSize);
        RuleFor(query => query.ValidationStatus)
            .Must(status => GetTowerHistoryQueryValidator.ValidationStatuses.Contains(status!, StringComparer.OrdinalIgnoreCase))
            .When(query => !string.IsNullOrWhiteSpace(query.ValidationStatus))
            .WithMessage($"validationStatus must be one of: {string.Join(", ", GetTowerHistoryQueryValidator.ValidationStatuses)}.");
        RuleFor(query => query.To)
            .GreaterThanOrEqualTo(query => query.From!.Value)
            .When(query => query.From.HasValue && query.To.HasValue)
            .WithMessage("'to' must not be earlier than 'from'.");
    }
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

public class GetSpanHistoryQueryHandler : IRequestHandler<GetSpanHistoryQuery, SpanHistoryDto>
{
    private readonly ISpanRepository _spanRepository;
    private readonly IAnomalyRepository _anomalyRepository;
    private readonly IMaintenanceTicketRepository _ticketRepository;
    private readonly IInspectionMediaRepository _mediaRepository;
    private readonly IMediaUrlSigner _urlSigner;

    public GetSpanHistoryQueryHandler(
        ISpanRepository spanRepository,
        IAnomalyRepository anomalyRepository,
        IMaintenanceTicketRepository ticketRepository,
        IInspectionMediaRepository mediaRepository,
        IMediaUrlSigner? urlSigner = null)
    {
        _spanRepository = spanRepository;
        _anomalyRepository = anomalyRepository;
        _ticketRepository = ticketRepository;
        _mediaRepository = mediaRepository;
        _urlSigner = urlSigner ?? NoOpMediaUrlSigner.Instance;
    }

    public async Task<SpanHistoryDto> Handle(GetSpanHistoryQuery request, CancellationToken cancellationToken)
    {
        // Ngoài vùng truy cập trả 404 giống GET /spans/{id}, không lộ sự tồn tại của khoảng cột.
        var span = await _spanRepository.GetAccessibleByIdAsync(request.Id, cancellationToken)
            ?? throw new NotFoundException("Span", request.Id);

        var validationStatus = AssetHistory.NormalizeValidationStatus(request.ValidationStatus);
        var (anomalies, anomalyTotal) = await _anomalyRepository.GetBySpanIdPagedAsync(
            span.Id, validationStatus, request.From, request.To, request.Page, request.PageSize, cancellationToken);
        var (tickets, ticketTotal) = await _ticketRepository.GetBySpanIdPagedAsync(
            span.Id, request.From, request.To, request.Page, request.PageSize, cancellationToken);

        var anomalyCounts = await _anomalyRepository.CountBySpanGroupedByStatusAsync(span.Id, cancellationToken);
        var ticketCounts = await _ticketRepository.CountBySpanGroupedByStatusAsync(span.Id, cancellationToken);
        var lastInspectedAt = await _mediaRepository.GetLastCapturedAtBySpanAsync(span.Id, cancellationToken);

        return new SpanHistoryDto(
            SpanDto.From(span),
            anomalies.Select(a => AssetHistory.ToAnomalyDto(a, _urlSigner)).ToList(),
            tickets.Select(t => AssetHistory.ToMaintenanceDto(t, _urlSigner)).ToList(),
            AssetHistory.BuildStats(anomalyCounts, ticketCounts, lastInspectedAt),
            AssetHistory.Pagination(request.Page, request.PageSize, anomalyTotal),
            AssetHistory.Pagination(request.Page, request.PageSize, ticketTotal));
    }
}

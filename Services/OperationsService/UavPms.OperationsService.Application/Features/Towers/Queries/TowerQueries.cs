using FluentValidation;
using MediatR;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Common.DTOs;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.Validation;
using UavPms.OperationsService.Application.Features.Towers.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.OperationsService.Application.Features.Towers.Queries;

public record GetTowersQuery(
    int Page = 1,
    int PageSize = 10,
    Guid? RegionId = null,
    string? Search = null,
    Guid? TransmissionLineId = null,
    bool? IsActive = null,
    string? SortBy = null,
    string? SortOrder = null,
    bool IncludeInactive = false) : IRequest<PaginatedTowersResponse>;

public record GetTowerByIdQuery(Guid Id) : IRequest<TowerDto>;

/// <summary>
/// Trang chi tiết cột điện: bất thường (bỏ bản đã bị thay thế) và lịch sử bảo trì.
/// <see cref="ValidationStatus"/> lọc bất thường; <see cref="From"/>/<see cref="To"/> lọc theo thời điểm tạo của cả hai danh sách.
/// </summary>
public record GetTowerHistoryQuery(
    Guid Id,
    int Page = 1,
    int PageSize = 20,
    string? ValidationStatus = null,
    DateTime? From = null,
    DateTime? To = null) : IRequest<TowerHistoryDto>;

public record SpatialTowerQuery(Polygon Polygon, Guid? RegionId, Guid? TransmissionLineId = null) : IRequest<SpatialTowerQueryResponse>;

public sealed class GetTowersQueryValidator : AbstractValidator<GetTowersQuery>
{
    public GetTowersQueryValidator() => PaginationRules.Apply(this, query => query.Page, query => query.PageSize);
}

public sealed class GetTowerHistoryQueryValidator : AbstractValidator<GetTowerHistoryQuery>
{
    /// <summary>detected_anomalies.validation_status values.</summary>
    public static readonly string[] ValidationStatuses = ["Pending", "Confirmed", "Rejected", "Resolved"];

    public GetTowerHistoryQueryValidator()
    {
        PaginationRules.Apply(this, query => query.Page, query => query.PageSize);
        RuleFor(query => query.ValidationStatus)
            .Must(status => ValidationStatuses.Contains(status!, StringComparer.OrdinalIgnoreCase))
            .When(query => !string.IsNullOrWhiteSpace(query.ValidationStatus))
            .WithMessage($"validationStatus must be one of: {string.Join(", ", ValidationStatuses)}.");
        RuleFor(query => query.To)
            .GreaterThanOrEqualTo(query => query.From!.Value)
            .When(query => query.From.HasValue && query.To.HasValue)
            .WithMessage("'to' must not be earlier than 'from'.");
    }
}

public class GetTowersQueryHandler : IRequestHandler<GetTowersQuery, PaginatedTowersResponse>
{
    private readonly ITowerRepository _towerRepository;

    public GetTowersQueryHandler(ITowerRepository towerRepository) => _towerRepository = towerRepository;

    public async Task<PaginatedTowersResponse> Handle(GetTowersQuery request, CancellationToken cancellationToken)
    {
        var (towers, totalCount) = await _towerRepository.GetTowersPagedAsync(
            request.Page,
            request.PageSize,
            request.RegionId,
            request.Search,
            request.TransmissionLineId,
            request.IsActive,
            request.SortBy,
            request.SortOrder,
            request.IncludeInactive);

        var totalPages = (int)Math.Ceiling((double)totalCount / request.PageSize);
        return new PaginatedTowersResponse(
            towers.Select(TowerDto.From).ToList(),
            new PaginationMetaData(request.Page, request.PageSize, totalCount, totalPages));
    }
}

public class GetTowerByIdQueryHandler : IRequestHandler<GetTowerByIdQuery, TowerDto>
{
    private readonly ITowerRepository _towerRepository;

    public GetTowerByIdQueryHandler(ITowerRepository towerRepository) => _towerRepository = towerRepository;

    public async Task<TowerDto> Handle(GetTowerByIdQuery request, CancellationToken cancellationToken)
    {
        var tower = await _towerRepository.GetAccessibleByIdAsync(request.Id, cancellationToken);
        return tower == null ? throw new NotFoundException("Tower", request.Id) : TowerDto.From(tower);
    }
}

public class GetTowerHistoryQueryHandler : IRequestHandler<GetTowerHistoryQuery, TowerHistoryDto>
{
    private readonly ITowerRepository _towerRepository;
    private readonly IAnomalyRepository _anomalyRepository;
    private readonly IMaintenanceTicketRepository _ticketRepository;
    private readonly IInspectionMediaRepository _mediaRepository;
    private readonly IMediaUrlSigner _urlSigner;

    public GetTowerHistoryQueryHandler(
        ITowerRepository towerRepository,
        IAnomalyRepository anomalyRepository,
        IMaintenanceTicketRepository ticketRepository,
        IInspectionMediaRepository mediaRepository,
        IMediaUrlSigner? urlSigner = null)
    {
        _towerRepository = towerRepository;
        _anomalyRepository = anomalyRepository;
        _ticketRepository = ticketRepository;
        _mediaRepository = mediaRepository;
        _urlSigner = urlSigner ?? NoOpMediaUrlSigner.Instance;
    }

    public async Task<TowerHistoryDto> Handle(GetTowerHistoryQuery request, CancellationToken cancellationToken)
    {
        var tower = await _towerRepository.GetAccessibleByIdAsync(request.Id, cancellationToken)
            ?? throw new NotFoundException("Tower", request.Id);

        var validationStatus = AssetHistory.NormalizeValidationStatus(request.ValidationStatus);
        var (anomalies, anomalyTotal) = await _anomalyRepository.GetByTowerIdPagedAsync(
            tower.Id, validationStatus, request.From, request.To, request.Page, request.PageSize, cancellationToken);
        var (tickets, ticketTotal) = await _ticketRepository.GetByTowerIdPagedAsync(
            tower.Id, request.From, request.To, request.Page, request.PageSize, cancellationToken);

        var anomalyCounts = await _anomalyRepository.CountByTowerGroupedByStatusAsync(tower.Id, cancellationToken);
        var ticketCounts = await _ticketRepository.CountByTowerGroupedByStatusAsync(tower.Id, cancellationToken);
        var lastInspectedAt = await _mediaRepository.GetLastCapturedAtByTowerAsync(tower.Id, cancellationToken);

        return new TowerHistoryDto(
            TowerDto.From(tower),
            anomalies.Select(a => AssetHistory.ToAnomalyDto(a, _urlSigner)).ToList(),
            tickets.Select(t => AssetHistory.ToMaintenanceDto(t, _urlSigner)).ToList(),
            AssetHistory.BuildStats(anomalyCounts, ticketCounts, lastInspectedAt),
            AssetHistory.Pagination(request.Page, request.PageSize, anomalyTotal),
            AssetHistory.Pagination(request.Page, request.PageSize, ticketTotal));
    }
}

/// <summary>
/// Ánh xạ dùng chung cho trang lịch sử cột (towers/{id}/history) và khoảng cột (spans/{id}/history)
/// để hai endpoint trả cùng một hình dạng dữ liệu cho FE.
/// </summary>
public static class AssetHistory
{
    private const string PendingStatus = "Pending";
    private const string ConfirmedStatus = "Confirmed";

    /// <summary>Giá trị lưu viết hoa chữ đầu (Pending, Confirmed, ...); query string chấp nhận mọi kiểu chữ.</summary>
    public static string? NormalizeValidationStatus(string? validationStatus)
    {
        if (string.IsNullOrWhiteSpace(validationStatus)) return null;
        var trimmed = validationStatus.Trim();
        return GetTowerHistoryQueryValidator.ValidationStatuses.FirstOrDefault(s =>
            string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase)) ?? trimmed;
    }

    public static TowerHistoryStatsDto BuildStats(
        IReadOnlyDictionary<string, int> anomalyCounts,
        IReadOnlyDictionary<TicketStatus, int> ticketCounts,
        DateTime? lastInspectedAt)
    {
        int AnomalyCount(string status) => anomalyCounts.TryGetValue(status, out var n) ? n : 0;
        int TicketCount(TicketStatus status) => ticketCounts.TryGetValue(status, out var n) ? n : 0;
        var pending = AnomalyCount(PendingStatus);
        var confirmed = AnomalyCount(ConfirmedStatus);
        var openTickets = TicketCount(TicketStatus.Open) + TicketCount(TicketStatus.Assigned);
        var inProgressTickets = TicketCount(TicketStatus.InProgress) + TicketCount(TicketStatus.PendingVerification);
        return new TowerHistoryStatsDto(
            anomalyCounts.Values.Sum(),
            pending,
            confirmed,
            pending + confirmed,
            ticketCounts.Values.Sum(),
            openTickets,
            inProgressTickets,
            openTickets + inProgressTickets,
            lastInspectedAt);
    }

    public static TowerAnomalyDto ToAnomalyDto(DetectedAnomaly a, IMediaUrlSigner urlSigner) => new(
        a.Id,
        a.MediaId ?? Guid.Empty,
        a.Media?.MissionId ?? Guid.Empty,
        a.Category?.CategoryCode,
        a.Category?.CategoryName,
        a.ConfidenceScore,
        a.ValidationStatus,
        a.AnalysisRun?.ModelName ?? DetectedAnomaly.ManualSource,
        urlSigner.Sign(a.ImageUrl),
        urlSigner.Sign(a.CropUrl),
        a.CreatedAt,
        a.ValidatedAt);

    public static TowerMaintenanceDto ToMaintenanceDto(MaintenanceTicket t, IMediaUrlSigner urlSigner) => new(
        t.Id,
        t.TicketCode,
        t.AnomalyId,
        t.Status.ToString(),
        t.Priority.ToString(),
        t.Description,
        t.ManagerId,
        t.TechnicianId,
        t.CreatedAt,
        t.DueDate,
        t.StartedAt,
        t.ResolvedAt,
        t.MaintenanceProofs.Where(p => !p.IsDeleted)
            .Select(p => new TowerMaintenanceProofDto(p.Id, p.ProofType, urlSigner.Sign(p.FileUrl) ?? p.FileUrl, p.TechnicianNotes, p.UploadedAt))
            .ToList());

    public static PaginationMetaData Pagination(int page, int pageSize, int total)
        => new(page, pageSize, total, (int)Math.Ceiling((double)total / pageSize));
}

public class SpatialTowerQueryHandler : IRequestHandler<SpatialTowerQuery, SpatialTowerQueryResponse>
{
    private readonly ITowerRepository _towerRepository;

    public SpatialTowerQueryHandler(ITowerRepository towerRepository) => _towerRepository = towerRepository;

    public async Task<SpatialTowerQueryResponse> Handle(SpatialTowerQuery request, CancellationToken cancellationToken)
    {
        var towers = await _towerRepository.GetTowersIntersectingAsync(request.Polygon, request.RegionId, request.TransmissionLineId, cancellationToken);
        var dtos = towers
            .Where(t => t.Geom != null)
            .Select(t => new SpatialTowerDto(
                t.Id,
                t.TowerCode,
                t.RegionId,
                t.Geom!.Coordinate.Y,
                t.Geom.Coordinate.X,
                t.TransmissionLineId,
                t.TransmissionLine?.LineCode,
                t.SequenceOrder,
                t.IsActive))
            .ToList();
        return new SpatialTowerQueryResponse(dtos.Count, dtos);
    }
}

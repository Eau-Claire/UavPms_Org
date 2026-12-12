using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.AIInspectionService.Application.Features.FieldReports;

public sealed record GetFieldReportsQuery(
    int Page = 1,
    int PageSize = 20,
    string? Status = null,
    string? Severity = null,
    string? TargetAssetType = null,
    Guid? RegionId = null,
    string? Search = null) : IRequest<PagedFieldReportsDto>;

public sealed class GetFieldReportsQueryHandler : IRequestHandler<GetFieldReportsQuery, PagedFieldReportsDto>
{
    private readonly IAnomalyRepository _anomalyRepo;
    private readonly IGenericRepository<UserGeographicScope> _scopeRepo;
    private readonly ICurrentUserServices _currentUser;
    private readonly IMediaUrlSigner _urlSigner;

    public GetFieldReportsQueryHandler(
        IAnomalyRepository anomalyRepo,
        IGenericRepository<UserGeographicScope> scopeRepo,
        ICurrentUserServices currentUser,
        IMediaUrlSigner? urlSigner = null)
    {
        _anomalyRepo = anomalyRepo;
        _scopeRepo = scopeRepo;
        _currentUser = currentUser;
        _urlSigner = urlSigner ?? NoOpMediaUrlSigner.Instance;
    }

    public async Task<PagedFieldReportsDto> Handle(GetFieldReportsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);
        var isAdmin = _currentUser.Roles.Contains(UserRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase);

        Guid[]? allowedRegionIds = null;
        if (!isAdmin)
        {
            allowedRegionIds = (await _scopeRepo.FindAsync(s => !s.IsDeleted && s.UserId == _currentUser.UserId, track: false))
                .Select(s => s.RegionId)
                .Distinct()
                .ToArray();
        }

        var (items, totalCount) = await _anomalyRepo.GetFieldReportsPagedAsync(
            allowedRegionIds,
            page,
            pageSize,
            request.Status,
            request.Severity,
            request.TargetAssetType,
            request.RegionId,
            request.Search,
            cancellationToken);

        var dtos = items.Select(a => new FieldReportDto
        {
            Id = a.Id,
            TargetAssetType = a.TargetAssetType ?? (a.SpanId.HasValue ? DetectedAnomaly.AssetTypeSpan : DetectedAnomaly.AssetTypeTower),
            TowerId = a.TowerId,
            TowerCode = a.Tower?.TowerCode,
            SpanId = a.SpanId,
            SpanCode = a.Span?.SpanCode,
            RegionId = a.Tower?.RegionId ?? a.Span?.TransmissionLine?.RegionId,
            CategoryId = a.CategoryId,
            CategoryCode = a.Category?.CategoryCode ?? string.Empty,
            CategoryName = a.Category?.CategoryName ?? string.Empty,
            Severity = a.Severity ?? (a.IsEmergencySeverity() ? FieldReportRules.SeverityEmergency : FieldReportRules.SeverityNormal),
            Description = a.Description ?? string.Empty,
            ConfidenceScore = a.ConfidenceScore,
            SourceTicketId = a.SourceTicketId,
            ReportedById = a.ReportedById,
            ReportedByName = a.ReportedBy?.FullName,
            ValidationStatus = a.ValidationStatus,
            AnalystId = a.AnalystId,
            AnalystNotes = a.AnalystNotes,
            ValidatedAt = a.ValidatedAt,
            CreatedAt = a.CreatedAt,
            MediaItems = a.AnomalyMedia
                .Where(am => !am.IsDeleted && am.Media != null)
                .OrderBy(am => am.DisplayOrder)
                .Select(am => new FieldReportMediaItemDto(
                    am.MediaId,
                    _urlSigner.Sign(am.Media!.FileUrl) ?? am.Media!.FileUrl,
                    am.Media.MediaType,
                    am.Media.Source,
                    am.DisplayOrder))
                .ToList()
        }).ToList();

        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling((double)totalCount / pageSize);
        return new PagedFieldReportsDto(dtos, totalCount, page, pageSize, totalPages);
    }
}

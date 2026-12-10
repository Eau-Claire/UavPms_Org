using Microsoft.EntityFrameworkCore;
using UavPms.AIInspectionService.Domain.Common;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.AIInspectionService.Infrastructure.Persistence;

namespace UavPms.AIInspectionService.Infrastructure.Repositories;

public class AnomalyRepository : GenericRepository<DetectedAnomaly>, IAnomalyRepository
{
    private readonly ICurrentUserServices? _currentUser;

    public AnomalyRepository(ApplicationDbContext context, ICurrentUserServices? currentUser = null) : base(context)
    {
        _currentUser = currentUser;
    }

    public async Task<DetectedAnomaly?> GetByIdWithDetailAsync(Guid id)
    {
        return await _context.DetectedAnomalies
            .Include(a => a.Media)
                .ThenInclude(m => m!.Mission)
            .Include(a => a.AnomalyMedia)
                .ThenInclude(am => am.Media)
            .Include(a => a.Category)
            .Include(a => a.Analyst)
            .Include(a => a.ReportedBy)
            .Include(a => a.SourceTicket)
            .Include(a => a.AnalysisRun)
            .Include(a => a.Tower)
            .Include(a => a.Span)
                .ThenInclude(s => s!.TransmissionLine)
            .FirstOrDefaultAsync(a => a.Id == id);
    }

    public async Task<IReadOnlyList<DetectedAnomaly>> GetAllWithDetailsAsync(MissionVisibility visibility)
    {
        return await WithDetails(visibility)
            .Where(a => a.SupersededById == null)
            .OrderByDescending(a => a.CreatedAt)
            .ThenBy(a => a.Id)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<DetectedAnomaly>> GetPendingWithDetailsAsync(MissionVisibility visibility)
    {
        return await WithDetails(visibility)
            .Where(a => a.SupersededById == null &&
                        (a.ValidationStatus == DetectedAnomaly.StatusInReview || a.ValidationStatus == DetectedAnomaly.StatusPending))
            // Mới nhất trước: controller phân trang trên danh sách này, thiếu ORDER BY thì trang 1 lấy ngẫu nhiên theo DB.
            .OrderByDescending(a => a.CreatedAt)
            .ThenBy(a => a.Id)
            .ToListAsync();
    }

    /// <summary>
    /// Lọc theo vùng nhiệm vụ và phân công; báo lỗi hiện trường lọc theo vùng tài sản trực tiếp.
    /// </summary>
    private IQueryable<DetectedAnomaly> WithDetails(MissionVisibility visibility)
    {
        var query = _context.DetectedAnomalies
            .Include(a => a.Media)
                .ThenInclude(m => m!.Mission)
            .Include(a => a.AnomalyMedia)
                .ThenInclude(am => am.Media)
            .Include(a => a.Category)
            .Include(a => a.Analyst)
            .Include(a => a.ReportedBy)
            .Include(a => a.AnalysisRun)
            .Include(a => a.Tower)
            .Include(a => a.Span)
                .ThenInclude(s => s!.TransmissionLine)
            .AsQueryable();
        if (visibility.All)
            return query;

        var userId = visibility.UserId;
        var regionIds = visibility.RegionIds;
        var assignmentRoles = visibility.AssignmentRoles;
        var canViewAssignedTickets = visibility.CanViewAssignedTickets;
        return query.Where(a =>
            (a.Media != null && a.Media.Mission != null &&
                ((visibility.CanViewStandalone && a.Media.Mission.ManagerId == userId &&
                    a.Media.Mission.MissionCode.StartsWith(Mission.StandaloneCodePrefix)) ||
                 (!a.Media.Mission.MissionCode.StartsWith(Mission.StandaloneCodePrefix) &&
                    a.Media.Mission.RegionId != null &&
                    (((visibility.CanViewDraft || a.Media.Mission.Status != Mission.DraftStatus) &&
                       regionIds.Contains(a.Media.Mission.RegionId.Value)) ||
                     (a.Media.Mission.Status != Mission.DraftStatus && a.Media.Mission.Assignments.Any(s =>
                          !s.IsDeleted && s.UserId == userId && s.Status == MissionAssignment.ActiveStatus &&
                          assignmentRoles.Contains(s.AssignmentRole.ToUpper())))))))
            ||
            (a.ReportedById != null && a.Media == null &&
                ((a.Tower != null && regionIds.Contains(a.Tower.RegionId)) ||
                 (a.Span != null && a.Span.TransmissionLine != null && regionIds.Contains(a.Span.TransmissionLine.RegionId)) ||
                 (canViewAssignedTickets && a.SourceTicket != null && !a.SourceTicket.IsDeleted &&
                    a.SourceTicket.TechnicianId == userId))));
    }

    public async Task<IReadOnlyList<DetectedAnomaly>> GetByTowerIdWithDetailsAsync(Guid towerId)
    {
        return await _context.DetectedAnomalies
            .Include(a => a.Media)
                .ThenInclude(m => m!.Mission)
            .Include(a => a.AnomalyMedia)
                .ThenInclude(am => am.Media)
            .Include(a => a.Category)
            .Include(a => a.Analyst)
            .Include(a => a.ReportedBy)
            .Include(a => a.AnalysisRun)
            .Include(a => a.Tower)
            .Include(a => a.Span)
                .ThenInclude(s => s!.TransmissionLine)
            .Where(a => a.TowerId == towerId && a.SupersededById == null)
            .ToListAsync();
    }

    public async Task<(IReadOnlyList<DetectedAnomaly> Items, int TotalCount)> GetFieldReportsPagedAsync(
        IReadOnlyCollection<Guid>? allowedRegionIds,
        int page,
        int pageSize,
        string? status = null,
        string? severity = null,
        string? targetAssetType = null,
        Guid? regionFilterId = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        var query = _context.DetectedAnomalies
            .AsNoTracking()
            .Include(a => a.AnomalyMedia)
                .ThenInclude(am => am.Media)
            .Include(a => a.Category)
            .Include(a => a.ReportedBy)
            .Include(a => a.Tower)
            .Include(a => a.Span)
                .ThenInclude(s => s!.TransmissionLine)
            .Where(a => a.ReportedById != null && a.SupersededById == null);

        if (allowedRegionIds != null)
        {
            var isTechnician = _currentUser?.Roles.Contains(UserRoles.Technician, StringComparer.OrdinalIgnoreCase) == true;
            var userId = _currentUser?.UserId;
            query = query.Where(a =>
                (a.Tower != null && allowedRegionIds.Contains(a.Tower.RegionId)) ||
                (a.Span != null && a.Span.TransmissionLine != null && allowedRegionIds.Contains(a.Span.TransmissionLine.RegionId)) ||
                (isTechnician && a.SourceTicket != null && !a.SourceTicket.IsDeleted && a.SourceTicket.TechnicianId == userId));
        }

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            var s = status.Trim();
            query = query.Where(a => a.ValidationStatus == s);
        }

        if (!string.IsNullOrWhiteSpace(severity))
        {
            var sev = severity.Trim();
            query = query.Where(a => a.Severity == sev);
        }

        if (!string.IsNullOrWhiteSpace(targetAssetType))
        {
            var assetType = targetAssetType.Trim();
            query = query.Where(a => a.TargetAssetType == assetType);
        }

        if (regionFilterId.HasValue)
        {
            var rid = regionFilterId.Value;
            query = query.Where(a =>
                (a.Tower != null && a.Tower.RegionId == rid) ||
                (a.Span != null && a.Span.TransmissionLine != null && a.Span.TransmissionLine.RegionId == rid));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(a =>
                (a.Description != null && a.Description.ToLower().Contains(term)) ||
                (a.Tower != null && a.Tower.TowerCode.ToLower().Contains(term)) ||
                (a.Span != null && a.Span.SpanCode.ToLower().Contains(term)) ||
                (a.Category != null && (a.Category.CategoryCode.ToLower().Contains(term) || a.Category.CategoryName.ToLower().Contains(term))));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }
}

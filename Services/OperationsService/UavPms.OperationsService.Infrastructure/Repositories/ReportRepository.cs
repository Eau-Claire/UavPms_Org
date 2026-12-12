using System.Threading;
using UavPms.OperationsService.Application.Common.Exceptions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Repositories;

public class ReportRepository : GenericRepository<Report>, IReportRepository
{
    private readonly DateTime? _missionProgressCutover;

    public ReportRepository(ApplicationDbContext context, IConfiguration? configuration = null) : base(context)
    {
        _missionProgressCutover = ProjectMissionProgressCutover.Read(configuration);
    }

    /// <summary>
    /// Báo cáo người gọi được xem (spec §4, BD-02): SystemAdmin tất cả; người khác chỉ báo cáo thuộc vùng được gán trực tiếp.
    /// Báo cáo không gắn vùng chỉ SystemAdmin. Dùng cho danh sách, chi tiết và thống kê.
    /// </summary>
    private IQueryable<Report> VisibleReports
    {
        get
        {
            var current = _context.CurrentUser;
            if (current == null || !current.IsAuthenticated)
                return _context.Reports.Where(_ => false);
            if (RegionScope.IsSystemAdmin(current))
                return _context.Reports;

            var regionIds = RegionScope.RegionIds(_context, current.UserId);
            return _context.Reports.Where(r => r.RegionId != null && regionIds.Contains(r.RegionId.Value));
        }
    }

    public Task<(IReadOnlyList<Report> Items, int TotalCount)> GetReportsPagedAsync(
        int page,
        int pageSize,
        ReportType? type = null,
        ReportStatus? status = null,
        Guid? regionId = null,
        string? searchTerm = null,
        string? sortBy = null,
        string? sortOrder = null)
        => ReadPageAsync(null, page, pageSize, type, status, regionId, searchTerm, sortBy, sortOrder);

    public Task<(IReadOnlyList<Report> Items, int TotalCount)> GetReportsBySourcePagedAsync(Guid sourceId,
        int page, int pageSize, ReportType? type, ReportStatus? status, Guid? regionId,
        string? searchTerm, string? sortBy, string? sortOrder)
        => ReadPageAsync(sourceId, page, pageSize, type, status, regionId, searchTerm, sortBy, sortOrder);

    private async Task<(IReadOnlyList<Report> Items, int TotalCount)> ReadPageAsync(Guid? sourceId,
        int page, int pageSize, ReportType? type, ReportStatus? status, Guid? regionId,
        string? searchTerm, string? sortBy, string? sortOrder)
    {
        var query = VisibleReports
            .Include(r => r.Region)
            .Include(r => r.CreatedByUser)
            .Where(r => !r.IsDeleted);

        if (sourceId.HasValue)
            query = query.Where(r => r.SourceId == sourceId.Value);

        if (type.HasValue)
        {
            query = query.Where(r => r.Type == type.Value);
        }

        if (status.HasValue)
        {
            query = query.Where(r => r.Status == status.Value);
        }

        if (regionId.HasValue)
        {
            query = query.Where(r => r.RegionId == regionId.Value);
        }

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var term = searchTerm.Trim().ToLower();
            query = query.Where(r => r.Title.ToLower().Contains(term) || r.Code.ToLower().Contains(term));
        }

        int totalCount = await query.CountAsync();

        bool isAsc = string.Equals(sortOrder, "asc", StringComparison.OrdinalIgnoreCase);
        query = (sortBy?.ToLowerInvariant()) switch
        {
            "code" => isAsc ? query.OrderBy(r => r.Code) : query.OrderByDescending(r => r.Code),
            "title" => isAsc ? query.OrderBy(r => r.Title) : query.OrderByDescending(r => r.Title),
            "type" => isAsc ? query.OrderBy(r => r.Type) : query.OrderByDescending(r => r.Type),
            "status" => isAsc ? query.OrderBy(r => r.Status) : query.OrderByDescending(r => r.Status),
            _ => isAsc ? query.OrderBy(r => r.CreatedAt) : query.OrderByDescending(r => r.CreatedAt)
        };

        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<Report?> GetReportByIdWithDetailsAsync(Guid id)
    {
        return await VisibleReports
            .Include(r => r.Region)
            .Include(r => r.ApprovedBy)
            .Include(r => r.CreatedByUser)
            .Include(r => r.ReportMissions)
                .ThenInclude(rm => rm.Mission)
            .FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted);
    }

    public async Task<Report> CreateMissionRevisionAsync(Guid missionId, CancellationToken ct)
    {
        var current = _context.CurrentUser;
        return await _context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            // Serialize version assignment on the existing mission, without trusting the request for region.
            await _context.Database.ExecuteSqlInterpolatedAsync($"""
                SELECT "Id" FROM "Missions" WHERE "Id" = {missionId} FOR UPDATE
                """, ct);
            var mission = await _context.Missions.AsNoTracking().SingleOrDefaultAsync(m => m.Id == missionId, ct)
                ?? throw new NotFoundException("Mission", missionId);
            if (current == null || !RegionScope.IsSystemAdmin(current) &&
                (!await RegionScope.IsGrantedAsync(_context, current, mission.RegionId, ct)))
                throw new ForbiddenException("Không có quyền lập biên bản cho nhiệm vụ ngoài vùng được gán.");
            if (mission.Status != MissionStatus.Completed || mission.MissionCode.StartsWith(MissionCodes.StandalonePrefix))
                throw new BusinessRuleException(ConflictErrorCodes.ReportSourceUnavailable, "Chỉ lập phiên bản mới cho nhiệm vụ vận hành đã hoàn tất.");
            var latest = await _context.Reports.Where(r => r.SourceId == missionId && r.Type == ReportType.MissionAudit)
                .MaxAsync(r => r.Version, ct);
            if (latest == null)
                throw new BusinessRuleException(ConflictErrorCodes.ReportSourceUnavailable, "Nhiệm vụ chưa có biên bản phiên bản đầu.");
            var revision = await ReportSnapshotCapture.CaptureMissionAsync(_context, mission, current.UserId, ct,
                latest.Value + 1, ProjectMissionProgressCutover.IsActive(_missionProgressCutover))
                ?? throw new BusinessRuleException(ConflictErrorCodes.ReportSourceUnavailable, "Không lập được phiên bản biên bản mới.");
            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return revision;
        });
    }

    public async Task<byte[]?> GetOrPersistPdfAsync(Guid reportId, Func<string, CancellationToken, Task<byte[]>> render, CancellationToken ct)
    {
        return await _context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            // Re-read inside the lock so simultaneous export requests share the same stored PDF.
            await _context.Database.ExecuteSqlInterpolatedAsync($"""
                SELECT "Id" FROM "Reports" WHERE "Id" = {reportId} FOR UPDATE
                """, ct);
            var data = await VisibleReports.AsNoTracking().Where(r => r.Id == reportId && !r.IsDeleted)
                .Select(r => new { r.Snapshot, r.PdfBytes, r.SourceId }).SingleOrDefaultAsync(ct);
            if (data == null)
                return null;
            if (data.PdfBytes is { Length: > 0 })
                return data.PdfBytes;
            if (data.SourceId == null || string.IsNullOrWhiteSpace(data.Snapshot))
                throw new BusinessRuleException(ConflictErrorCodes.ReportSourceUnavailable, "Không có bản chụp hợp lệ để xuất PDF.");

            var bytes = await render(data.Snapshot, ct);
            var written = await VisibleReports.Where(r => r.Id == reportId && !r.IsDeleted && r.PdfBytes == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.PdfBytes, bytes), ct);
            if (written != 1)
                return null;
            await transaction.CommitAsync(ct);
            return bytes;
        });
    }
    private IQueryable<DetectedAnomaly> AnomaliesInScope(Report report)
    {
        // FR-015: báo cáo vận hành không tính defect của nhiệm vụ standalone.
        var query = _context.DetectedAnomalies
            .Where(a => !a.IsDeleted && a.SupersededById == null && a.ValidationStatus != "Rejected"
                        && (a.Media == null || a.Media.Mission == null || !a.Media.Mission.MissionCode.StartsWith(MissionCodes.StandalonePrefix)));

        var missionIds = report.ReportMissions.Select(rm => rm.MissionId).Distinct().ToList();
        if (missionIds.Count > 0)
        {
            query = query.Where(a => a.Media != null && a.Media.MissionId.HasValue && missionIds.Contains(a.Media.MissionId.Value));
        }
        else if (!report.RegionId.HasValue && !report.DateFrom.HasValue && !report.DateTo.HasValue)
        {
            // Báo cáo chưa có phạm vi: không gom toàn bộ dữ liệu hệ thống.
            return query.Where(_ => false);
        }

        if (report.RegionId.HasValue)
        {
            var regionId = report.RegionId.Value;
            // BD-02: chỉ đúng vùng của báo cáo, không kéo dữ liệu vùng con mà người lập có thể không được gán.
            query = query.Where(a => (a.Tower != null && a.Tower.RegionId == regionId)
                || (a.Span != null && a.Span.TransmissionLine != null && a.Span.TransmissionLine.RegionId == regionId)
                || (a.Tower == null && a.Span == null && a.Media != null && a.Media.Mission != null && a.Media.Mission.RegionId == regionId));
        }

        if (report.DateFrom.HasValue)
        {
            var from = report.DateFrom.Value.UtcDateTime;
            query = query.Where(a => a.CreatedAt >= from);
        }

        if (report.DateTo.HasValue)
        {
            var to = report.DateTo.Value.UtcDateTime;
            query = query.Where(a => a.CreatedAt <= to);
        }

        return query;
    }

    public Task<int> CountAnomaliesForReportAsync(Report report)
    {
        if ((report.SourceId != null || report.Status == ReportStatus.Approved) && !string.IsNullOrWhiteSpace(report.Snapshot))
        {
            try
            {
                using var doc = JsonDocument.Parse(report.Snapshot);
                if (doc.RootElement.TryGetProperty("totalAnomalies", out var totalElem) && totalElem.TryGetInt32(out int total))
                {
                    return Task.FromResult(total);
                }
            }
            catch
            {
                // Fallback to query if snapshot JSON is corrupted
            }
        }

        return report.SourceId == null ? AnomaliesInScope(report).CountAsync() : Task.FromResult(0);
    }

    public async Task<IReadOnlyList<DetectedAnomaly>> GetAnomaliesForReportAsync(Report report)
    {
        return await AnomaliesInScope(report)
            .AsNoTracking()
            .Include(a => a.Category)
            .Include(a => a.Tower)
            .Include(a => a.AnalysisRun)
            .Include(a => a.Media)
                .ThenInclude(m => m!.Mission)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync();
    }

    /// <summary>
    /// Người dùng (không phải SystemAdmin, handler đã kiểm) quản lý được báo cáo khi được gán trực tiếp vùng của báo cáo.
    /// Không có vùng hay báo cáo không vùng thì không quản lý được; vùng cha không kéo theo vùng con (BD-02).
    /// </summary>
    public async Task<bool> CanUserManageReportAsync(Guid userId, Report report)
    {
        if (!report.RegionId.HasValue)
        {
            return false;
        }

        var regionId = report.RegionId.Value;
        return await _context.UserGeographicScopes.AnyAsync(s => s.UserId == userId && s.RegionId == regionId);
    }

    public async Task<(int Total, Dictionary<string, int> ByType, Dictionary<string, int> ByStatus)> GetReportStatisticsAsync(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null)
    {
        var query = VisibleReports.Where(r => !r.IsDeleted);

        if (from.HasValue)
        {
            var fromUtc = from.Value.UtcDateTime;
            query = query.Where(r => r.CreatedAt >= fromUtc);
        }

        if (to.HasValue)
        {
            var toUtc = to.Value.UtcDateTime;
            query = query.Where(r => r.CreatedAt <= toUtc);
        }

        var reports = await query
            .Select(r => new { r.Type, r.Status })
            .ToListAsync();

        int total = reports.Count;

        var byType = new Dictionary<string, int>
        {
            ["defect"] = reports.Count(r => r.Type == ReportType.Defect),
            ["periodic"] = reports.Count(r => r.Type == ReportType.Periodic),
            ["thermal"] = reports.Count(r => r.Type == ReportType.Thermal),
            ["corridor"] = reports.Count(r => r.Type == ReportType.Corridor),
            ["missionaudit"] = reports.Count(r => r.Type == ReportType.MissionAudit),
            ["closedticket"] = reports.Count(r => r.Type == ReportType.ClosedTicket)
        };

        var byStatus = new Dictionary<string, int>
        {
            ["approved"] = reports.Count(r => r.Status == ReportStatus.Approved),
            ["pending"] = reports.Count(r => r.Status == ReportStatus.Pending),
            ["draft"] = reports.Count(r => r.Status == ReportStatus.Draft)
        };

        return (total, byType, byStatus);
    }
}

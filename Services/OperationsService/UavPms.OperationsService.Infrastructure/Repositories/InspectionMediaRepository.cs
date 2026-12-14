using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;

namespace UavPms.OperationsService.Infrastructure.Repositories;

public class InspectionMediaRepository : GenericRepository<InspectionMedia>, IInspectionMediaRepository
{
    public InspectionMediaRepository(ApplicationDbContext context) : base(context)
    {
    }

    public async Task<bool> ExistsAsync(Guid id)
    {
        return await _context.InspectionMedia
            .AsNoTracking()
            .AnyAsync(media => media.Id == id);
    }

    public async Task<InspectionMedia?> GetByIdWithDetailsAsync(Guid id)
    {
        return await _context.InspectionMedia
            .Include(m => m.Mission)
            .Include(m => m.Tower)
            .Include(m => m.AnalysisRuns)
            .Include(m => m.DetectedAnomalies)
                .ThenInclude(a => a.Category)
            .Include(m => m.DetectedAnomalies)
                .ThenInclude(a => a.AnalysisRun)
            .FirstOrDefaultAsync(m => m.Id == id);
    }

    public async Task<IReadOnlyList<InspectionMedia>> GetByMissionIdWithDetailsAsync(Guid missionId)
    {
        return await _context.InspectionMedia
            .Include(m => m.Mission)
            .Include(m => m.Tower)
            .Include(m => m.AnalysisRuns)
            .Include(m => m.DetectedAnomalies)
                .ThenInclude(a => a.Category)
            .Include(m => m.DetectedAnomalies)
                .ThenInclude(a => a.AnalysisRun)
            .Where(m => m.MissionId == missionId)
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .ToListAsync();
    }

    public Task<DateTime?> GetLastCapturedAtByTowerAsync(Guid towerId, CancellationToken cancellationToken = default)
        => GetLastCapturedAtAsync(_context.InspectionMedia.AsNoTracking().Where(m => m.TowerId == towerId), cancellationToken);

    public Task<DateTime?> GetLastCapturedAtBySpanAsync(Guid spanId, CancellationToken cancellationToken = default)
    {
        // Media không có cột SpanId: lần kiểm tra khoảng cột = media đã sinh bất thường gắn vào khoảng cột đó.
        var media = _context.InspectionMedia.AsNoTracking()
            .Where(m => _context.DetectedAnomalies.Any(a => a.SpanId == spanId && a.MediaId == m.Id));
        return GetLastCapturedAtAsync(media, cancellationToken);
    }

    private async Task<DateTime?> GetLastCapturedAtAsync(IQueryable<InspectionMedia> query, CancellationToken cancellationToken)
    {
        if (_context.CurrentUser is { IsAuthenticated: true } current && !RegionScope.IsSystemAdmin(current))
        {
            var ids = MissionScope.Operational(_context, current).Select(m => m.Id);
            query = query.Where(m => m.MissionId.HasValue && ids.Contains(m.MissionId.Value));
        }
        return await query.MaxAsync(m => (DateTime?)m.CapturedAt, cancellationToken);
    }
}

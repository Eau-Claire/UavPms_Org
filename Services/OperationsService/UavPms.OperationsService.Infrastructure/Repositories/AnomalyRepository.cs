using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;

namespace UavPms.OperationsService.Infrastructure.Repositories;

public class AnomalyRepository : GenericRepository<DetectedAnomaly>, IAnomalyRepository
{
    private readonly GeographicAccessFilter? _access;

    public AnomalyRepository(ApplicationDbContext context, GeographicAccessFilter? access = null) : base(context)
    {
        _access = access;
    }

    public async Task<DetectedAnomaly?> GetByIdWithDetailAsync(Guid id)
    {
        return await _context.DetectedAnomalies
            .Include(a => a.Media)
            .Include(a => a.Category)
            .Include(a => a.Analyst)
            .Include(a => a.Tower)
            .Include(a => a.AnalysisRun)
            .FirstOrDefaultAsync(a => a.Id == id);
    }

    public async Task<IReadOnlyList<DetectedAnomaly>> GetAllWithDetailsAsync()
    {
        return await _context.DetectedAnomalies
            .Include(a => a.Media)
            .Include(a => a.Category)
            .Include(a => a.Analyst)
            .Include(a => a.Tower)
            .Include(a => a.AnalysisRun)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<DetectedAnomaly>> GetPendingWithDetailsAsync()
    {
        return await _context.DetectedAnomalies
            .Include(a => a.Media)
            .Include(a => a.Category)
            .Include(a => a.Analyst)
            .Include(a => a.Tower)
            .Include(a => a.AnalysisRun)
            .Where(a => a.ValidationStatus == DetectedAnomaly.StatusInReview || a.ValidationStatus == DetectedAnomaly.StatusPending)
            .ToListAsync();
    }

    public Task<(IReadOnlyList<DetectedAnomaly> Items, int TotalCount)> GetByTowerIdPagedAsync(
        Guid towerId, string? validationStatus, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken cancellationToken = default)
        => GetHistoryPagedAsync(a => a.TowerId == towerId, validationStatus, from, to, page, pageSize, cancellationToken);

    public Task<(IReadOnlyList<DetectedAnomaly> Items, int TotalCount)> GetBySpanIdPagedAsync(
        Guid spanId, string? validationStatus, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken cancellationToken = default)
        => GetHistoryPagedAsync(a => a.SpanId == spanId, validationStatus, from, to, page, pageSize, cancellationToken);

    public Task<IReadOnlyDictionary<string, int>> CountByTowerGroupedByStatusAsync(Guid towerId, CancellationToken cancellationToken = default)
        => CountHistoryByStatusAsync(a => a.TowerId == towerId, cancellationToken);

    public Task<IReadOnlyDictionary<string, int>> CountBySpanGroupedByStatusAsync(Guid spanId, CancellationToken cancellationToken = default)
        => CountHistoryByStatusAsync(a => a.SpanId == spanId, cancellationToken);

    // Cột và khoảng cột dùng chung một truy vấn lịch sử, chỉ khác điều kiện tài sản (TowerId hoặc SpanId).
    private async Task<(IReadOnlyList<DetectedAnomaly> Items, int TotalCount)> GetHistoryPagedAsync(
        Expression<Func<DetectedAnomaly, bool>> ofAsset, string? validationStatus, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = HistoryAnomalies().Where(ofAsset).Where(a => a.SupersededById == null);
        if (!string.IsNullOrWhiteSpace(validationStatus)) query = query.Where(a => a.ValidationStatus == validationStatus);
        if (from.HasValue) query = query.Where(a => a.CreatedAt >= from.Value);
        if (to.HasValue) query = query.Where(a => a.CreatedAt <= to.Value);

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .Include(a => a.Media)
            .Include(a => a.Category)
            .Include(a => a.AnalysisRun)
            .OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);
        return (items, total);
    }

    private async Task<IReadOnlyDictionary<string, int>> CountHistoryByStatusAsync(
        Expression<Func<DetectedAnomaly, bool>> ofAsset, CancellationToken cancellationToken)
    {
        return await HistoryAnomalies()
            .Where(ofAsset).Where(a => a.SupersededById == null)
            .GroupBy(a => a.ValidationStatus)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, cancellationToken);
    }

    private IQueryable<DetectedAnomaly> HistoryAnomalies()
    {
        var query = _context.DetectedAnomalies.AsNoTracking();
        return _access?.ApplyToAnomalies(query) ?? query;
    }
}

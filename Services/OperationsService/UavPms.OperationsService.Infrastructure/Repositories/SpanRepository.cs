using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;

namespace UavPms.OperationsService.Infrastructure.Repositories;

public class SpanRepository : GenericRepository<Span>, ISpanRepository
{
    private readonly GeographicAccessFilter _access;

    public SpanRepository(ApplicationDbContext context, GeographicAccessFilter access) : base(context)
    {
        _access = access;
    }

    public async Task<(IReadOnlyList<Span> Items, int TotalCount)> GetPagedAsync(
        int page,
        int pageSize,
        Guid? regionId,
        Guid? transmissionLineId,
        bool includeInactive,
        string? search,
        string? sortBy = null,
        string? sortOrder = null,
        CancellationToken cancellationToken = default)
    {
        var query = _access.ApplyToSpans(_context.Spans.AsNoTracking());

        if (!includeInactive)
        {
            query = query.Where(s => s.IsActive);
        }

        if (regionId.HasValue)
        {
            var lineIdsInRegion = _context.TransmissionLines.AsNoTracking()
                .Where(l => l.RegionId == regionId.Value)
                .Select(l => l.Id);
            query = query.Where(s => lineIdsInRegion.Contains(s.TransmissionLineId));
        }

        if (transmissionLineId.HasValue)
        {
            query = query.Where(s => s.TransmissionLineId == transmissionLineId.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(s => s.SpanCode.ToLower().Contains(term)
                || (s.FromTower != null && s.FromTower.TowerCode.ToLower().Contains(term))
                || (s.ToTower != null && s.ToTower.TowerCode.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var ordered = ApplySorting(query, sortBy, sortOrder);
        var items = await ordered
            .Include(s => s.TransmissionLine)
            .Include(s => s.FromTower)
            .Include(s => s.ToTower)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<Span?> GetAccessibleByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        // FR-009: bỏ lọc Span.IsActive để truy vấn lịch sử vẫn đọc được khoảng cột đã ngắt kết nối.
        return await _access.ApplyToSpans(_context.Spans.AsNoTracking())
            .Include(s => s.TransmissionLine)
            .Include(s => s.FromTower)
            .Include(s => s.ToTower)
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<Span>> GetActiveByLineIdAsync(Guid transmissionLineId, bool track = true, CancellationToken cancellationToken = default)
    {
        var query = track ? _context.Spans : _context.Spans.AsNoTracking();
        return await query
            .Include(s => s.FromTower)
            .Include(s => s.ToTower)
            .Where(s => s.TransmissionLineId == transmissionLineId && s.IsActive)
            .OrderBy(s => s.SequenceOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Span>> GetAllByLineIdAsync(Guid transmissionLineId, bool track = true, CancellationToken cancellationToken = default)
    {
        var query = track ? _context.Spans : _context.Spans.AsNoTracking();
        return await query
            .Include(s => s.FromTower)
            .Include(s => s.ToTower)
            .Where(s => s.TransmissionLineId == transmissionLineId && !s.IsDeleted)
            .OrderBy(s => s.SequenceOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Span>> GetActiveAdjacentToTowerAsync(Guid towerId, bool track = true, CancellationToken cancellationToken = default)
    {
        var query = track ? _context.Spans : _context.Spans.AsNoTracking();
        return await query
            .Include(s => s.FromTower)
            .Include(s => s.ToTower)
            .Where(s => s.IsActive && (s.FromTowerId == towerId || s.ToTowerId == towerId))
            .ToListAsync(cancellationToken);
    }

    public Task AddRangeAsync(IEnumerable<Span> spans, CancellationToken cancellationToken = default) =>
        _context.Spans.AddRangeAsync(spans, cancellationToken);

    private static IOrderedQueryable<Span> ApplySorting(IQueryable<Span> query, string? sortBy, string? sortOrder)
    {
        if (string.Equals(sortBy, "sequenceOrder", StringComparison.OrdinalIgnoreCase))
        {
            var desc = string.Equals(sortOrder, "desc", StringComparison.OrdinalIgnoreCase);
            return desc
                ? query.OrderByDescending(s => s.SequenceOrder).ThenByDescending(s => s.Id)
                : query.OrderBy(s => s.SequenceOrder).ThenBy(s => s.Id);
        }

        // C-05 / Q6: mặc định CreatedAt DESC kèm tie-breaker Id DESC.
        return query.OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id);
    }
}

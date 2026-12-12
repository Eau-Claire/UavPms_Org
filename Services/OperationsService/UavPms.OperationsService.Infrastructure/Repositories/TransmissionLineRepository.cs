using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;

namespace UavPms.OperationsService.Infrastructure.Repositories;

public class TransmissionLineRepository : GenericRepository<TransmissionLine>, ITransmissionLineRepository
{
    private readonly GeographicAccessFilter _access;

    public TransmissionLineRepository(ApplicationDbContext context, GeographicAccessFilter access) : base(context)
    {
        _access = access;
    }

    public async Task<(IReadOnlyList<TransmissionLine> Items, int TotalCount)> GetPagedAsync(
        int page,
        int pageSize,
        Guid? regionId,
        bool? isActive,
        string? search,
        string? sortBy = null,
        string? sortOrder = null,
        CancellationToken cancellationToken = default,
        bool includeInactive = false)
    {
        var query = _access.ApplyToTransmissionLines(_context.TransmissionLines.AsNoTracking());

        if (regionId.HasValue)
        {
            query = query.Where(l => l.RegionId == regionId.Value);
        }

        if (isActive.HasValue)
        {
            query = query.Where(l => l.IsActive == isActive.Value);
        }
        else if (!includeInactive)
        {
            query = query.Where(l => l.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(l => l.LineCode.ToLower().Contains(term)
                || l.Name.ToLower().Contains(term));
        }

        var totalCount = await query.CountAsync(cancellationToken);

        IOrderedQueryable<TransmissionLine> ordered = ApplySorting(query, sortBy, sortOrder);
        var items = await ordered
            .Include(l => l.Region)
            .Include(l => l.Towers)
            .Include(l => l.Spans)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<TransmissionLine?> GetAccessibleDetailByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _access.ApplyToTransmissionLines(_context.TransmissionLines.AsNoTracking())
            .AsSplitQuery()
            .Include(l => l.Region)
            .Include(l => l.Towers)
                .ThenInclude(t => t.Region)
            .Include(l => l.Spans)
                .ThenInclude(s => s.FromTower)
            .Include(l => l.Spans)
                .ThenInclude(s => s.ToTower)
            .FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
    }

    public async Task<TransmissionLine?> GetByIdUnscopedAsync(Guid id, bool track = true, CancellationToken cancellationToken = default)
    {
        if (track)
        {
            return await _context.TransmissionLines.FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
        }

        return await _context.TransmissionLines.AsNoTracking()
            .AsSplitQuery()
            .Include(l => l.Region)
            .Include(l => l.Towers)
            .Include(l => l.Spans)
            .FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<TransmissionLine>> GetByCodesUnscopedAsync(IEnumerable<string> lineCodes, CancellationToken cancellationToken = default)
    {
        var normalized = lineCodes
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim().ToLower())
            .Distinct()
            .ToList();

        if (normalized.Count == 0)
        {
            return Array.Empty<TransmissionLine>();
        }

        return await _context.TransmissionLines.AsNoTracking()
            .Include(l => l.Region)
            .Where(l => normalized.Contains(l.LineCode.ToLower()))
            .ToListAsync(cancellationToken);
    }

    public Task<bool> LineCodeExistsAsync(string lineCode, Guid? excludeId = null, CancellationToken cancellationToken = default)
    {
        var normalized = lineCode.Trim().ToLower();
        return _context.TransmissionLines
            .AnyAsync(l => l.LineCode.ToLower() == normalized && (!excludeId.HasValue || l.Id != excludeId.Value), cancellationToken);
    }

    public Task<bool> HasNonDeletedTowersAsync(Guid lineId, CancellationToken cancellationToken = default) =>
        _context.Towers.AnyAsync(t => t.TransmissionLineId == lineId && !t.IsDeleted, cancellationToken);

    public Task<bool> HasProjectsAsync(Guid lineId, CancellationToken cancellationToken = default) =>
        _context.InspectionProjects.IgnoreQueryFilters().AnyAsync(p => p.TransmissionLineId == lineId, cancellationToken);

    private static IOrderedQueryable<TransmissionLine> ApplySorting(IQueryable<TransmissionLine> query, string? sortBy, string? sortOrder)
    {
        var desc = !string.Equals(sortOrder, "asc", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(sortBy, "lineCode", StringComparison.OrdinalIgnoreCase))
        {
            return desc
                ? query.OrderByDescending(l => l.LineCode).ThenByDescending(l => l.Id)
                : query.OrderBy(l => l.LineCode).ThenBy(l => l.Id);
        }

        if (string.Equals(sortBy, "name", StringComparison.OrdinalIgnoreCase))
        {
            return desc
                ? query.OrderByDescending(l => l.Name).ThenByDescending(l => l.Id)
                : query.OrderBy(l => l.Name).ThenBy(l => l.Id);
        }

        // C-05 / Q6: mặc định CreatedAt DESC kèm tie-breaker Id DESC.
        return query.OrderByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id);
    }
}

using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;

namespace UavPms.OperationsService.Infrastructure.Repositories;

public class TowerRepository : GenericRepository<Tower>, ITowerRepository
{
    private readonly GeographicAccessFilter _access;

    public TowerRepository(ApplicationDbContext context, GeographicAccessFilter access) : base(context)
    {
        _access = access;
    }

    public async Task<IReadOnlyList<Tower>> GetTowersInBoundingBoxAsync(double minLat, double minLng, double maxLat, double maxLng)
    {
        var geometryFactory = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);
        var envelope = new Envelope(minLng, maxLng, minLat, maxLat);
        var box = geometryFactory.ToGeometry(envelope);

        return await _access.ApplyToTowers(_context.Towers)
            .Where(t => t.Geom != null && t.Geom.Within(box))
            .ToListAsync();
    }

    public async Task<IReadOnlyList<Tower>> GetTowersWithinDistanceAsync(double latitude, double longitude, double distanceInMeters)
    {
        var accessibleTowerIds = _access.ApplyToTowers(_context.Towers.AsNoTracking()).Select(t => t.Id);
        return await _context.Towers
            .FromSqlInterpolated($"SELECT * FROM \"Towers\" WHERE \"IsDeleted\" = false AND ST_DWithin(\"Geom\"::geography, ST_SetSRID(ST_Point({longitude}, {latitude}), 4326)::geography, {distanceInMeters})")
            .Where(t => accessibleTowerIds.Contains(t.Id))
            .ToListAsync();
    }

    public async Task<(IReadOnlyList<Tower> Items, int TotalCount)> GetTowersPagedAsync(
        int page,
        int pageSize,
        Guid? regionId,
        string? search,
        Guid? transmissionLineId = null,
        bool? isActive = null,
        string? sortBy = null,
        string? sortOrder = null,
        bool includeInactive = false)
    {
        var query = _access.ApplyToTowers(_context.Towers.AsNoTracking().Where(t => !t.IsDeleted));

        if (regionId.HasValue)
        {
            query = query.Where(t => t.RegionId == regionId.Value || t.Region!.ParentId == regionId.Value);
        }

        if (transmissionLineId.HasValue)
        {
            query = query.Where(t => t.TransmissionLineId == transmissionLineId.Value);
        }

        if (isActive.HasValue)
        {
            query = query.Where(t => t.IsActive == isActive.Value);
        }
        else if (!includeInactive)
        {
            query = query.Where(t => t.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(t => t.TowerCode.ToLower().Contains(term)
                || (t.Address != null && t.Address.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync();
        var ordered = ApplySorting(query, sortBy, sortOrder);
        var items = await ordered
            .Include(t => t.Region)
            .Include(t => t.TransmissionLine)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<Tower?> GetAccessibleByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _access.ApplyToTowers(_context.Towers.AsNoTracking())
            .Include(t => t.Region)
            .Include(t => t.TransmissionLine)
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
    }

    public async Task<Tower?> GetByIdUnscopedAsync(Guid id, bool track = true, CancellationToken cancellationToken = default)
    {
        if (track)
        {
            return await _context.Towers.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        }

        return await _context.Towers.AsNoTracking()
            .Include(t => t.Region)
            .Include(t => t.TransmissionLine)
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
    }

    public Task<bool> ExistsInLineAsync(Guid transmissionLineId, string towerCode, Guid? excludeTowerId = null, CancellationToken cancellationToken = default)
    {
        var normalized = towerCode.Trim().ToLower();
        return _context.Towers.AnyAsync(
            t => t.TransmissionLineId == transmissionLineId
                && t.TowerCode.ToLower() == normalized
                && (!excludeTowerId.HasValue || t.Id != excludeTowerId.Value),
            cancellationToken);
    }

    public async Task<IReadOnlyList<Tower>> GetByLineIdUnscopedAsync(
        Guid transmissionLineId,
        bool activeOnly = false,
        bool track = true,
        CancellationToken cancellationToken = default)
    {
        var query = (track ? _context.Towers : _context.Towers.AsNoTracking())
            .Where(t => t.TransmissionLineId == transmissionLineId);

        if (activeOnly)
        {
            query = query.Where(t => t.IsActive);
        }

        return await query
            .OrderBy(t => t.SequenceOrder)
            .ThenBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Tower>> GetTowersIntersectingAsync(
        Polygon polygon,
        Guid? regionId,
        Guid? transmissionLineId = null,
        CancellationToken cancellationToken = default)
    {
        // Boundary points are selectable, hence Intersects rather than Within.
        var query = _access.ApplyToTowers(_context.Towers.AsNoTracking())
            .Include(t => t.TransmissionLine)
            .Where(t => t.Geom != null && t.Geom.Intersects(polygon));
        if (regionId.HasValue)
            query = query.Where(t => t.RegionId == regionId.Value);
        if (transmissionLineId.HasValue)
            query = query.Where(t => t.TransmissionLineId == transmissionLineId.Value);
        return await query.OrderBy(t => t.SequenceOrder).ThenBy(t => t.TowerCode).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> GetAllTowerCodesAsync(CancellationToken cancellationToken = default) =>
        await _context.Towers.IgnoreQueryFilters().AsNoTracking().Select(t => t.TowerCode).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<string>> GetCodesByRegionAsync(Guid regionId, CancellationToken cancellationToken = default) =>
        await _context.Towers.AsNoTracking()
            .Where(t => t.RegionId == regionId)
            .Select(t => t.TowerCode)
            .ToListAsync(cancellationToken);

    private static IOrderedQueryable<Tower> ApplySorting(IQueryable<Tower> query, string? sortBy, string? sortOrder)
    {
        if (string.Equals(sortBy, "sequenceOrder", StringComparison.OrdinalIgnoreCase))
        {
            var desc = string.Equals(sortOrder, "desc", StringComparison.OrdinalIgnoreCase);
            return desc
                ? query.OrderByDescending(t => t.SequenceOrder).ThenByDescending(t => t.Id)
                : query.OrderBy(t => t.SequenceOrder).ThenBy(t => t.Id);
        }

        // C-05 / Q6: mặc định CreatedAt DESC kèm tie-breaker Id DESC.
        return query.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id);
    }
}

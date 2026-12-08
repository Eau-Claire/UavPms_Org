using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Infrastructure.Persistence;

namespace UavPms.OperationsService.Infrastructure.Repositories;

public class RegionRepository : GenericRepository<Region>, IRegionRepository
{
    public RegionRepository(ApplicationDbContext context) : base(context)
    {
    }

    public async Task<(IReadOnlyList<Region> Items, int TotalCount)> GetRegionsPagedAsync(
        int page,
        int pageSize,
        string? searchTerm,
        bool includeInactive = false,
        string? type = null,
        Guid? parentId = null)
    {
        var query = ReadQuery.Where(r => !r.IsDeleted);

        if (!includeInactive)
        {
            query = query.Where(r => r.IsActive);
        }

        if (!string.IsNullOrEmpty(searchTerm))
        {
            query = query.Where(r => r.Name.Contains(searchTerm));
        }

        if (!string.IsNullOrWhiteSpace(type))
        {
            query = query.Where(r => r.Type == type);
        }

        if (parentId.HasValue)
        {
            query = query.Where(r => r.ParentId == parentId.Value);
        }

        int totalCount = await query.CountAsync();

        var items = await query
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, totalCount);
    }

    public Task<Region?> GetByIdUnscopedAsync(Guid id, CancellationToken cancellationToken = default) =>
        _context.Regions.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted, cancellationToken);

    public async Task<bool> HasActiveAssetsOrChildrenAsync(Guid regionId, CancellationToken cancellationToken = default)
    {
        if (await _context.TransmissionLines.AnyAsync(l => l.RegionId == regionId && !l.IsDeleted && l.IsActive, cancellationToken))
            return true;
        if (await _context.Towers.AnyAsync(t => t.RegionId == regionId && !t.IsDeleted && t.IsActive, cancellationToken))
            return true;
        if (await _context.Uavs.AnyAsync(u => u.AssignedRegionId == regionId && !u.IsDeleted && u.OperationalStatus != DroneOperationalStatus.Unavailable, cancellationToken))
            return true;
        if (await _context.InspectionProjects.AnyAsync(p => p.RegionId == regionId && !p.IsDeleted && p.Status != InspectionProjectStatus.Completed && p.Status != InspectionProjectStatus.Cancelled, cancellationToken))
            return true;

        return await _context.Regions.AnyAsync(r => r.ParentId == regionId && !r.IsDeleted && r.IsActive, cancellationToken);
    }

    public Task<bool> CodeExistsAsync(string code, Guid? excludeId)
    {
        // Index unique trên Code tính mọi dòng, nên kiểm tra phải bỏ cả bộ lọc xóa mềm lẫn phạm vi vùng của người gọi.
        return _context.Regions
            .IgnoreQueryFilters()
            .AnyAsync(r => r.Code == code && (excludeId == null || r.Id != excludeId.Value));
    }
}

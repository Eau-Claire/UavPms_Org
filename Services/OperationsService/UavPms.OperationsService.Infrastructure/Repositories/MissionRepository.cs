using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Repositories;

public class MissionRepository : GenericRepository<Mission>, IMissionRepository
{
    public MissionRepository(ApplicationDbContext context) : base(context)
    {
    }

    public override async Task<Mission?> GetByIdAsync(Guid id, bool track = true) =>
        await (track ? ReadQuery : ReadQuery.AsNoTracking())
            .Include(m => m.Project)
            .FirstOrDefaultAsync(m => m.Id == id);

    public async Task<(IReadOnlyList<Mission> Items, int TotalCount)> GetMissionsPagedAsync(
        int page,
        int pageSize,
        string? search,
        string? status,
        string? sortBy = "createdAt",
        bool sortDescending = true,
        string? priority = null)
    {
        // Danh sách vận hành: chỉ nhiệm vụ người gọi được xem, không gồm nhiệm vụ standalone (spec §4, §4B).
        var query = MissionScope.Operational(_context, _context.CurrentUser)
            .Include(m => m.Assignments.Where(a => a.Status == MissionAssignmentStatus.Active)).ThenInclude(a => a.User)
            .Include(m => m.PriorityDefects).ThenInclude(p => p.Category)
            .Include(m => m.Project)
            .Include(m => m.Region)
            .Include(m => m.Manager)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(m => m.Title.Contains(search) ||
                                     m.Description.Contains(search) ||
                                     m.MissionCode.Contains(search));
        }

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<MissionStatus>(status, true, out var parsedStatus))
        {
            query = query.Where(m => m.Status == parsedStatus);
        }

        if (!string.IsNullOrWhiteSpace(priority) && Enum.TryParse<MissionPriority>(priority, true, out var parsedPriority))
        {
            query = query.Where(m => m.Priority == parsedPriority);
        }

        query = ApplySorting(query, sortBy, sortDescending);

        var totalCount = await query.CountAsync();
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();
        
        return (items, totalCount);
    }

    private static IQueryable<Mission> ApplySorting(
        IQueryable<Mission> query,
        string? sortBy,
        bool sortDescending)
    {
        var normalizedSortBy = (sortBy ?? "createdAt").Trim().ToLowerInvariant();

        return normalizedSortBy switch
        {
            "priority" => sortDescending
                ? query.OrderByDescending(m => m.Priority)
                       .ThenBy(m => m.PlannedStart)
                       .ThenBy(m => m.CreatedAt)
                : query.OrderBy(m => m.Priority)
                       .ThenBy(m => m.PlannedStart)
                       .ThenBy(m => m.CreatedAt),
            "title" => sortDescending
                ? query.OrderByDescending(m => m.Title)
                : query.OrderBy(m => m.Title),
            "status" => sortDescending
                ? query.OrderByDescending(m => m.Status)
                : query.OrderBy(m => m.Status),
            "missioncode" or "mission_code" => sortDescending
                ? query.OrderByDescending(m => m.MissionCode)
                : query.OrderBy(m => m.MissionCode),
            _ => sortDescending
                ? query.OrderByDescending(m => m.CreatedAt)
                : query.OrderBy(m => m.CreatedAt)
        };
    }

    public async Task<IReadOnlyList<Mission>> GetMissionsByAssignedUserAsync(Guid userId)
    {
        // Người tạo nhiệm vụ đã mất vùng thì không còn thấy nhiệm vụ đó (không bypass phạm vi vùng).
        var current = _context.CurrentUser;
        var roles = current?.Roles ?? Array.Empty<string>();
        var assignedIds = MissionScope.AssignedMissionIds(_context, userId, roles);
        var readsManaged = RegionScope.HasRole(roles, UserRoles.Manager) || RegionScope.HasRole(roles, UserRoles.SystemAdmin);
        return await MissionScope.Operational(_context, current)
            .AsNoTracking()
            .Include(m => m.PriorityDefects).ThenInclude(p => p.Category)
            .Include(m => m.Manager)
            .Include(m => m.Uav)
            .Include(m => m.Project)
            .Include(m => m.Region)
            .Include(m => m.Assignments.Where(a => a.Status == MissionAssignmentStatus.Active)).ThenInclude(a => a.User)
            .Where(m => (m.Status != MissionStatus.Draft && assignedIds.Contains(m.Id)) ||
                (readsManaged && m.ManagerId == userId && m.RegionId != null))
            .OrderByDescending(m => m.CreatedAt)
            .ToListAsync();
    }

    public async Task<Mission?> GetMissionDetailsByIdAsync(Guid id)
    {
        return await _context.Missions
            .AsSplitQuery()
            .Include(m => m.PriorityDefects).ThenInclude(p => p.Category)
            .Include(m => m.Manager)
            .Include(m => m.Uav)
            .Include(m => m.Project)
            .Include(m => m.Region)
            .Include(m => m.Assignments).ThenInclude(a => a.User)
            .Include(m => m.CheckIns)
            .Include(m => m.MissionTargets)
                .ThenInclude(t => t.Tower)
            .Include(m => m.MissionSpans.Where(s => !s.IsDeleted))
            .FirstOrDefaultAsync(m => m.Id == id);
    }

    public Task<bool> CurrentUserCanViewAsync(Guid missionId, CancellationToken cancellationToken) =>
        MissionScope.Visible(_context, _context.CurrentUser).AnyAsync(m => m.Id == missionId, cancellationToken);

    public async Task CancelActiveBookingsAsync(Guid missionId, CancellationToken cancellationToken = default)
    {
        var bookings = await _context.ResourceBookings
            .Where(b => b.MissionId == missionId && b.Status == ResourceBookingStatus.Active)
            .ToListAsync(cancellationToken);
        foreach (var booking in bookings)
        {
            booking.Status = ResourceBookingStatus.Cancelled;
            booking.UpdatedAt = DateTime.UtcNow;
        }
    }

    public Task<bool> UserCanManageAsync(Guid missionId, Guid userId, bool global, CancellationToken cancellationToken)
    {
        if (global) return Task.FromResult(true);
        return _context.Missions.AnyAsync(m => m.Id == missionId &&
            _context.UserGeographicScopes.Any(s => s.UserId == userId && s.RegionId == m.RegionId), cancellationToken);
    }

    public Task SetPriorityDefectsAsync(Mission mission, IEnumerable<string>? categoryCodes, CancellationToken cancellationToken = default)
        => ApplyPriorityDefectsAsync(_context, mission, categoryCodes, cancellationToken);

    /// <summary>Resolves category codes/names to DefectCategories and replaces mission.PriorityDefects.</summary>
    internal static async Task ApplyPriorityDefectsAsync(ApplicationDbContext context, Mission mission, IEnumerable<string>? categoryCodes, CancellationToken cancellationToken)
    {
        var keys = (categoryCodes ?? Enumerable.Empty<string>())
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim().ToLower())
            .Distinct()
            .ToList();

        var categories = keys.Count == 0
            ? new List<DefectCategory>()
            : await context.DefectCategories
                .Where(c => keys.Contains(c.CategoryCode.ToLower()) || keys.Contains(c.CategoryName.ToLower()))
                .ToListAsync(cancellationToken);

        mission.PriorityDefects.Clear();
        foreach (var category in categories)
        {
            mission.PriorityDefects.Add(new MissionPriorityDefect { MissionId = mission.Id, CategoryId = category.Id, Category = category });
        }
    }

    // Kiểm tra trên toàn bộ nhiệm vụ (không lọc theo người gọi): guard xóa phải thấy cả nhiệm vụ ngoài phạm vi xem.
    public Task<bool> HasUnfinishedMissionForTowerAsync(Guid towerId, CancellationToken cancellationToken = default) =>
        _context.MissionTargets.AnyAsync(t => t.TowerId == towerId && !t.IsDeleted
            && t.Mission != null && !t.Mission.IsDeleted
            && t.Mission.Status != MissionStatus.Completed && t.Mission.Status != MissionStatus.Cancelled, cancellationToken);

    public Task<bool> HasUnfinishedMissionForAnyTowerAsync(IReadOnlyCollection<Guid> towerIds, CancellationToken cancellationToken = default)
    {
        if (towerIds.Count == 0)
        {
            return Task.FromResult(false);
        }

        return _context.MissionTargets.AnyAsync(t => towerIds.Contains(t.TowerId) && !t.IsDeleted
            && t.Mission != null && !t.Mission.IsDeleted
            && t.Mission.Status != MissionStatus.Completed && t.Mission.Status != MissionStatus.Cancelled, cancellationToken);
    }

    public async Task<bool> HasUnfinishedMissionForLineAsync(Guid transmissionLineId, CancellationToken cancellationToken = default)
    {
        var towerIds = await _context.Towers
            .Where(t => t.TransmissionLineId == transmissionLineId && !t.IsDeleted)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);

        return await HasUnfinishedMissionForAnyTowerAsync(towerIds, cancellationToken);
    }

    public Task<bool> HasUnfinishedMissionInRegionAsync(Guid regionId, CancellationToken cancellationToken = default) =>
        _context.Missions.AnyAsync(m => m.RegionId == regionId && !m.IsDeleted
            && m.Status != MissionStatus.Completed && m.Status != MissionStatus.Cancelled, cancellationToken);
}

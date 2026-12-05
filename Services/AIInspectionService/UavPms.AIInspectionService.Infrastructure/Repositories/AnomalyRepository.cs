using Microsoft.EntityFrameworkCore;
using UavPms.AIInspectionService.Domain.Common;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Infrastructure.Persistence;

namespace UavPms.AIInspectionService.Infrastructure.Repositories;

public class AnomalyRepository : GenericRepository<DetectedAnomaly>, IAnomalyRepository
{
    public AnomalyRepository(ApplicationDbContext context) : base(context)
    {
    }

    public async Task<DetectedAnomaly?> GetByIdWithDetailAsync(Guid id)
    {
        return await _context.DetectedAnomalies
            .Include(a => a.Media)
                .ThenInclude(m => m!.Mission)
            .Include(a => a.Category)
            .Include(a => a.Analyst)
            .Include(a => a.AnalysisRun)
            .Include(a => a.Tower)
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
    /// Lọc theo vùng nhiệm vụ và phân công; đổi cột không được mở rộng quyền xem.
    /// </summary>
    private IQueryable<DetectedAnomaly> WithDetails(MissionVisibility visibility)
    {
        var query = _context.DetectedAnomalies
            .Include(a => a.Media)
                .ThenInclude(m => m!.Mission)
            .Include(a => a.Category)
            .Include(a => a.Analyst)
            .Include(a => a.AnalysisRun)
            .Include(a => a.Tower)
            .AsQueryable();
        if (visibility.All)
            return query;

        var userId = visibility.UserId;
        var regionIds = visibility.RegionIds;
        var assignedRegionIds = visibility.AssignedRegionIds;
        var assignmentRoles = visibility.AssignmentRoles;
        return query.Where(a =>
            (visibility.CanViewStandalone && a.Media!.Mission!.ManagerId == userId &&
                a.Media.Mission.MissionCode.StartsWith(Mission.StandaloneCodePrefix)) ||
            (!a.Media!.Mission!.MissionCode.StartsWith(Mission.StandaloneCodePrefix) &&
                a.Media.Mission.RegionId != null &&
                (regionIds.Contains(a.Media.Mission.RegionId.Value) ||
                 (assignedRegionIds.Contains(a.Media.Mission.RegionId.Value) &&
                  a.Media.Mission.Assignments.Any(s => s.UserId == userId &&
                      s.Status == MissionAssignment.ActiveStatus && assignmentRoles.Contains(s.AssignmentRole.ToUpper()))))));
    }

    public async Task<IReadOnlyList<DetectedAnomaly>> GetByTowerIdWithDetailsAsync(Guid towerId)
    {
        return await _context.DetectedAnomalies
            .Include(a => a.Media)
                .ThenInclude(m => m!.Mission)
            .Include(a => a.Category)
            .Include(a => a.Analyst)
            .Include(a => a.AnalysisRun)
            .Include(a => a.Tower)
            .Where(a => a.TowerId == towerId && a.SupersededById == null)
            .ToListAsync();
    }
}

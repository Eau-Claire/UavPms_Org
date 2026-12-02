using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using UavPms.AIInspectionService.Application.Features.Anomalies;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Infrastructure.Persistence;

namespace UavPms.AIInspectionService.Infrastructure.Services;

/// <summary>
/// FR-012 cho lỗi trong video: cột mục tiêu gần nhất của nhiệm vụ theo Haversine, hòa thì lấy sequence nhỏ hơn, không giới
/// hạn bán kính (lỗi giữa khoảng cột vẫn gắn cột gần nhất). Cùng quy tắc với ảnh EXIF ở OperationsService.
/// </summary>
public sealed class MissionTowerLocator : IMissionTowerLocator
{
    private readonly ApplicationDbContext _db;

    public MissionTowerLocator(ApplicationDbContext db) => _db = db;

    public async Task<Guid?> NearestTowerAsync(Guid missionId, double latitude, double longitude, CancellationToken cancellationToken)
    {
        // Một nhiệm vụ chỉ có vài chục cột mục tiêu: lấy tọa độ rồi tính khoảng cách trong bộ nhớ.
        var targets = await (
                from target in _db.MissionTargets.AsNoTracking()
                join tower in _db.Towers.AsNoTracking() on target.TowerId equals tower.Id
                where target.MissionId == missionId && tower.Geom != null
                select new { target.TowerId, target.Sequence, tower.Geom })
            .ToListAsync(cancellationToken);

        var origin = new Point(longitude, latitude) { SRID = 4326 };
        return targets
            .OrderBy(t => GetAnomalyTowerSuggestionsQueryHandler.HaversineMeters(origin, t.Geom as Point ?? t.Geom!.Centroid))
            .ThenBy(t => t.Sequence)
            .Select(t => (Guid?)t.TowerId)
            .FirstOrDefault();
    }
}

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

    public async Task<Guid?> NearestSpanAsync(Guid missionId, double latitude, double longitude, CancellationToken cancellationToken)
    {
        // Chỉ xét khoảng cột mà nhiệm vụ thực sự bay qua: cả hai cột đầu mút đều là cột mục tiêu.
        var targetTowerIds = _db.MissionTargets.AsNoTracking()
            .Where(target => target.MissionId == missionId)
            .Select(target => target.TowerId);
        var spans = await _db.Spans.AsNoTracking()
            .Where(span => span.IsActive && span.Geom != null &&
                           targetTowerIds.Contains(span.FromTowerId) && targetTowerIds.Contains(span.ToTowerId))
            .Select(span => new { span.Id, span.SequenceOrder, span.Geom })
            .ToListAsync(cancellationToken);

        return spans
            .Select(span => new { span.Id, span.SequenceOrder, Distance = DistanceToLineMeters(latitude, longitude, span.Geom!) })
            .OrderBy(span => span.Distance)
            .ThenBy(span => span.SequenceOrder)
            .Select(span => (Guid?)span.Id)
            .FirstOrDefault();
    }

    /// <summary>
    /// Khoảng cách điểm tới đường dây (mét): chiếu phẳng quanh điểm lỗi theo kinh độ/vĩ độ, đủ chính xác ở cự ly một khoảng cột (vài trăm mét).
    /// </summary>
    private static double DistanceToLineMeters(double latitude, double longitude, LineString line)
    {
        const double metersPerDegree = 111_320d;
        var lngScale = metersPerDegree * Math.Cos(latitude * Math.PI / 180d);
        var nearest = double.MaxValue;
        var coords = line.Coordinates;
        for (var i = 0; i + 1 < coords.Length; i++)
        {
            var ax = (coords[i].X - longitude) * lngScale;
            var ay = (coords[i].Y - latitude) * metersPerDegree;
            var bx = (coords[i + 1].X - longitude) * lngScale;
            var by = (coords[i + 1].Y - latitude) * metersPerDegree;
            nearest = Math.Min(nearest, DistanceFromOriginToSegment(ax, ay, bx, by));
        }
        return nearest;
    }

    private static double DistanceFromOriginToSegment(double ax, double ay, double bx, double by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var lengthSquared = dx * dx + dy * dy;
        var t = lengthSquared == 0 ? 0 : Math.Clamp(-(ax * dx + ay * dy) / lengthSquared, 0, 1);
        var px = ax + t * dx;
        var py = ay + t * dy;
        return Math.Sqrt(px * px + py * py);
    }
}

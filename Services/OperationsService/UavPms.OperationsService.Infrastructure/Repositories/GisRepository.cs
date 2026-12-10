using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.LinearReferencing;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Gis.Infrastructure;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Repositories;

public class GisRepository : IGisRepository
{
    private const string EmergencyAlertStatus = "Open";
    private const string EmergencyAlertPriority = "Emergency";

    private readonly ApplicationDbContext _context;
    private readonly GeographicAccessFilter _access;
    public GisRepository(ApplicationDbContext context, GeographicAccessFilter access)
    {
        _context = context;
        _access = access;
    }

    public async Task<GisInfrastructureResponse> GetInfrastructureAsync(GisInfrastructureQuery request, CancellationToken ct)
    {
        var towers = _access.ApplyToTowers(_context.Towers.AsNoTracking()).Where(x => x.IsActive && x.Geom != null);
        var linesQuery = _access.ApplyToTransmissionLines(_context.TransmissionLines.AsNoTracking()).Where(l => l.IsActive);

        if (request.AdministrativeAreaId.HasValue)
        {
            var regionId = request.AdministrativeAreaId.Value;
            if (!await _access.ApplyToRegions(_context.Regions).AsNoTracking().AnyAsync(x => x.Id == regionId, ct))
                throw new NotFoundException("AdministrativeArea", regionId);
            towers = towers.Where(x => x.RegionId == regionId || x.Region!.ParentId == regionId);
            linesQuery = linesQuery.Where(l => l.RegionId == regionId || l.Region!.ParentId == regionId);
        }

        var towerDtos = await towers
            .Select(x => new GisTowerDto(
                x.Id,
                x.TowerCode,
                x.RegionId,
                x.TowerType,
                x.Address,
                x.Geom!.Coordinate.Y,
                x.Geom.Coordinate.X,
                x.TransmissionLineId,
                x.SequenceOrder,
                x.IsActive))
            .ToListAsync(ct);

        var lineDtos = await linesQuery
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Id)
            .Select(l => new GisLineDto(l.Id, l.RegionId, l.LineCode, l.Name, l.VoltageKv, l.IsActive))
            .ToListAsync(ct);

        var spans = _access.ApplyToSpans(_context.Spans.AsNoTracking());
        if (request.AdministrativeAreaId is Guid areaId)
            spans = spans.Where(s => s.TransmissionLine!.RegionId == areaId || s.TransmissionLine.Region!.ParentId == areaId);

        // Bản đồ vận hành mặc định chỉ vẽ các Span đang active (FR-009).
        var rawSpans = await spans
            .Where(s => s.IsActive && s.Geom != null && s.TransmissionLine!.IsActive)
            .OrderBy(s => s.SequenceOrder)
            .Select(s => new SpanProjection(
                s.Id,
                s.TransmissionLineId,
                s.FromTowerId,
                s.ToTowerId,
                s.SpanCode,
                s.SequenceOrder,
                s.Geom!,
                s.LengthMeters))
            .ToListAsync(ct);

        var towerById = towerDtos.ToDictionary(t => t.Id);
        var spanById = rawSpans.ToDictionary(s => s.Id);
        var spanMidpoints = await ResolveSpanMidpointsAsync(rawSpans, ct);
        var rawAnomalies = await LoadScopedAnomaliesAsync(towerById.Keys.ToList(), spanById.Keys.ToList(), ct);

        var openSpanStats = rawAnomalies
            .Where(a => a.SpanId.HasValue && IsOpenAnomaly(a.ValidationStatus))
            .GroupBy(a => a.SpanId!.Value)
            .ToDictionary(
                g => g.Key,
                g => (Count: g.Count(), MaxSeverity: g.Max(x => x.SeverityWeight * 5)));

        var spanDtos = rawSpans
            .Select(s =>
            {
                var hasStats = openSpanStats.TryGetValue(s.Id, out var stats);
                return new GisSpanDto(
                    s.Id,
                    s.TransmissionLineId,
                    s.FromTowerId,
                    s.ToTowerId,
                    s.SpanCode,
                    s.SequenceOrder,
                    ExtractLineCoordinates(s.Geom),
                    s.LengthMeters,
                    hasStats ? stats.Count : 0,
                    hasStats ? stats.MaxSeverity : null);
            })
            .ToList();

        var anomalies = new List<GisAnomalyDto>(rawAnomalies.Count);
        var alerts = new List<GisAlertDto>();
        foreach (var anomaly in rawAnomalies)
        {
            if (!TryResolveAnchor(anomaly, towerById, spanById, spanMidpoints, out var anchor))
                continue;

            var isEmergency = AnomalySeverityRules.IsEmergency(anomaly.IsEmergencyClass, anomaly.Severity);

            // Giữ latitude/longitude là tọa độ neo tài sản để FE không vẽ lệch theo GPS thô.
            anomalies.Add(new GisAnomalyDto(
                anomaly.Id,
                anomaly.Id,
                anomaly.TowerId,
                anchor.TowerCode,
                anomaly.CategoryName,
                anomaly.SeverityWeight * 5,
                anchor.Latitude,
                anchor.Longitude,
                anomaly.ValidationStatus,
                anomaly.ConfidenceScore,
                anomaly.ImageUrl,
                anomaly.CreatedAt,
                anchor.TargetAssetType,
                anchor.SpanId,
                anchor.SpanCode,
                anchor.TransmissionLineId,
                anchor.Latitude,
                anchor.Longitude,
                isEmergency));

            if (!IsOpenEmergencyAlert(anomaly, isEmergency))
                continue;

            // Cảnh báo khẩn cấp = sự cố loại khẩn còn mở (FR-013: không còn sinh EmergencyAlert legacy nên không đọc bảng đó).
            alerts.Add(new GisAlertDto(
                anomaly.Id,
                anomaly.Id,
                anomaly.TowerId,
                anchor.TowerCode,
                anchor.Latitude,
                anchor.Longitude,
                EmergencyAlertStatus,
                EmergencyAlertPriority,
                anomaly.CategoryName,
                anomaly.CreatedAt,
                anchor.TargetAssetType,
                anchor.SpanId,
                anchor.SpanCode,
                anchor.TransmissionLineId,
                anchor.Latitude,
                anchor.Longitude,
                isEmergency));
        }

        return new(towerDtos)
        {
            Lines = lineDtos,
            Spans = spanDtos,
            Anomalies = anomalies,
            Alerts = alerts
        };
    }

    private async Task<List<AnomalyProjection>> LoadScopedAnomaliesAsync(
        IReadOnlyCollection<Guid> towerIds,
        IReadOnlyCollection<Guid> spanIds,
        CancellationToken ct)
    {
        if (towerIds.Count == 0 && spanIds.Count == 0)
            return [];

        return await _access.ApplyToAnomalies(_context.DetectedAnomalies.AsNoTracking())
            .Where(a => a.SupersededById == null
                && ((a.TowerId != null && towerIds.Contains(a.TowerId.Value))
                    || (a.SpanId != null && spanIds.Contains(a.SpanId.Value))))
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Select(a => new AnomalyProjection(
                a.Id,
                a.TowerId,
                a.SpanId,
                a.Category != null ? a.Category.CategoryName : string.Empty,
                a.Category != null ? a.Category.SeverityWeight : 0d,
                a.Category != null && a.Category.IsEmergencyClass,
                a.Severity,
                a.ValidationStatus,
                a.ConfidenceScore,
                a.ImageUrl,
                a.CreatedAt))
            .ToListAsync(ct);
    }

    private async Task<Dictionary<Guid, (double Latitude, double Longitude)>> ResolveSpanMidpointsAsync(
        IReadOnlyCollection<SpanProjection> spans,
        CancellationToken ct)
    {
        if (spans.Count == 0)
            return new Dictionary<Guid, (double Latitude, double Longitude)>();

        if (_context.Database.IsNpgsql())
        {
            var spanIds = spans.Select(s => s.Id).ToArray();
            var rows = await _context.Database
                .SqlQuery<SpanMidpointRow>($"""
                    SELECT "Id" AS "SpanId",
                           ST_Y(ST_LineInterpolatePoint("Geom", 0.5)) AS "Latitude",
                           ST_X(ST_LineInterpolatePoint("Geom", 0.5)) AS "Longitude"
                    FROM "Spans"
                    WHERE "Id" = ANY({spanIds}) AND "Geom" IS NOT NULL
                    """)
                .ToListAsync(ct);
            return rows.ToDictionary(r => r.SpanId, r => (r.Latitude, r.Longitude));
        }

        // Fallback tương đương toán học cho EF InMemory unit test khi không có PostGIS.
        return spans.ToDictionary(
            s => s.Id,
            s =>
            {
                var pt = s.Geom.Length > 0
                    ? new LengthIndexedLine(s.Geom).ExtractPoint(s.Geom.Length * 0.5)
                    : s.Geom.Coordinate;
                return (pt.Y, pt.X);
            });
    }

    private static bool TryResolveAnchor(
        AnomalyProjection anomaly,
        IReadOnlyDictionary<Guid, GisTowerDto> towerById,
        IReadOnlyDictionary<Guid, SpanProjection> spanById,
        IReadOnlyDictionary<Guid, (double Latitude, double Longitude)> spanMidpoints,
        out AssetAnchor anchor)
    {
        if (anomaly.SpanId.HasValue
            && spanById.TryGetValue(anomaly.SpanId.Value, out var span)
            && spanMidpoints.TryGetValue(span.Id, out var midpoint))
        {
            anchor = new AssetAnchor(
                DetectedAnomaly.AssetTypeSpan,
                null,
                span.Id,
                span.SpanCode,
                span.TransmissionLineId,
                midpoint.Latitude,
                midpoint.Longitude);
            return true;
        }

        if (anomaly.TowerId.HasValue && towerById.TryGetValue(anomaly.TowerId.Value, out var tower))
        {
            anchor = new AssetAnchor(
                DetectedAnomaly.AssetTypeTower,
                tower.Code,
                null,
                null,
                tower.TransmissionLineId,
                tower.Latitude,
                tower.Longitude);
            return true;
        }

        anchor = default!;
        return false;
    }

    private static bool IsOpenAnomaly(string validationStatus) =>
        validationStatus != DetectedAnomaly.StatusRejected
        && validationStatus != DetectedAnomaly.StatusResolved;

    // BE-REQ-210 Q1 Option A: alerts[] chỉ gồm lỗi mở có isEmergency == true (bỏ SeverityWeight >= 4 và HasEmergencyTicket).
    private static bool IsOpenEmergencyAlert(AnomalyProjection anomaly, bool isEmergency) =>
        IsOpenAnomaly(anomaly.ValidationStatus) && isEmergency;

    private static double[][] ExtractLineCoordinates(LineString geom) =>
        geom.Coordinates.Select(c => new[] { c.X, c.Y }).ToArray();

    private sealed record SpanProjection(
        Guid Id,
        Guid TransmissionLineId,
        Guid FromTowerId,
        Guid ToTowerId,
        string SpanCode,
        int SequenceOrder,
        LineString Geom,
        double LengthMeters);

    private sealed record AnomalyProjection(
        Guid Id,
        Guid? TowerId,
        Guid? SpanId,
        string CategoryName,
        double SeverityWeight,
        bool IsEmergencyClass,
        string? Severity,
        string ValidationStatus,
        double ConfidenceScore,
        string? ImageUrl,
        DateTime CreatedAt);

    private sealed record AssetAnchor(
        string TargetAssetType,
        string? TowerCode,
        Guid? SpanId,
        string? SpanCode,
        Guid? TransmissionLineId,
        double Latitude,
        double Longitude);

    private sealed class SpanMidpointRow
    {
        public Guid SpanId { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
    }
}

using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Gis.Infrastructure;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;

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
        var towers = _access.ApplyToTowers(_context.Towers.AsNoTracking()).Where(x => x.Geom != null);
        var linesQuery = _access.ApplyToTransmissionLines(_context.TransmissionLines.AsNoTracking());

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

        var visibleLineIds = linesQuery.Select(l => l.Id);
        // Bản đồ vận hành mặc định chỉ vẽ các Span đang active (FR-009).
        var rawSpans = await _access.ApplyToSpans(_context.Spans.AsNoTracking())
            .Where(s => s.IsActive && s.Geom != null && visibleLineIds.Contains(s.TransmissionLineId))
            .OrderBy(s => s.SequenceOrder)
            .Select(s => new
            {
                s.Id,
                s.TransmissionLineId,
                s.FromTowerId,
                s.ToTowerId,
                s.SpanCode,
                s.SequenceOrder,
                s.Geom,
                s.LengthMeters
            })
            .ToListAsync(ct);

        var spanDtos = rawSpans
            .Select(s => new GisSpanDto(
                s.Id,
                s.TransmissionLineId,
                s.FromTowerId,
                s.ToTowerId,
                s.SpanCode,
                s.SequenceOrder,
                ExtractLineCoordinates(s.Geom!),
                s.LengthMeters))
            .ToList();

        var towerIds = towers.Select(t => t.Id);
        var anomalies = await _context.DetectedAnomalies.AsNoTracking()
            .Where(a => a.TowerId != null && towerIds.Contains(a.TowerId.Value) && a.SupersededById == null)
            .Select(a => new GisAnomalyDto(a.Id, a.Id, a.TowerId, a.Tower!.TowerCode,
                a.Category!.CategoryName, a.Category.SeverityWeight * 5, a.Tower.Geom!.Coordinate.Y, a.Tower.Geom.Coordinate.X,
                a.ValidationStatus, a.ConfidenceScore, a.ImageUrl, a.CreatedAt)).ToListAsync(ct);
        // Cảnh báo khẩn cấp = sự cố loại khẩn còn mở (FR-013: không còn sinh EmergencyAlert legacy nên không đọc bảng đó).
        var alerts = await _context.DetectedAnomalies.AsNoTracking()
            .Where(a => a.TowerId != null && towerIds.Contains(a.TowerId.Value) && a.SupersededById == null)
            .Where(a => a.ValidationStatus != DetectedAnomaly.StatusRejected && a.ValidationStatus != DetectedAnomaly.StatusResolved)
            .Where(a => a.Category!.IsEmergencyClass
                || a.Category.SeverityWeight >= DetectedAnomaly.EmergencySeverityWeight
                || a.MaintenanceTickets.Any(t => t.Priority == TicketPriority.Emergency))
            .Select(a => new GisAlertDto(a.Id, a.Id, a.TowerId, a.Tower!.TowerCode,
                a.Tower.Geom!.Coordinate.Y, a.Tower.Geom.Coordinate.X, EmergencyAlertStatus, EmergencyAlertPriority,
                a.Category!.CategoryName, a.CreatedAt)).ToListAsync(ct);

        return new(towerDtos)
        {
            Lines = lineDtos,
            Spans = spanDtos,
            Anomalies = anomalies,
            Alerts = alerts
        };
    }

    private static double[][] ExtractLineCoordinates(LineString geom) =>
        geom.Coordinates.Select(c => new[] { c.X, c.Y }).ToArray();
}

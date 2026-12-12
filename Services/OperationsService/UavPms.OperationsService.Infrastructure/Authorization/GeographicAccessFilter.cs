using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Authorization;

/// <summary>
/// Applies the single GIS access rule in SQL: default geographic scope (region) OR an active
/// assignment.  It intentionally returns IQueryable so callers cannot accidentally
/// fetch the whole map and filter it in memory.
/// </summary>
public sealed class GeographicAccessFilter
{
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserServices? _currentUser;

    public GeographicAccessFilter(ApplicationDbContext context, ICurrentUserServices? currentUser)
    {
        _context = context;
        _currentUser = currentUser;
    }

    private bool IsSystemAdmin => _currentUser?.IsAuthenticated == true && _currentUser.Roles != null
        && _currentUser.Roles.Contains(UserRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase);

    private bool IsAnonymous => _currentUser is null || !_currentUser.IsAuthenticated || _currentUser.UserId == Guid.Empty;

    // Spec §4: mọi role trừ SystemAdmin chỉ thấy vùng được gán. Manager chưa được gán vùng không còn thấy toàn bộ bản đồ.

    /// <summary>Chỉ vùng được gán trực tiếp (BD-02: không kế thừa vùng con).</summary>
    private IQueryable<Guid> ScopedRegionIds(Guid userId) => RegionScope.RegionIds(_context, userId);

    private IQueryable<Guid> AssignedAssetMissionIds()
    {
        var current = _currentUser!;
        var assignedIds = MissionScope.AssignedMissionIds(_context, current.UserId, current.Roles ?? []);
        return _context.Missions
            .Where(m => m.RegionId != null && m.Status != MissionStatus.Draft && m.Status != MissionStatus.Cancelled &&
                !m.MissionCode.StartsWith(MissionCodes.StandalonePrefix) && assignedIds.Contains(m.Id))
            .Select(m => m.Id);
    }

    /// <summary>
    /// Cột điện ngoài vùng nhưng thuộc nhiệm vụ đang được giao hoặc phiếu bảo trì được giao (thành viên hiện trường).
    /// Người tạo / phụ trách không được ngoại lệ: Manager chỉ thấy theo vùng (spec §4 v2.1).
    /// </summary>
    private IQueryable<Guid> AssignedTowerIds()
    {
        var activeMissionIds = AssignedAssetMissionIds();
        var missionTowerIds = _context.MissionTargets.AsNoTracking()
            .Where(t => activeMissionIds.Contains(t.MissionId))
            .Select(t => t.TowerId);
        var ticketTowerIds = AssignedRepairTickets()
            .Where(t => t.Anomaly!.TowerId != null)
            .Select(t => t.Anomaly!.TowerId!.Value);
        return missionTowerIds.Union(ticketTowerIds);
    }

    private IQueryable<MaintenanceTicket> AssignedRepairTickets()
    {
        var isTechnician = RegionScope.HasRole(_currentUser!, UserRoles.Technician);
        return _context.MaintenanceTickets.AsNoTracking().Where(t => isTechnician && t.TechnicianId == _currentUser!.UserId &&
            t.Status != TicketStatus.Closed && t.Status != TicketStatus.Cancelled);
    }

    public IQueryable<Tower> ApplyToTowers(IQueryable<Tower> towers)
    {
        if (IsSystemAdmin) return towers;
        if (IsAnonymous) return towers.Where(_ => false);
        var userId = _currentUser!.UserId;

        var regionIds = ScopedRegionIds(userId);
        var assignedTowerIds = AssignedTowerIds();
        return towers.Where(tower => regionIds.Contains(tower.RegionId) || assignedTowerIds.Contains(tower.Id));
    }

    public IQueryable<TransmissionLine> ApplyToTransmissionLines(IQueryable<TransmissionLine> lines)
    {
        if (IsSystemAdmin) return lines;
        if (IsAnonymous) return lines.Where(_ => false);
        var regionIds = ScopedRegionIds(_currentUser!.UserId);
        return lines.Where(line => regionIds.Contains(line.RegionId));
    }

    public IQueryable<InspectionProject> ApplyToProjects(IQueryable<InspectionProject> projects)
    {
        if (IsSystemAdmin) return projects;
        if (IsAnonymous) return projects.Where(_ => false);
        var regionIds = ScopedRegionIds(_currentUser!.UserId);
        return projects.Where(project => regionIds.Contains(project.RegionId));
    }

    public IQueryable<Span> ApplyToSpans(IQueryable<Span> spans)
    {
        if (IsSystemAdmin) return spans;
        if (IsAnonymous) return spans.Where(_ => false);
        var regionIds = ScopedRegionIds(_currentUser!.UserId);
        // Lọc theo FK tuyến để vừa đẩy xuống SQL UserGeographicScopes vừa chạy nhất quán trên EF InMemory.
        var scopedLineIds = _context.TransmissionLines.AsNoTracking()
            .Where(l => regionIds.Contains(l.RegionId))
            .Select(l => l.Id);
        // BE-REQ-226 FR-006: nhiệm vụ không còn snapshot span; span thuộc nhiệm vụ khi cả hai đầu là cột mục tiêu.
        var assignedMissionIds = AssignedAssetMissionIds();
        var missionTargets = _context.MissionTargets.AsNoTracking()
            .Where(t => assignedMissionIds.Contains(t.MissionId));
        var ticketSpanIds = AssignedRepairTickets()
            .Where(t => t.Anomaly!.SpanId.HasValue).Select(t => t.Anomaly!.SpanId!.Value);
        return spans.Where(span => scopedLineIds.Contains(span.TransmissionLineId) ||
            missionTargets.Any(from => from.TowerId == span.FromTowerId &&
                missionTargets.Any(to => to.MissionId == from.MissionId && to.TowerId == span.ToTowerId)) ||
            ticketSpanIds.Contains(span.Id));
    }

    // Danh mục vùng không kế thừa quyền xem tài sản từ phân công ngoài vùng.
    public IQueryable<Region> ApplyToRegionCatalog(IQueryable<Region> regions)
    {
        if (IsSystemAdmin) return regions;
        if (IsAnonymous) return regions.Where(_ => false);
        var regionIds = ScopedRegionIds(_currentUser!.UserId);
        return regions.Where(r => regionIds.Contains(r.Id));
    }

    public IQueryable<Region> ApplyToRegions(IQueryable<Region> regions)
    {
        if (IsSystemAdmin) return regions;
        if (IsAnonymous) return regions.Where(_ => false);
        var userId = _currentUser!.UserId;

        var regionIds = ScopedRegionIds(userId);
        var assignedTowerIds = AssignedTowerIds();
        var assignedRegionIds = _context.Towers.AsNoTracking()
            .Where(t => assignedTowerIds.Contains(t.Id))
            .Select(t => t.RegionId);
        return regions.Where(r => regionIds.Contains(r.Id) || assignedRegionIds.Contains(r.Id));
    }

    public IQueryable<MaintenanceTicket> ApplyToTickets(IQueryable<MaintenanceTicket> tickets, bool myQueue = false)
    {
        if (IsAnonymous) return tickets.Where(_ => false);
        if (IsSystemAdmin && !myQueue) return tickets;

        var uid = _currentUser!.UserId;
        var isTechnician = RegionScope.HasRole(_currentUser, UserRoles.Technician);
        var myMissionIds = MissionScope.AssignedMissionIds(_context, uid, [UserRoles.Technician]);
        var regionIds = ScopedRegionIds(uid);
        return tickets.Where(t =>
            (isTechnician && (t.TechnicianId == uid ||
                (myQueue && t.TechnicianId == null && t.Status == TicketStatus.Open &&
                 myMissionIds.Any(id => id == t.MissionId ||
                     (t.MissionId == null && t.Anomaly!.Media != null && t.Anomaly.Media.MissionId == id))))) ||
            (!myQueue &&
                ((t.Anomaly!.Tower != null && regionIds.Contains(t.Anomaly.Tower.RegionId)) ||
                 (t.Anomaly.TowerId == null && t.Anomaly.Span != null && t.Anomaly.Span.TransmissionLine != null &&
                    regionIds.Contains(t.Anomaly.Span.TransmissionLine.RegionId)) ||
                 (t.Anomaly.TowerId == null && t.Anomaly.SpanId == null &&
                    ((t.Mission != null && t.Mission.RegionId.HasValue && regionIds.Contains(t.Mission.RegionId.Value)) ||
                     (t.MissionId == null && t.Anomaly.Media != null && t.Anomaly.Media.Mission != null &&
                        t.Anomaly.Media.Mission.RegionId.HasValue && regionIds.Contains(t.Anomaly.Media.Mission.RegionId.Value)))))));
    }

    public IQueryable<DetectedAnomaly> ApplyToAnomalies(IQueryable<DetectedAnomaly> anomalies)
    {
        if (IsSystemAdmin) return anomalies;
        if (IsAnonymous) return anomalies.Where(_ => false);
        var uid = _currentUser!.UserId;
        var isTechnician = RegionScope.HasRole(_currentUser, UserRoles.Technician);
        var regionIds = ScopedRegionIds(uid);
        var missionIds = MissionScope.Operational(_context, _currentUser).Select(m => m.Id);
        return anomalies.Where(a => a.Media != null && a.Media.MissionId.HasValue
            ? missionIds.Contains(a.Media.MissionId.Value)
            : (a.Tower != null && regionIds.Contains(a.Tower.RegionId)) ||
              (a.Span != null && a.Span.TransmissionLine != null && regionIds.Contains(a.Span.TransmissionLine.RegionId)) ||
              (isTechnician && a.ReportedById.HasValue && a.SourceTicket != null && a.SourceTicket.TechnicianId == uid));
    }
}

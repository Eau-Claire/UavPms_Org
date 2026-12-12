using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Services;

// Chỉ chụp dữ liệu trong giao dịch nghiệp vụ, không render PDF ở Complete/Close.
internal static class ReportSnapshotCapture
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static async Task<Report?> CaptureMissionAsync(ApplicationDbContext db, Mission mission, Guid actor,
        CancellationToken ct, int version = 1, bool assignedRoute = false)
    {
        if (mission.MissionCode.StartsWith(MissionCodes.StandalonePrefix, StringComparison.OrdinalIgnoreCase))
            return null;

        var region = await RegionNameAsync(db, mission.RegionId, ct);
        var project = await ProjectCodeAsync(db, mission.ProjectId, ct);
        var manager = await UserNameAsync(db, mission.ManagerId, ct);
        var participants = await db.Set<MissionAssignment>().AsNoTracking()
            .Where(a => a.MissionId == mission.Id && !a.IsDeleted && a.Status == MissionAssignmentStatus.Active)
            .OrderBy(a => a.AssignmentRole).ThenBy(a => a.UserId)
            .Select(a => new { a.AssignmentRole, a.User!.FullName }).ToListAsync(ct);
        var targets = await db.Set<MissionTarget>().AsNoTracking()
            .Where(t => t.MissionId == mission.Id && !t.IsDeleted).OrderBy(t => t.Sequence)
            .Select(t => new { t.Id, t.Tower!.TowerCode, Line = t.Tower.TransmissionLine == null ? null : t.Tower.TransmissionLine.LineCode, t.InspectionStatus })
            .ToListAsync(ct);
        // Lần Complete chưa SaveChanges: dùng trạng thái tracked để snapshot được ghi cùng giao dịch.
        var trackedTargetStatuses = mission.MissionTargets.ToDictionary(t => t.Id, t => t.InspectionStatus);
        // BE-REQ-226: không còn snapshot span theo nhiệm vụ; lấy span có cả hai đầu là cột mục tiêu tại thời điểm chụp.
        var targetTowerIds = db.Set<MissionTarget>().Where(t => t.MissionId == mission.Id && !t.IsDeleted).Select(t => t.TowerId);
        var spans = await db.Spans.AsNoTracking()
            .Where(s => !s.IsDeleted && targetTowerIds.Contains(s.FromTowerId) && targetTowerIds.Contains(s.ToTowerId))
            .OrderBy(s => s.SequenceOrder).ThenBy(s => s.SpanCode)
            .Select(s => s.SpanCode).ToListAsync(ct);
        var media = await db.InspectionMedia.AsNoTracking().Where(m => m.MissionId == mission.Id && !m.IsDeleted)
            .OrderBy(m => m.Id).Select(m => new { m.Id, m.ReviewStatus, m.AiProcessingStatus }).ToListAsync(ct);
        var defects = await db.DetectedAnomalies.AsNoTracking().Where(a => !a.IsDeleted && a.SupersededById == null
            && a.Media != null && a.Media.MissionId == mission.Id && !a.Media.IsDeleted
            && (a.ValidationStatus == DetectedAnomaly.StatusConfirmed || a.ValidationStatus == DetectedAnomaly.StatusResolved)
            && a.Category != null && a.Category.CategoryCode.ToUpper() != "INSULATOR" && a.Category.CategoryCode.ToUpper() != "NONE")
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new { a.Id, Name = a.Category!.CategoryName, Tower = a.Tower == null ? null : a.Tower.TowerCode,
                Span = a.Span == null ? null : a.Span.SpanCode, a.MediaId }).ToListAsync(ct);

        var date = version == 1 ? mission.EndedAt ?? DateTime.UtcNow : DateTime.UtcNow;
        var sections = new Dictionary<string, string?[]>
        {
            ["Thông tin nhiệm vụ"] = [mission.MissionCode, mission.Title, region, project, manager,
                "Kế hoạch: " + DateTimeText(mission.PlannedStart) + " – " + DateTimeText(mission.PlannedEnd),
                "Thực tế: " + DateTimeText(mission.StartedAt) + " – " + DateTimeText(mission.EndedAt)],
            ["Thành viên"] = participants.Select(x => $"{AssignmentText(x.AssignmentRole)}: {x.FullName}").ToArray(),
            ["Khoảng cột"] = spans.ToArray(),
            ["Khuyết tật đã xác nhận"] = defects.Select(x => $"{x.Name} | {x.Tower ?? x.Span ?? "Chưa ghi nhận tài sản"} | Mã lỗi: {x.Id}").ToArray(),
            ["Minh chứng"] = media.Select(x => $"{x.Id} | AI: {MediaText(x.AiProcessingStatus)} | Thẩm định: {MediaText(x.ReviewStatus)}").ToArray()
        };
        if (assignedRoute)
            sections[ProjectMissionProgressCutover.AssignedRouteSection] = targets
                .Select(x => string.IsNullOrWhiteSpace(x.Line) ? x.TowerCode : $"{x.Line} / {x.TowerCode}").ToArray();
        else
            sections["Cột điện và kết quả kiểm tra"] = targets
                .Select(x => $"{x.Line} / {x.TowerCode}: {TargetText(trackedTargetStatuses.GetValueOrDefault(x.Id, x.InspectionStatus))}").ToArray();

        var report = AddReport(db, ReportType.MissionAudit, mission.Id, mission.RegionId, actor, date, defects.Count, sections, version);
        report.ReportMissions.Add(new ReportMission { MissionId = mission.Id, AddedAt = new DateTimeOffset(date) });
        return report;
    }

    internal static async Task CaptureTicketAsync(ApplicationDbContext db, MaintenanceTicket ticket, Guid actor, CancellationToken ct)
    {
        var asset = await db.DetectedAnomalies.AsNoTracking().Where(a => a.Id == ticket.AnomalyId)
            .Select(a => new { TowerRegion = a.Tower != null ? (Guid?)a.Tower.RegionId : null,
                SpanRegion = a.Span != null ? (Guid?)a.Span.TransmissionLine!.RegionId : null,
                TowerCode = a.Tower != null ? a.Tower.TowerCode : null, SpanCode = a.Span != null ? a.Span.SpanCode : null,
                Category = a.Category != null ? a.Category.CategoryName : null }).SingleOrDefaultAsync(ct);
        var regionId = asset?.TowerRegion ?? asset?.SpanRegion;
        if (!regionId.HasValue && ticket.MissionId.HasValue)
        {
            regionId = await db.Missions.AsNoTracking().Where(m => m.Id == ticket.MissionId.Value)
                .Select(m => m.RegionId).SingleOrDefaultAsync(ct);
        }
        var region = await RegionNameAsync(db, regionId, ct);
        var technician = await UserNameAsync(db, ticket.TechnicianId, ct);
        var verifier = await UserNameAsync(db, actor, ct);
        var proofRows = ticket.MaintenanceProofs.Where(p => !p.IsDeleted).OrderBy(p => p.UploadedAt).ToList();
        var proofs = proofRows
            .Select(p => $"{(p.ProofType == MaintenanceProof.ProofTypeBefore ? "Trước sửa chữa" : "Sau sửa chữa")}: {p.Id}").ToArray();
        var sections = new Dictionary<string, string?[]>
        {
            ["Thông tin phiếu"] = [ticket.TicketCode, region, asset?.TowerCode ?? asset?.SpanCode, asset?.Category, $"Mã khuyết tật: {ticket.AnomalyId}"],
            ["Người thực hiện và nghiệm thu"] = [$"Kỹ thuật viên: {technician ?? "Chưa ghi nhận"}", $"Người nghiệm thu: {verifier ?? "Chưa ghi nhận"}",
                $"Hoàn tất sửa chữa: {DateTimeText(ticket.ActualCompletedAt)}", $"Nghiệm thu: {DateTimeText(ticket.ResolvedAt)}"],
            ["Kết quả sửa chữa"] = [$"Nguyên nhân: {ticket.RootCause}", $"Biện pháp: {ticket.CorrectiveAction}", $"Cách thực hiện: {ticket.ExecutionMethod}", $"Ghi chú nghiệm thu: {ticket.VerificationNotes}"],
            ["Minh chứng"] = proofs
        };
        AddReport(db, ReportType.ClosedTicket, ticket.Id, regionId, actor, ticket.ResolvedAt ?? DateTime.UtcNow, 1, sections, proofs: proofRows.Select(p => new ReportProofReference(p.Id, p.ProofType)).ToList());
    }

    private static Report AddReport(ApplicationDbContext db, ReportType kind, Guid sourceId, Guid? regionId, Guid actor,
        DateTime date, int totalAnomalies, Dictionary<string, string?[]> sections, int version = 1, IReadOnlyList<ReportProofReference>? proofs = null)
    {
        var title = kind == ReportType.MissionAudit ? "BIÊN BẢN KIỂM TRA NHIỆM VỤ BAY" : "BIÊN BẢN NGHIỆM THU PHIẾU BẢO TRÌ";
        var id = Guid.NewGuid();
        var code = $"BC-{id:N}"[..15].ToUpperInvariant();
        var report = new Report
        {
            Id = id, Code = code, Title = title, Type = kind, Status = ReportStatus.Approved,
            SourceId = sourceId, Version = version, RegionId = regionId, CreatedAt = date,
            ApprovedAt = new DateTimeOffset(date), CreatedBy = actor == Guid.Empty ? null : actor,
            Snapshot = JsonSerializer.Serialize(new ReportV3Snapshot(title, code, version, date, totalAnomalies, sections, proofs), Json)
        };
        db.Reports.Add(report);
        return report;
    }

    private static Task<string?> RegionNameAsync(ApplicationDbContext db, Guid? id, CancellationToken ct) =>
        db.Regions.Where(r => r.Id == id).Select(r => (string?)r.Name).SingleOrDefaultAsync(ct);
    private static Task<string?> ProjectCodeAsync(ApplicationDbContext db, Guid? id, CancellationToken ct) =>
        db.InspectionProjects.Where(p => p.Id == id).Select(p => (string?)p.ProjectCode).SingleOrDefaultAsync(ct);
    private static Task<string?> UserNameAsync(ApplicationDbContext db, Guid? id, CancellationToken ct) =>
        db.Set<User>().Where(u => u.Id == id).Select(u => (string?)u.FullName).SingleOrDefaultAsync(ct);
    private static string DateTimeText(DateTime? utc) => utc.HasValue
        ? utc.Value.AddHours(7).ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "Chưa ghi nhận";
    private static string MediaText(string value) => value switch
    {
        "Queued" => "Chờ phân tích", "Processing" => "Đang phân tích", "Completed" => "Đã phân tích",
        "Failed" => "Phân tích không thành công", "Skipped" => "Không phân tích",
        "Pending" => "Chờ thẩm định", "Clean" => "Không phát hiện lỗi", "HasAnomalies" => "Có phát hiện",
        _ => "Chưa ghi nhận"
    };
    private static string AssignmentText(string value) => value switch
    {
        MissionAssignment.InspectorRole => "Kiểm tra viên",
        MissionAssignment.AnalystRole => "Chuyên viên phân tích",
        MissionAssignment.TechnicianRole => "Kỹ thuật viên",
        _ => value
    };
    private static string TargetText(MissionTargetInspectionStatus status) => status switch
    {
        MissionTargetInspectionStatus.Inspected => "Đã kiểm tra",
        MissionTargetInspectionStatus.Skipped => "Bỏ qua",
        _ => "Chưa kiểm tra"
    };
}


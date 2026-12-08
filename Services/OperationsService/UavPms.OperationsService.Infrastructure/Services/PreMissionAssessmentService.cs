using UavPms.OperationsService.Infrastructure.Repositories;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Application.Features.Assessments.Policies;
using UavPms.OperationsService.Application.Features.Projects;
using UavPms.OperationsService.Application.Features.Regions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Application.Common.Interfaces;
using UavPms.OperationsService.Application.Features.Assessments;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;

namespace UavPms.OperationsService.Infrastructure.Services;

public sealed class PreMissionAssessmentService : IPreMissionAssessmentService
{
    private const string WeatherPolicyVersion = "v2.2";
    private readonly ApplicationDbContext _db;
    private readonly ICurrentUserServices _current;
    private readonly IMissionRealtimeNotifier? _notifier;
    private readonly AssessmentWeatherForecast? _weather;

    public PreMissionAssessmentService(
        ApplicationDbContext db, 
        ICurrentUserServices current,
        IMissionRealtimeNotifier? notifier = null,
        AssessmentWeatherForecast? weather = null)
    {
        _db = db;
        _current = current;
        _notifier = notifier;
        _weather = weather;
    }

    public async Task<PreMissionAssessment> CreateAsync(
        Guid regionId,
        DateTime plannedStart,
        DateTime plannedEnd,
        IReadOnlyCollection<Guid> towerIds,
        CancellationToken ct)
    {
        return await CreateAsync(regionId, plannedStart, plannedEnd, towerIds, null, null, ct);
    }

    public async Task<PreMissionAssessment> CreateAsync(
        Guid regionId,
        DateTime plannedStart,
        DateTime plannedEnd,
        IReadOnlyCollection<Guid> towerIds,
        string? boundaryWkt,
        string? idempotencyKey,
        CancellationToken ct,
        int requiredInspectors = 1,
        int requiredAnalysts = 1,
        int requiredTechnicians = 1,
        int maxDronesLimit = 1,
        Guid? projectId = null)
    {
        await RequireManager(ct);

        // MF01 chỉ nhận số lượng theo role; thiếu hoặc < 1 là lỗi 400 trước khi chạm DB.
        EnsureValidHeadcount(requiredInspectors, requiredAnalysts, requiredTechnicians);
        if (maxDronesLimit < 1)
            throw new BusinessRuleException("INVALID_DRONE_COUNT", "maxDronesLimit phải >= 1.");

        // Kiểm tra tồn tại, quyền vùng và điều kiện vùng Cấp 2 đang hoạt động trước khi kiểm tra danh sách cột.
        var region = await _db.Regions.SingleOrDefaultAsync(x => x.Id == regionId, ct)
            ?? throw new NotFoundException("Region", regionId);

        if (!_current.Roles.Contains(UserRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase) &&
            !await _db.UserGeographicScopes.AnyAsync(x => x.UserId == _current.UserId && x.RegionId == regionId, ct))
            throw new ForbiddenException("REGION_MANAGEMENT_SCOPE_REQUIRED");

        RegionOperationalRules.EnsureOperational(region);

        // BR-14: a missing tower list is an empty scope (400), not a NullReferenceException (500).
        if (towerIds == null || towerIds.Count == 0 || towerIds.Any(id => id == Guid.Empty) ||
            towerIds.Count != towerIds.Distinct().Count())
            throw new BusinessRuleException("INVALID_PROPOSED_SCOPE", "Cần chọn ít nhất một cột điện và không được trùng lặp.");

        // Q2 = A: API V3 bắt buộc gắn với Dự án Active (DB giữ ProjectId nullable cho legacy).
        if (!projectId.HasValue || projectId.Value == Guid.Empty)
            throw new BusinessRuleException("PROJECT_REQUIRED", "Bắt buộc chọn dự án (projectId) khi tạo hồ sơ tiền nhiệm vụ.");

        // BR-08: times are stored in UTC. A value without an offset is taken as UTC, one with an offset is converted.
        plannedStart = ToUtc(plannedStart);
        plannedEnd = ToUtc(plannedEnd);
        idempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();

        if (idempotencyKey != null)
        {
            var existing = await FindByIdempotencyKeyAsync(idempotencyKey, ct);
            if (existing != null)
                return await ReplayIdempotentCreateAsync(existing, projectId.Value, regionId, plannedStart, plannedEnd, towerIds, boundaryWkt, new AssessmentHeadcount(requiredInspectors, requiredAnalysts, requiredTechnicians), maxDronesLimit, ct);
        }

        EnsureValidPlannedTime(plannedStart, plannedEnd);

        var project = await EnsureAssessmentProjectConstraintsAsync(
            projectId.Value, regionId, plannedStart, plannedEnd, towerIds, ct);

        var canonicalAssets = await _db.Towers
            .Where(x => towerIds.Contains(x.Id) &&
                        (x.RegionId == regionId || x.Region!.ParentId == regionId))
            .ToListAsync(ct);

        if (canonicalAssets.Count != towerIds.Count)
            throw new ForbiddenException("TOWER_OUTSIDE_MANAGEMENT_SCOPE");

        Geometry? boundary = null;
        if (!string.IsNullOrWhiteSpace(boundaryWkt))
        {
            boundary = SiteFeasibilityPolicy.ParseBoundary(boundaryWkt);
        }

        var siteResult = SiteFeasibilityPolicy.Evaluate(region, canonicalAssets, boundary, towerIds);
        if (!siteResult.IsValid)
            throw new BusinessRuleException(siteResult.ErrorMessage ?? "SITE_FEASIBILITY_FAILED");

        var findingsDict = JsonSerializer.Deserialize<Dictionary<string, object>>(siteResult.FindingsJson) ?? new Dictionary<string, object>();
        findingsDict[AssessmentFindings.InspectorCount] = requiredInspectors;
        findingsDict[AssessmentFindings.AnalystCount] = requiredAnalysts;
        findingsDict[AssessmentFindings.TechnicianCount] = requiredTechnicians;
        findingsDict[AssessmentFindings.MaxDronesLimit] = maxDronesLimit;

        var assessment = new PreMissionAssessment
        {
            ProjectId = project.Id,
            ManagerId = _current.UserId,
            RegionId = regionId,
            PlannedStart = plannedStart,
            PlannedEnd = plannedEnd,
            ProposedBoundary = boundary,
            SiteFeasibilityStatus = siteResult.Status,
            Status = PreMissionAssessmentStatus.Evaluating,
            Findings = JsonSerializer.Serialize(findingsDict),
            EvaluationPolicyVersion = "v2.0",
            IdempotencyKey = idempotencyKey
        };

        assessment.Towers = towerIds
            .Select((id, i) => new PreMissionAssessmentTower
            {
                Assessment = assessment,
                TowerId = id,
                Sequence = i + 1
            })
            .ToList();

        _db.PreMissionAssessments.Add(assessment);
        Audit(assessment.Id, "ASSESSMENT_CREATED");
        try
        {
            await SaveWithConcurrency(ct);
        }
        catch (DbUpdateException ex) when (idempotencyKey != null && IsIdempotencyKeyViolation(ex))
        {
            // A concurrent request with the same key won the insert. Only this unique violation is an idempotency
            // conflict; any other database error propagates.
            _db.ChangeTracker.Clear();
            var existing = await FindByIdempotencyKeyAsync(idempotencyKey, ct);
            if (existing == null)
                throw new BusinessRuleException("IDEMPOTENCY_CONFLICT", "An assessment with the same idempotency key is currently being processed.");

            return await ReplayIdempotentCreateAsync(existing, projectId.Value, regionId, plannedStart, plannedEnd, towerIds, boundaryWkt, new AssessmentHeadcount(requiredInspectors, requiredAnalysts, requiredTechnicians), maxDronesLimit, ct);
        }

        try
        {
            return await EvaluateAsync(assessment.Id, ct);
        }
        catch (Exception ex) when (idempotencyKey != null && IsConcurrentEvaluation(ex))
        {
            // A retry with the same key evaluated this assessment at the same time; return the stored result.
            _db.ChangeTracker.Clear();
            var reloaded = await FindByIdempotencyKeyAsync(idempotencyKey, ct);
            if (reloaded == null)
                throw;
            return reloaded;
        }
    }

    /// <summary>Only a unique violation of the idempotency index (IX_PreMissionAssessments_IdempotencyKey in the
    /// migrations; matched by name part because the production schema was partly hand-patched).</summary>
    private static bool IsIdempotencyKeyViolation(DbUpdateException ex) =>
        ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation } pg &&
        pg.ConstraintName != null &&
        pg.ConstraintName.Contains("IdempotencyKey", StringComparison.OrdinalIgnoreCase) &&
        (pg.TableName == null || pg.TableName == "PreMissionAssessments");

    private Task<PreMissionAssessment?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken ct) =>
        _db.PreMissionAssessments
            .Include(a => a.Project)
            .Include(a => a.Manager)
            .Include(a => a.Mission)
            .Include(x => x.Towers).ThenInclude(a => a.Tower)
            .Include(x => x.PersonnelCandidates).ThenInclude(p => p.User)
            .Include(x => x.DroneCandidates).ThenInclude(d => d.Drone)
            .Include(x => x.Region)
            .SingleOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey, ct);

    /// <summary>
    /// UC-MF01-01 A1: a repeated submission returns the existing assessment. The key belongs to the manager who
    /// created it (the unique index is global, so another manager's key is reported as reused), the payload must be
    /// the same, the caller must still have write access, and an assessment left in Evaluating by a failed
    /// evaluation is evaluated again.
    /// </summary>
    private async Task<PreMissionAssessment> ReplayIdempotentCreateAsync(
        PreMissionAssessment existing,
        Guid projectId,
        Guid regionId,
        DateTime plannedStart,
        DateTime plannedEnd,
        IReadOnlyCollection<Guid> towerIds,
        string? boundaryWkt,
        AssessmentHeadcount requestedHeadcount,
        int requestedDrones,
        CancellationToken ct)
    {
        if (existing.ManagerId != _current.UserId)
            throw new BusinessRuleException("IDEMPOTENCY_KEY_REUSED", "Khóa idempotency đã được dùng cho một yêu cầu khác.");

        var boundary = string.IsNullOrWhiteSpace(boundaryWkt) ? null : SiteFeasibilityPolicy.ParseBoundary(boundaryWkt);
        var sameBoundary = (boundary == null && existing.ProposedBoundary == null) ||
                           (boundary != null && existing.ProposedBoundary != null && boundary.EqualsTopologically(existing.ProposedBoundary));
        var samePayload = existing.ProjectId == projectId &&
                          existing.RegionId == regionId &&
                          SameInstant(existing.PlannedStart, plannedStart) &&
                          SameInstant(existing.PlannedEnd, plannedEnd) &&
                          existing.Towers.Select(t => t.TowerId).ToHashSet().SetEquals(towerIds) &&
                          existing.Towers.Count == towerIds.Count &&
                          sameBoundary &&
                          // Đổi số lượng UAV hoặc nhân sự là một yêu cầu khác.
                          AssessmentFindings.ReadHeadcount(existing.Findings) == requestedHeadcount &&
                          AssessmentFindings.ReadDroneCount(existing.Findings) == requestedDrones;
        if (!samePayload)
            throw new BusinessRuleException("IDEMPOTENCY_KEY_REUSED", "Khóa idempotency đã được dùng với vùng, khung giờ, danh sách cột, Drone hoặc số lượng nhân sự khác.");

        await EnsureManagerHasAssessmentAccessAsync(existing, ct);

        if (existing.Status == PreMissionAssessmentStatus.Evaluating)
        {
            if (await ApplyExpiryAsync(existing, ct))
                return existing;
            try
            {
                return await EvaluateAsync(existing.Id, ct);
            }
            catch (Exception ex) when (IsConcurrentEvaluation(ex))
            {
                // The original request is evaluating the same assessment right now; return its current state.
                _db.ChangeTracker.Clear();
                return await FindByIdempotencyKeyAsync(existing.IdempotencyKey!, ct) ?? existing;
            }
        }

        await ApplyExpiryAsync(existing, ct);
        return existing;
    }

    /// <summary>Two evaluations of one assessment at once: the version check or the candidate unique indexes stop the second.</summary>
    private static bool IsConcurrentEvaluation(Exception ex) =>
        ex is BusinessRuleException { Code: "ASSESSMENT_CONCURRENCY_CONFLICT" } ||
        ex is DbUpdateConcurrencyException ||
        (ex is DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation } pg } &&
         pg.ConstraintName != null &&
         (pg.ConstraintName.StartsWith("IX_PreMissionAssessmentPersonnel_", StringComparison.Ordinal) ||
          pg.ConstraintName.StartsWith("IX_PreMissionAssessmentDrones_", StringComparison.Ordinal)));

    /// <summary>Số lượng nhân sự và UAV nằm trong PreMissionAssessments.Findings (jsonb), không thêm cột DB.</summary>
    /// <summary>Giá trị không truyền (null) được bỏ qua; giá trị có truyền phải >= 1 (FR-005/FR-007).</summary>
    private static void EnsureValidHeadcount(int? inspectors, int? analysts, int? technicians)
    {
        if (inspectors < 1 || analysts < 1 || technicians < 1)
            throw new BusinessRuleException("INVALID_ROLE_HEADCOUNT", "inspectorCount, analystCount và technicianCount phải >= 1.");
    }

    /// <summary>Áp số lượng nhân sự và UAV mới vào Findings trước khi đánh giá lại.</summary>
    private void ApplyRequirementChanges(PreMissionAssessment assessment, ReEvaluateAssessmentRequest changes)
    {
        EnsureValidHeadcount(changes.InspectorCount, changes.AnalystCount, changes.TechnicianCount);
        if (changes.HasLegacyDroneIds)
            throw new BusinessRuleException("MF01_DRONE_IDS_NOT_ALLOWED", "MF01 nhận số lượng UAV qua maxDronesLimit; chọn UAV tại MF02.");
        if (changes.MaxDronesLimit is < 1)
            throw new BusinessRuleException("INVALID_DRONE_COUNT", "maxDronesLimit phải >= 1.");

        var findings = JsonNode.Parse(string.IsNullOrWhiteSpace(assessment.Findings) ? "{}" : assessment.Findings) as JsonObject
            ?? new JsonObject();

        // Luôn ghi đủ 3 khóa chuẩn (giá trị mới hoặc giá trị đang lưu) và bỏ khóa cũ để bản ghi cũ được chuyển sang khóa chuẩn.
        var current = AssessmentFindings.ReadHeadcount(assessment.Findings);
        findings[AssessmentFindings.InspectorCount] = changes.InspectorCount ?? current.Inspectors;
        findings[AssessmentFindings.AnalystCount] = changes.AnalystCount ?? current.Analysts;
        findings[AssessmentFindings.TechnicianCount] = changes.TechnicianCount ?? current.Technicians;
        findings[AssessmentFindings.MaxDronesLimit] = changes.MaxDronesLimit ?? AssessmentFindings.ReadDroneCount(assessment.Findings);
        foreach (var legacyKey in AssessmentFindings.LegacyHeadcountKeys)
            findings.Remove(legacyKey);

        findings.Remove(AssessmentFindings.DroneIds);

        assessment.Findings = findings.ToJsonString();
    }

    /// <summary>Cùng một luật cho tạo phiếu và đổi lịch: kết thúc sau bắt đầu và còn ở tương lai.</summary>
    private static void EnsureValidPlannedTime(DateTime plannedStart, DateTime plannedEnd)
    {
        if (plannedEnd <= plannedStart || plannedEnd <= DateTime.UtcNow)
            throw new BusinessRuleException("INVALID_PLANNED_TIME", "Thời điểm kết thúc phải sau thời điểm bắt đầu và ở tương lai.");
    }

    /// <summary>PostgreSQL keeps microseconds; .NET keeps 100 ns ticks.</summary>
    private static bool SameInstant(DateTime a, DateTime b) =>
        Math.Abs((ToUtc(a) - ToUtc(b)).Ticks) < TimeSpan.TicksPerMillisecond;

    private static DateTime ToUtc(DateTime dt) =>
        dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };

    /// <summary>BR-17 / NS-01: sets an outdated assessment to Expired and audits it. Returns true when it expired now.</summary>
    private async Task<bool> ApplyExpiryAsync(PreMissionAssessment assessment, CancellationToken ct)
    {
        if (!AssessmentExpiryPolicy.CheckAndApplyExpiry(assessment))
            return false;

        Audit(assessment.Id, "ASSESSMENT_EXPIRED");
        await SaveWithConcurrency(ct);
        return true;
    }

    public async Task<PreMissionAssessment> GetAsync(Guid id, CancellationToken ct)
    {
        await RequireAssessmentReader(ct);

        var assessment = await _db.PreMissionAssessments
            .Include(a => a.Project)
            .Include(a => a.Manager)
            .Include(a => a.Mission)
            .Include(x => x.Towers).ThenInclude(a => a.Tower)
            .Include(x => x.PersonnelCandidates).ThenInclude(p => p.User)
            .Include(x => x.DroneCandidates).ThenInclude(d => d.Drone)
            .Include(x => x.Region)
            .SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("PreMissionAssessment", id);

        await EnsureAssessmentReadAccessAsync(assessment, ct);

        await ApplyExpiryAsync(assessment, ct);

        return assessment;
    }

    public async Task<IReadOnlyList<PreMissionAssessment>> ListAsync(CancellationToken ct)
    {
        return await ListAsync(null, ct);
    }

    public Task<IReadOnlyList<PreMissionAssessment>> ListAsync(string? status, CancellationToken ct)
    {
        return ListAsync(status, null, ct);
    }

    public async Task<IReadOnlyList<PreMissionAssessment>> ListAsync(string? status, string? search, CancellationToken ct)
    {
        await RequireAssessmentReader(ct);

        var isGlobal = _current.Roles.Contains(UserRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase);
        // UserGeographicScope.RegionId is non-nullable: there is no "global scope" row; SystemAdmin sees everything.
        var userScopes = isGlobal
            ? new List<Guid>()
            : await _db.UserGeographicScopes
                .Where(x => x.UserId == _current.UserId)
                .Select(x => x.RegionId)
                .ToListAsync(ct);

        IQueryable<PreMissionAssessment> visible = _db.PreMissionAssessments
            .Where(x => isGlobal || userScopes.Contains(x.RegionId));

        // BR-17 / NS-01: expire (and audit) before filtering by status, so ?status=NOT_READY never returns a row
        // that is expired by the time it is read.
        var now = DateTime.UtcNow;
        var due = await visible
            .Where(x => (x.Status == PreMissionAssessmentStatus.Evaluating ||
                         x.Status == PreMissionAssessmentStatus.Ready ||
                         x.Status == PreMissionAssessmentStatus.NotReady) &&
                        ((x.ValidUntil != null && x.ValidUntil <= now) || x.PlannedEnd <= now))
            .ToListAsync(ct);
        if (due.Count > 0)
        {
            foreach (var a in due)
            {
                if (AssessmentExpiryPolicy.CheckAndApplyExpiry(a))
                    Audit(a.Id, "ASSESSMENT_EXPIRED");
            }
            await SaveWithConcurrency(ct);
        }

        var query = visible
            .Include(a => a.Project)
            .Include(a => a.Manager)
            .Include(a => a.Mission)
            .Include(x => x.Towers).ThenInclude(t => t.Tower)
            .Include(x => x.PersonnelCandidates).ThenInclude(p => p.User)
            .Include(x => x.DroneCandidates).ThenInclude(d => d.Drone)
            .Include(x => x.Region)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
        {
            var parsedStatus = NormalizeAssessmentStatusFilter(status);
            if (parsedStatus.HasValue)
            {
                query = query.Where(x => x.Status == parsedStatus.Value);
            }
            else
            {
                query = query.Where(x => false);
            }
        }

        query = ApplySearch(query, search);

        var list = await query
            .OrderByDescending(x => x.CreatedAt)
            .Take(100)
            .ToListAsync(ct);

        // Rows that crossed their validity between the sweep above and this read.
        var expiredAny = false;
        foreach (var a in list)
        {
            if (AssessmentExpiryPolicy.CheckAndApplyExpiry(a))
            {
                Audit(a.Id, "ASSESSMENT_EXPIRED");
                expiredAny = true;
            }
        }

        if (expiredAny)
            await SaveWithConcurrency(ct);

        if (!string.IsNullOrWhiteSpace(status))
        {
            var parsed = NormalizeAssessmentStatusFilter(status);
            list = list.Where(x => x.Status == parsed).ToList();
        }

        return list;
    }

    /// <summary>
    /// Tìm theo mã hiển thị PMA-XXXXXXXX (8 ký tự đầu của Id), tên vùng, mã / tên nhiệm vụ, mã cột hoặc tên Manager.
    /// Mã PMA không lưu thành cột nên so theo tiền tố của Id; lọc trong SQL để phiếu cũ ngoài 100 dòng mới nhất vẫn tìm được.
    /// </summary>
    private static IQueryable<PreMissionAssessment> ApplySearch(IQueryable<PreMissionAssessment> query, string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
            return query;

        var term = search.Trim().ToLowerInvariant();
        var idPrefix = term.StartsWith(AssessmentCodePrefix, StringComparison.Ordinal) ? term[AssessmentCodePrefix.Length..] : term;
        return query.Where(x =>
            (idPrefix.Length > 0 && x.Id.ToString().StartsWith(idPrefix)) ||
            (x.Region != null && x.Region.Name.ToLower().Contains(term)) ||
            (x.Mission != null && (x.Mission.MissionCode.ToLower().Contains(term) || x.Mission.Title.ToLower().Contains(term))) ||
            (x.Manager != null && x.Manager.FullName.ToLower().Contains(term)) ||
            x.Towers.Any(t => t.Tower != null && t.Tower.TowerCode.ToLower().Contains(term)));
    }

    private const string AssessmentCodePrefix = "pma-";

    public static PreMissionAssessmentStatus? NormalizeAssessmentStatusFilter(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return null;

        var clean = status.Trim().Replace("-", "_").ToUpperInvariant();
        return clean switch
        {
            "DRAFT" => PreMissionAssessmentStatus.Evaluating,
            "EVALUATING" => PreMissionAssessmentStatus.Evaluating,
            "READY" => PreMissionAssessmentStatus.Ready,
            "NOT_READY" or "NOTREADY" or "INCOMPLETE" => PreMissionAssessmentStatus.NotReady,
            "EXPIRED" => PreMissionAssessmentStatus.Expired,
            "COMPLETED" or "CONSUMED" => PreMissionAssessmentStatus.Completed,
            "CANCELLED" or "CANCELED" => PreMissionAssessmentStatus.Cancelled,
            _ => Enum.TryParse<PreMissionAssessmentStatus>(clean, true, out var parsed) ? parsed : null
        };
    }

    public Task<PreMissionAssessment> EvaluateAsync(Guid id, CancellationToken ct) =>
        EvaluateCoreAsync(id, null, ct);

    /// <summary>Đánh giá lại; body tùy chọn đổi lịch bay dự kiến và số lượng nhân sự/UAV.</summary>
    public Task<PreMissionAssessment> ReEvaluateAsync(Guid id, ReEvaluateAssessmentRequest? changes, CancellationToken ct) =>
        EvaluateCoreAsync(id, changes, ct);

    private async Task<PreMissionAssessment> EvaluateCoreAsync(Guid id, ReEvaluateAssessmentRequest? changes, CancellationToken ct)
    {
        await RequireManager(ct);

        var assessment = await _db.PreMissionAssessments
            .Include(a => a.Project)
            .Include(a => a.Manager)
            .Include(a => a.Mission)
            .Include(x => x.Towers)
            .Include(x => x.PersonnelCandidates)
            .Include(x => x.DroneCandidates)
            .Include(x => x.Region)
            .SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("PreMissionAssessment", id);

        await EnsureManagerHasAssessmentAccessAsync(assessment, ct);

        if (assessment.Status == PreMissionAssessmentStatus.Completed)
            throw new BusinessRuleException("ASSESSMENT_ALREADY_COMPLETED", "Đánh giá tiền nhiệm vụ đã hoàn thành tạo nhiệm vụ bay.");

        if (assessment.Status == PreMissionAssessmentStatus.Cancelled)
            throw new BusinessRuleException("ASSESSMENT_CANCELLED", "Bản đánh giá đã bị hủy, không thể đánh giá lại.");

        // BR-17: expired assessments cannot be evaluated; the expiry is applied (and audited) first.
        if (assessment.Status == PreMissionAssessmentStatus.Expired || await ApplyExpiryAsync(assessment, ct))
            throw new BusinessRuleException("ASSESSMENT_EXPIRED", "Khung giờ bay hoặc thời hạn của bản đánh giá đã hết hạn, không thể đánh giá lại.");

        // Thay đổi lịch/nhân sự/Drone chỉ áp khi hồ sơ còn mở (đã qua các guard Completed/Cancelled/Expired ở trên).
        if (changes != null)
        {
            // Kiểm tra lịch mới trước khi đổi bất kỳ field nào, để lịch sai không làm bẩn entity.
            var plannedStart = ToUtc(changes.PlannedStart ?? assessment.PlannedStart);
            var plannedEnd = ToUtc(changes.PlannedEnd ?? assessment.PlannedEnd);
            var changesSchedule = changes.PlannedStart.HasValue || changes.PlannedEnd.HasValue;
            if (changesSchedule)
                EnsureValidPlannedTime(plannedStart, plannedEnd);

            ApplyRequirementChanges(assessment, changes);

            // Các bước dưới (booking, UAV, thời tiết) đọc lịch từ entity nên tự tính lại theo lịch mới.
            if (changesSchedule)
            {
                assessment.PlannedStart = plannedStart;
                assessment.PlannedEnd = plannedEnd;
                Audit(assessment.Id, "ASSESSMENT_RESCHEDULED");
            }
        }

        // Step 1: Site Feasibility
        var towerIds = assessment.Towers.OrderBy(x => x.Sequence).Select(x => x.TowerId).ToList();

        if (assessment.ProjectId.HasValue)
        {
            await EnsureAssessmentProjectConstraintsAsync(
                assessment.ProjectId.Value, assessment.RegionId, assessment.PlannedStart, assessment.PlannedEnd, towerIds, ct);
        }
        var towers = await _db.Towers
            .Where(x => towerIds.Contains(x.Id) &&
                        (x.RegionId == assessment.RegionId || x.Region!.ParentId == assessment.RegionId))
            .ToListAsync(ct);

        // Khu vực bị xóa mềm hoặc ngừng hoạt động sau khi tạo hồ sơ không được phép đánh giá tiếp.
        var region = assessment.Region ?? await _db.Regions.SingleOrDefaultAsync(x => x.Id == assessment.RegionId, ct);
        if (region == null || !region.IsActive)
            throw new BusinessRuleException("REGION_INACTIVE", "Khu vực của bản đánh giá không còn hoạt động.");
        var siteResult = SiteFeasibilityPolicy.Evaluate(region, towers, assessment.ProposedBoundary, towerIds);
        assessment.SiteFeasibilityStatus = siteResult.Status;

        // Đọc khóa chuẩn, có fallback khóa cũ cho bản ghi tạo trước BE-REQ-101; ghi lại luôn bằng khóa chuẩn.
        var headcount = AssessmentFindings.ReadHeadcount(assessment.Findings);
        var reqInspectors = headcount.Inspectors;
        var reqAnalysts = headcount.Analysts;
        var reqTechnicians = headcount.Technicians;
        var maxDrones = AssessmentFindings.ReadDroneCount(assessment.Findings);
        var mergedFindings = JsonSerializer.Deserialize<Dictionary<string, object>>(siteResult.FindingsJson) ?? new Dictionary<string, object>();
        AssessmentWeatherForecast.Snapshot? weather = null;
        if (siteResult.IsValid && _weather != null)
        {
            // Ưu tiên điểm nằm trong khu vực đã chọn. Chỉ dùng cột đã xác thực khi vùng thiếu hình học.
            var point = region.Geom?.InteriorPoint;
            Guid? towerId = null;
            if (point is null || point.IsEmpty)
            {
                var tower = towers.First(x => x.Id == towerIds[0]);
                point = tower.Geom?.InteriorPoint;
                towerId = tower.Id;
            }
            // Ngưỡng gió do Admin cấu hình trên System Settings, không viết cứng trong code.
            var maxWind = await MissionResourceGuard.GetPositiveDoubleSettingAsync(
                _db, SettingKeys.AssessmentMaxWindMetersPerSecond, AssessmentWeatherForecast.DefaultMaxWindMetersPerSecond, ct);
            weather = await _weather.EvaluateAsync(region.Id, point, towerId,
                assessment.PlannedStart, assessment.PlannedEnd, maxWind, ct);
            mergedFindings[AssessmentWeatherForecast.FindingsKey] = weather;
            if (weather.reason != null)
            {
                assessment.SiteFeasibilityStatus = ReadinessCheckStatus.Failed;
                mergedFindings["siteFeasibility"] = ReadinessCheckStatus.Failed.ToString();
            }
        }
        mergedFindings[AssessmentFindings.InspectorCount] = reqInspectors;
        mergedFindings[AssessmentFindings.AnalystCount] = reqAnalysts;
        mergedFindings[AssessmentFindings.TechnicianCount] = reqTechnicians;
        mergedFindings[AssessmentFindings.MaxDronesLimit] = maxDrones;
        assessment.Findings = JsonSerializer.Serialize(mergedFindings);

        // Step 2: Clear old candidates (Gap #4)
        if (assessment.PersonnelCandidates.Count > 0)
        {
            _db.PreMissionAssessmentPersonnel.RemoveRange(assessment.PersonnelCandidates);
            assessment.PersonnelCandidates.Clear();
        }
        if (assessment.DroneCandidates.Count > 0)
        {
            _db.PreMissionAssessmentDrones.RemoveRange(assessment.DroneCandidates);
            assessment.DroneCandidates.Clear();
        }

        // Step 3: Evaluate Personnel Candidates (Gap #3 & INF-01 Optimization)
        // BR-18: the candidates are the field users (no SystemAdmin/Manager role). Active users are all listed; an
        // inactive or unverified one is listed only when they have a scope row for the region, so the manager sees
        // USER_INACTIVE for the region's own staff without the list growing with every disabled account.
        // A candidate's scope comes from the candidate's own scope rows, never from the caller's role.
        var nonOperationalRoles = PersonnelEligibilityPolicy.NonFieldRoleNames.ToArray();
        var operationalRoles = PersonnelEligibilityPolicy.FieldRoleNames.ToArray();
        var regionStaffIds = _db.UserGeographicScopes
            .Where(s => s.RegionId == assessment.RegionId)
            .Select(s => s.UserId);

        var candidateUsers = await _db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .Where(x => !x.UserRoles.Any(r => r.Role != null && nonOperationalRoles.Contains(r.Role.RoleName)))
            .Where(x => x.UserRoles.Any(r => r.Role != null && operationalRoles.Contains(r.Role.RoleName)))
            .Where(x => (x.IsEmailVerified && (x.Status == "Active" || x.Status == "Enabled")) &&
                        regionStaffIds.Contains(x.Id))
            .ToListAsync(ct);

        var candidateUserIds = candidateUsers.Select(u => u.Id).ToList();

        var userScopes = await _db.UserGeographicScopes
            .Where(s => candidateUserIds.Contains(s.UserId))
            .ToListAsync(ct);

        var userBookings = await _db.ResourceBookings
            .Where(b => b.UserId.HasValue &&
                        candidateUserIds.Contains(b.UserId.Value) &&
                        b.Status == ResourceBookingStatus.Active &&
                        b.StartAt < assessment.PlannedEnd &&
                        b.EndAt > assessment.PlannedStart)
            .ToListAsync(ct);

        foreach (var user in candidateUsers)
        {
            var candidate = PersonnelEligibilityPolicy.EvaluatePersonnel(
                user,
                assessment.RegionId,
                assessment.PlannedStart,
                assessment.PlannedEnd,
                userScopes,
                userBookings);

            candidate.Assessment = assessment;
            candidate.AssessmentId = assessment.Id;
            candidate.User = user;
            _db.PreMissionAssessmentPersonnel.Add(candidate);
        }

        // Step 4: UAV candidates (BR-20 – BR-22). Same evaluator as GET /drones/eligible: newest completed inspection
        // of any result, valid at the planned start; scope suitability from the real tower corridor.
        var (corridorKm, towerCount) = await DroneReadinessEvaluator.EstimateScopeAsync(_db, assessment.Towers, ct);
        // Chỉ nạp Drone cùng vùng với hồ sơ (mọi role); Drone vùng khác hoặc chưa gắn vùng không vào danh sách.
        var droneResults = await DroneReadinessEvaluator.EvaluateAsync(
            _db, assessment.PlannedStart, assessment.PlannedEnd, corridorKm, towerCount, ct,
            onlyRegionId: assessment.RegionId);

        foreach (var (drone, result) in droneResults)
        {
            var droneCandidate = new PreMissionAssessmentDrone
            {
                Assessment = assessment,
                AssessmentId = assessment.Id,
                Drone = drone,
                DroneId = drone.Id,
                OperationalAvailabilityStatus = result.IsOperationallyAvailable
                    ? ResourceAvailabilityStatus.Available
                    : ResourceAvailabilityStatus.Unavailable,
                TechnicalEligibilityStatus = result.TechnicalEligibility,
                Suitability = result.Scope.Suitability,
                EstimatedFlightsNeeded = result.Scope.EstimatedFlightsNeeded,
                CoverageDistanceKm = result.Scope.MaxCoverageDistanceKm,
                SuitabilityReason = result.Scope.Reason,
                TechnicalHealth = result.TechnicalHealth,
                TechnicalInspectionId = result.LatestInspection?.Id,
                ReasonCode = result.ReasonCode,
                SnapshotAt = DateTime.UtcNow
            };

            _db.PreMissionAssessmentDrones.Add(droneCandidate);
        }

        // Step 5: Overall Status Calculation
        var isSiteFeasible = assessment.SiteFeasibilityStatus == ReadinessCheckStatus.Passed;
        var hasEligibleInspector = assessment.PersonnelCandidates.Count(x => x.IsEligible && string.Equals(x.Role, "Inspector", StringComparison.OrdinalIgnoreCase)) >= reqInspectors;
        var hasEligibleAnalyst = assessment.PersonnelCandidates.Count(x => x.IsEligible && string.Equals(x.Role, "Analyst", StringComparison.OrdinalIgnoreCase)) >= reqAnalysts;
        var hasEligibleTechnician = assessment.PersonnelCandidates.Count(x => x.IsEligible && string.Equals(x.Role, "Technician", StringComparison.OrdinalIgnoreCase)) >= reqTechnicians;
        var hasEligiblePersonnel = hasEligibleInspector && hasEligibleAnalyst && hasEligibleTechnician;
        var hasEligibleDrone = assessment.DroneCandidates.Count(x => x.IsEligible) >= maxDrones;

        var isReady = isSiteFeasible && hasEligiblePersonnel && hasEligibleDrone;
        assessment.Status = isReady ? PreMissionAssessmentStatus.Ready : PreMissionAssessmentStatus.NotReady;
        var validityHours = await MissionResourceGuard.GetAssessmentValidityHoursAsync(_db, ct);
        assessment.ValidUntil = DateTime.UtcNow.AddHours(validityHours);
        assessment.Version++;
        assessment.EvaluationPolicyVersion = weather == null ? "v2.0" : WeatherPolicyVersion;

        var eligibleHealths = assessment.DroneCandidates.Where(x => x.IsEligible).Select(x => x.TechnicalHealth).ToList();
        assessment.OverallTechnicalHealth = eligibleHealths.Contains(TechnicalHealth.Healthy)
            ? TechnicalHealth.Healthy
            : eligibleHealths.Contains(TechnicalHealth.Warning)
                ? TechnicalHealth.Warning
                : TechnicalHealth.Unknown;

        Audit(assessment.Id, "ASSESSMENT_EVALUATED");
        await SaveWithConcurrency(ct);

        if (_notifier != null)
        {
            await _notifier.NotifyAssessmentAsync(new AssessmentRealtimeEventDto
            {
                AssessmentId = assessment.Id.ToString(),
                RegionId = assessment.RegionId.ToString(),
                Type = "AssessmentStatusChanged",
                Status = assessment.Status.ToString(),
                TechnicalHealth = assessment.OverallTechnicalHealth.ToString(),
                WindSpeed = weather?.peakWindMetersPerSecond,
                WindGust = weather?.windGustMs,
                IsMeteoSafe = weather != null && weather.reason == null,
                ActorId = _current.UserId.ToString(),
                ActorName = _current.Username ?? "Manager",
                ActorRole = "MANAGER",
                Timestamp = DateTime.UtcNow,
                Message = $"Thẩm định tiền nhiệm vụ {assessment.Id} đã được đánh giá lại: {assessment.Status}"
            }, ct);
        }

        return assessment;
    }

    public async Task<Mission> CreateMissionFromAssessmentAsync(CreateMissionFromAssessmentRequest request, CancellationToken ct)
    {
        await RequireManager(ct);

        // Gap #19 / UC-MF02-01 A1: a repeated key returns the mission it created, but only for the same manager,
        // assessment, title and UAV; any other reuse of the key is a conflict.
        async Task<Mission?> FindIdempotentReplayAsync()
        {
            var existing = await _db.Missions
                .Include(x => x.Assignments)
                .Include(x => x.MissionTargets)
                .SingleOrDefaultAsync(x => x.IdempotencyKey == request.IdempotencyKey, ct);
            if (existing == null) return null;
            var sameRequest = existing.ManagerId == _current.UserId
                && existing.PreMissionAssessmentId == request.AssessmentId
                && string.Equals(existing.Title, request.Title, StringComparison.Ordinal)
                && existing.UavId == request.DroneIds?.FirstOrDefault();
            if (!sameRequest)
                throw new BusinessRuleException("IDEMPOTENCY_KEY_REUSED", "This idempotency key was already used for another mission request.");
            return existing;
        }

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var replay = await FindIdempotentReplayAsync();
            if (replay != null)
                return replay;
        }

        try
        {
            return await CreateMissionCoreAsync();
        }
        catch (Exception ex) when (!string.IsNullOrWhiteSpace(request.IdempotencyKey) && ex is BusinessRuleException or DbUpdateException)
        {
            // An identical request may have committed meanwhile (the assessment is then used, its people booked, or a
            // constraint refused this insert): the retry gets that mission instead of an error.
            _db.ChangeTracker.Clear();
            var replay = await FindIdempotentReplayAsync();
            if (replay != null)
                return replay;
            throw;
        }

        async Task<Mission> CreateMissionCoreAsync()
        {
            var assessment = await LoadAssessmentForMissionAsync(request.AssessmentId, ct);
            await EnsureManagerHasAssessmentAccessAsync(assessment, ct);

            if (assessment.Status == PreMissionAssessmentStatus.Completed)
                throw new BusinessRuleException("ASSESSMENT_ALREADY_COMPLETED", "Đánh giá tiền nhiệm vụ đã hoàn thành tạo nhiệm vụ bay.");

            // Mỗi hồ sơ một nhiệm vụ: hồ sơ còn Ready mà đã có nháp thì mở nháp để sửa, không tạo nhiệm vụ thứ hai.
            if (await _db.Missions.AnyAsync(x => x.PreMissionAssessmentId == request.AssessmentId && x.Status == MissionStatus.Draft, ct))
                throw new BusinessRuleException(ConflictErrorCodes.AssessmentDraftExists, "Hồ sơ đã có nhiệm vụ nháp; mở nhiệm vụ nháp để sửa và gửi xác nhận.");

            if (await _db.Missions.AnyAsync(x => x.PreMissionAssessmentId == request.AssessmentId, ct))
                throw new BusinessRuleException("ASSESSMENT_ALREADY_COMPLETED", "Đánh giá tiền nhiệm vụ đã hoàn thành tạo nhiệm vụ bay.");

            await EnsureAssessmentUsableAsync(assessment, ct);

            if (request.SaveAsDraft)
                return await SaveDraftMissionAsync(assessment, request, ct);

            var plan = await ValidateDispatchAsync(assessment, request, null, ct);
            var mission = NewMission(assessment, request, MissionStatus.PendingAcceptance);
            AddAssignments(mission, request.Personnel);
            await MissionRepository.ApplyPriorityDefectsAsync(_db, mission, request.PriorityDefects, ct);
            _db.Missions.Add(mission);
            return await CommitDispatchAsync(mission, assessment, request, plan, "MISSION_CREATED_FROM_ASSESSMENT", ct);
        }
    }

    /// <summary>Kết quả kiểm tra đủ điều kiện gửi xác nhận: các giá trị nhiệm vụ cần khi chuyển sang PendingAcceptance.</summary>
    private sealed record DispatchPlan(Uav PrimaryDrone, Guid PrimaryInspectorId, DateTime ConfirmationDeadline, string? ManagerInstructions);

    private async Task<PreMissionAssessment> LoadAssessmentForMissionAsync(Guid assessmentId, CancellationToken ct) =>
        await _db.PreMissionAssessments
            .Include(a => a.Project)
            .Include(a => a.Mission)
            .Include(x => x.Towers)
            .Include(x => x.PersonnelCandidates)
            .Include(x => x.DroneCandidates)
            .SingleOrDefaultAsync(x => x.Id == assessmentId, ct)
        ?? throw new NotFoundException("PreMissionAssessment", assessmentId);

    /// <summary>Hồ sơ phải còn Ready, còn hạn và theo chính sách thời tiết hiện hành mới dùng để lưu nháp hoặc gửi xác nhận.</summary>
    private async Task EnsureAssessmentUsableAsync(PreMissionAssessment assessment, CancellationToken ct)
    {
        // Gap #9: Expiry on use
        if (AssessmentExpiryPolicy.CheckAndApplyExpiry(assessment))
        {
            await _db.SaveChangesAsync(ct);
            throw new BusinessRuleException("ASSESSMENT_EXPIRED");
        }

        if (assessment.Status != PreMissionAssessmentStatus.Ready || assessment.ValidUntil <= DateTime.UtcNow)
            throw new BusinessRuleException("ASSESSMENT_EXPIRED_OR_NOT_READY");

        if (_weather != null && assessment.EvaluationPolicyVersion != WeatherPolicyVersion)
            throw new BusinessRuleException("ASSESSMENT_WEATHER_REEVALUATION_REQUIRED",
                "Cần đánh giá lại dự báo thời tiết cho khung giờ bay.");
    }

    /// <summary>
    /// Toàn bộ luật để nhiệm vụ được gửi xác nhận (BR-18 – BR-31). Chạy lúc tạo thẳng và lúc gửi một bản nháp,
    /// vì lịch, tài khoản và UAV có thể đã đổi từ lúc lưu nháp.
    /// </summary>
    private async Task<DispatchPlan> ValidateDispatchAsync(
        PreMissionAssessment assessment, CreateMissionFromAssessmentRequest request, Guid? excludeMissionId, CancellationToken ct,
        IReadOnlyCollection<Guid>? targetTowerIds = null)
    {
        if (request.Personnel == null || request.Personnel.Count == 0)
            throw new BusinessRuleException("PERSONNEL_ASSIGNMENT_REQUIRED");

        if (request.DroneIds == null || request.DroneIds.Count == 0)
            throw new BusinessRuleException("DRONE_ASSIGNMENT_REQUIRED");

        var effectiveTargetIds = (targetTowerIds is { Count: > 0 }
            ? targetTowerIds
            : assessment.Towers.Select(t => t.TowerId).ToList());
        if (assessment.ProjectId.HasValue)
        {
            await EnsureAssessmentProjectConstraintsAsync(
                assessment.ProjectId.Value, assessment.RegionId, assessment.PlannedStart, assessment.PlannedEnd, effectiveTargetIds, ct);
            await EnsureProjectTowerLockAvailableAsync(assessment.ProjectId.Value, effectiveTargetIds, excludeMissionId, ct);
        }

        // BR-26/BR-28: each person once, exactly one UAV (a mission flies one UAV and books only it), and at least
        // one required member so the mission can ever be accepted (BR-30).
        ValidateSelectionShape(assessment, request.Personnel, request.DroneIds);
        var requiredDrones = AssessmentFindings.ReadDroneCount(assessment.Findings);
        if (request.DroneIds.Count != requiredDrones)
            throw new BusinessRuleException("DRONE_COUNT_MISMATCH", $"Nhiệm vụ cần đúng {requiredDrones} UAV theo hồ sơ đánh giá; đã chọn {request.DroneIds.Count} UAV.");
        if (!request.Personnel.Any(p => p.IsRequired))
            throw new BusinessRuleException("REQUIRED_MEMBER_REQUIRED", "At least one person must be required.");

        // BR-039 / MSG-201: phải có người bắt buộc cho đủ cả 3 vai trò hiện trường.
        var missingRole = MissionAssignment.FirstMissingRequiredRole(request.Personnel.Select(p => (p.Role, p.IsRequired)));
        if (missingRole != null)
            throw new BusinessRuleException("MISSING_REQUIRED_ROLE", $"Nhiệm vụ cần ít nhất một {missingRole} bắt buộc (đủ Inspector, Analyst và Technician).");

        var headcount = AssessmentFindings.ReadHeadcount(assessment.Findings);
        var requiredPersonnel = request.Personnel.Where(p => p.IsRequired).ToList();
        var inspectors = requiredPersonnel.Count(p => string.Equals(p.Role?.Trim(), MissionAssignment.InspectorRole, StringComparison.OrdinalIgnoreCase));
        var analysts = requiredPersonnel.Count(p => string.Equals(p.Role?.Trim(), MissionAssignment.AnalystRole, StringComparison.OrdinalIgnoreCase));
        var technicians = requiredPersonnel.Count(p => string.Equals(p.Role?.Trim(), MissionAssignment.TechnicianRole, StringComparison.OrdinalIgnoreCase));
        if (inspectors < headcount.Inspectors || analysts < headcount.Analysts || technicians < headcount.Technicians)
            throw new BusinessRuleException("MISSING_REQUIRED_ROLE", $"Nhiệm vụ cần ít nhất {headcount.Inspectors} Inspector, {headcount.Analysts} Analyst và {headcount.Technicians} Technician bắt buộc theo hồ sơ MF01.");

        if (request.Priority == MissionPriority.Emergency)
        {
            if (string.IsNullOrWhiteSpace(request.EmergencyReason) || request.EmergencyReason.Trim().Length < 10)
            {
                throw new BusinessRuleException("EMERGENCY_REASON_REQUIRED", "EmergencyReason is required (min 10 characters) when Priority is EMERGENCY.");
            }
        }

        // Gap #10 / BR-18 – BR-20: the candidate snapshot can be hours old, so every person and the UAV are checked
        // again now (account, role, scope, health, availability and BR-19 bookings, read without the soft-delete join).
        var callerIsGlobal = _current.Roles.Contains(UserRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase);
        foreach (var p in request.Personnel)
        {
            var user = await MissionResourceGuard.EnsurePersonEligibleAsync(
                _db, p.UserId, assessment.RegionId, assessment.PlannedStart, assessment.PlannedEnd, excludeMissionId, callerIsGlobal, ct);
            if (!user.UserRoles.Any(r => string.Equals(r.Role?.RoleName, p.Role?.Trim(), StringComparison.OrdinalIgnoreCase)))
                throw new BusinessRuleException("INVALID_ASSIGNMENT_ROLE", $"Nhân sự {p.UserId} không có vai trò {p.Role}.");
        }

        foreach (var dId in request.DroneIds)
        {
            await MissionResourceGuard.EnsureDroneEligibleAsync(
                _db, dId, assessment.PlannedStart, assessment.PlannedEnd, excludeMissionId, assessment.Id, ct);
        }
        var primaryDrone = await MissionResourceGuard.EnsureDroneEligibleAsync(
            _db, request.DroneIds[0], assessment.PlannedStart, assessment.PlannedEnd, excludeMissionId, assessment.Id, ct);

        // BR-31: the confirmation deadline drives the overdue notification; it lies in the future and not after the start.
        var now = DateTime.UtcNow;
        DateTime confirmationDeadline;
        if (request.ConfirmationDeadline.HasValue)
        {
            confirmationDeadline = ToUtc(request.ConfirmationDeadline.Value);
            if (confirmationDeadline <= now)
                throw new BusinessRuleException("INVALID_CONFIRMATION_DEADLINE", "The confirmation deadline must be in the future.");
            if (confirmationDeadline > assessment.PlannedStart)
                throw new BusinessRuleException("INVALID_CONFIRMATION_DEADLINE", "The confirmation deadline must not be after the planned start.");
        }
        else
        {
            var hours = await MissionResourceGuard.GetIntSettingAsync(
                _db, SettingKeys.MissionConfirmationDeadlineHours, MissionResourceGuard.DefaultConfirmationDeadlineHours, ct);
            var byDefault = now.AddHours(hours);
            var cap = assessment.PlannedStart > now ? assessment.PlannedStart : assessment.PlannedEnd;
            confirmationDeadline = byDefault < cap ? byDefault : cap;
        }

        var managerInstructions = TrimInstructions(request.ManagerInstructions);
        var primaryInspectorId = request.Personnel
            .Where(p => string.Equals(p.Role, MissionAssignment.InspectorRole, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.UserId)
            .FirstOrDefault(request.Personnel[0].UserId);

        return new DispatchPlan(primaryDrone, primaryInspectorId, confirmationDeadline, managerInstructions);
    }

    /// <summary>
    /// Luật chung cho lựa chọn đã nhập (dùng cả khi lưu nháp): mỗi người một lần, đúng vai trò hiện trường, nằm trong
    /// danh sách ứng viên đạt của hồ sơ; UAV không trùng, thuộc ứng viên đạt và không quá số UAV hồ sơ cho phép.
    /// </summary>
    private static void ValidateSelectionShape(
        PreMissionAssessment assessment, IReadOnlyList<MissionPersonnelAssignmentRequest> personnel, IReadOnlyList<Guid> droneIds)
    {
        if (personnel.Any(p => p.UserId == Guid.Empty))
            throw new BusinessRuleException("PERSONNEL_ASSIGNMENT_REQUIRED", "Every person needs a UserId.");
        if (personnel.Select(p => p.UserId).Distinct().Count() != personnel.Count)
            throw new BusinessRuleException("DUPLICATE_PERSONNEL", "A person is listed more than once.");
        if (droneIds.Distinct().Count() != droneIds.Count)
            throw new BusinessRuleException("DUPLICATE_DRONE", "A UAV is listed more than once.");

        var requiredDrones = AssessmentFindings.ReadDroneCount(assessment.Findings);
        if (droneIds.Count > requiredDrones)
            throw new BusinessRuleException("DRONE_COUNT_MISMATCH", $"Nhiệm vụ cần đúng {requiredDrones} UAV theo hồ sơ đánh giá; đã chọn {droneIds.Count} UAV.");

        // BR-039 / MSG-201: chỉ nhận 3 vai trò hiện trường.
        var invalidRole = personnel.FirstOrDefault(p => !MissionAssignment.IsFieldRole(p.Role));
        if (invalidRole != null)
            throw new BusinessRuleException("INVALID_ASSIGNMENT_ROLE", $"Vai trò '{invalidRole.Role}' không hợp lệ; chỉ nhận INSPECTOR, ANALYST, TECHNICIAN.");

        // Gap #10: Validate candidates
        foreach (var p in personnel)
        {
            if (!assessment.PersonnelCandidates.Any(x => x.UserId == p.UserId && x.IsEligible))
                throw new BusinessRuleException("RESOURCE_NOT_IN_ASSESSMENT", $"Personnel {p.UserId} is not an eligible candidate in assessment.");
        }

        foreach (var droneId in droneIds)
        {
            if (!assessment.DroneCandidates.Any(x => x.DroneId == droneId && x.IsEligible))
                throw new BusinessRuleException("RESOURCE_NOT_IN_ASSESSMENT", $"Drone {droneId} is not an eligible candidate in assessment.");
        }
    }

    private static string? TrimInstructions(string? instructions)
    {
        var trimmed = string.IsNullOrWhiteSpace(instructions) ? null : instructions.Trim();
        if (trimmed?.Length > MaxManagerInstructionsLength)
            throw new BusinessRuleException("MANAGER_INSTRUCTIONS_TOO_LONG", "Manager instructions are limited to 2,000 characters.");
        return trimmed;
    }

    private const int MaxManagerInstructionsLength = 2000;

    /// <summary>Nhiệm vụ mới gắn hồ sơ: thông tin chung và cột mục tiêu theo thứ tự của hồ sơ.</summary>
    private Mission NewMission(PreMissionAssessment assessment, CreateMissionFromAssessmentRequest request, MissionStatus status)
    {
        var mission = new Mission
        {
            MissionCode = $"MS-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{RandomNumberGenerator.GetInt32(100, 1000)}",
            Title = request.Title,
            Description = request.Description ?? string.Empty,
            ManagerId = _current.UserId,
            ProjectId = assessment.ProjectId,
            RegionId = assessment.RegionId,
            PlannedStart = assessment.PlannedStart,
            PlannedEnd = assessment.PlannedEnd,
            Priority = request.Priority,
            Objective = request.Objective,
            TriggerReason = request.EmergencyReason,
            IsImmediate = request.IsImmediate,
            Status = status,
            PreMissionAssessmentId = assessment.Id,
            Boundary = assessment.ProposedBoundary,
            IdempotencyKey = request.IdempotencyKey
        };

        mission.MissionTargets = assessment.Towers
            .OrderBy(x => x.Sequence)
            .Select(x => new MissionTarget
            {
                MissionId = mission.Id,
                TowerId = x.TowerId,
                Sequence = x.Sequence
            })
            .ToList();
        return mission;
    }

    private void AddAssignments(Mission mission, IEnumerable<MissionPersonnelAssignmentRequest> personnel)
    {
        foreach (var p in personnel)
        {
            var assignment = new MissionAssignment
            {
                MissionId = mission.Id,
                UserId = p.UserId,
                AssignmentRole = p.Role,
                Status = MissionAssignmentStatus.Active,
                ResponseStatus = MissionAssignmentResponse.Pending,
                IsRequired = p.IsRequired,
                AssignedById = _current.UserId,
                AssignedAt = DateTime.UtcNow
            };
            mission.Assignments.Add(assignment);
            // Khóa Guid đã có sẵn: đăng ký Added rõ ràng, nếu không EF coi là bản ghi cũ khi nhiệm vụ nháp đã được track.
            _db.MissionAssignments.Add(assignment);
        }
    }

    /// <summary>
    /// Chuyển nhiệm vụ sang PendingAcceptance: khóa lịch người và UAV, đánh dấu hồ sơ đã dùng, ghi outbox/audit và
    /// báo từng thành viên. Gọi sau khi <see cref="ValidateDispatchAsync"/> đã qua.
    /// </summary>
    private async Task<Mission> CommitDispatchAsync(
        Mission mission, PreMissionAssessment assessment, CreateMissionFromAssessmentRequest request, DispatchPlan plan,
        string auditAction, CancellationToken ct)
    {
        mission.Status = MissionStatus.PendingAcceptance;
        mission.AssignedToUserId = plan.PrimaryInspectorId;
        mission.UavId = plan.PrimaryDrone.Id;
        mission.DroneCode = plan.PrimaryDrone.UavCode;
        mission.ConfirmationDeadline = plan.ConfirmationDeadline;
        mission.ManagerInstructions = plan.ManagerInstructions;

        foreach (var p in request.Personnel)
        {
            _db.ResourceBookings.Add(new ResourceBooking
            {
                MissionId = mission.Id,
                UserId = p.UserId,
                StartAt = assessment.PlannedStart,
                EndAt = assessment.PlannedEnd,
                Status = ResourceBookingStatus.Active
            });
        }
        // Book all UAVs assigned to this mission
        foreach (var dId in request.DroneIds)
        {
            _db.ResourceBookings.Add(new ResourceBooking
            {
                MissionId = mission.Id,
                DroneId = dId,
                StartAt = assessment.PlannedStart,
                EndAt = assessment.PlannedEnd,
                Status = ResourceBookingStatus.Active
            });
        }

        // Complete assessment and link mission
        assessment.Status = PreMissionAssessmentStatus.Completed;
        assessment.Version++;

        // Gap #12: Outbox Event
        _db.OutboxMessages.Add(new OutboxMessage
        {
            MessageType = "MissionCreatedFromAssessment",
            Payload = JsonSerializer.Serialize(new MissionCreatedFromAssessmentEvent
            {
                MissionId = mission.Id,
                AssessmentId = assessment.Id,
                ManagerId = _current.UserId,
                Title = mission.Title,
                PlannedStart = mission.PlannedStart ?? assessment.PlannedStart,
                PlannedEnd = mission.PlannedEnd ?? assessment.PlannedEnd,
                PersonnelCount = request.Personnel.Count,
                DroneCount = request.DroneIds.Count
            }),
            OccurredAt = DateTime.UtcNow
        });

        // Audit & Notification
        Audit(mission.Id, auditAction, "{}", JsonSerializer.Serialize(new
        {
            Priority = mission.Priority.ToString(),
            Objective = mission.Objective.ToString(),
            PriorityDefects = request.PriorityDefects,
            EmergencyReason = mission.TriggerReason,
            IsImmediate = mission.IsImmediate
        }), "Missions");
        foreach (var p in request.Personnel)
        {
            Notify(p.UserId, mission, "MISSION_DISPATCH", p.Role);
        }

        // Snapshot bất biến các Span active kề cột mục tiêu tại thời điểm Dispatch (BE-REQ-202 FR-006).
        await SnapshotAdjacentMissionSpansAsync(mission, ct);

        await SaveTranslatingConstraintsAsync(ct);

        if (_notifier != null)
        {
            await _notifier.NotifyAssessmentAsync(new AssessmentRealtimeEventDto
            {
                AssessmentId = assessment.Id.ToString(),
                RegionId = assessment.RegionId.ToString(),
                Type = "AssessmentCompleted",
                Status = assessment.Status.ToString(),
                ConsumedMissionId = mission.Id.ToString(),
                ConsumedMissionCode = mission.MissionCode,
                ActorId = _current.UserId.ToString(),
                ActorName = _current.Username ?? "Manager",
                ActorRole = "MANAGER",
                Timestamp = DateTime.UtcNow,
                Message = $"Bản thẩm định {assessment.Id} đã hoàn tất và tạo nhiệm vụ {mission.MissionCode ?? mission.Id.ToString()}."
            }, ct);
        }

        return mission;
    }

    private async Task SaveTranslatingConstraintsAsync(CancellationToken ct)
    {
        try
        {
            await SaveWithConcurrency(ct);
        }
        catch (Exception ex) when (DbConstraintErrors.TranslateSaveFailure(ex) is { } translated)
        {
            // A concurrent request won the race on a constraint (BR-28: the whole transaction was rolled back).
            throw translated;
        }
    }

    /// <summary>
    /// Lưu nhiệm vụ ở Draft: chỉ kiểm tra lựa chọn hợp lệ với hồ sơ, cho phép thiếu người/UAV. Không khóa lịch
    /// (UAV ghi bằng booking Draft), không đánh dấu hồ sơ đã dùng, không báo ai: nháp chỉ Manager/SystemAdmin thấy.
    /// </summary>
    private async Task<Mission> SaveDraftMissionAsync(PreMissionAssessment assessment, CreateMissionFromAssessmentRequest request, CancellationToken ct)
    {
        if (assessment.ProjectId.HasValue)
        {
            await EnsureAssessmentProjectConstraintsAsync(
                assessment.ProjectId.Value,
                assessment.RegionId,
                assessment.PlannedStart,
                assessment.PlannedEnd,
                assessment.Towers.Select(t => t.TowerId).ToList(),
                ct);
        }

        var personnel = request.Personnel ?? new List<MissionPersonnelAssignmentRequest>();
        var droneIds = request.DroneIds ?? new List<Guid>();
        ValidateSelectionShape(assessment, personnel, droneIds);

        var mission = NewMission(assessment, request, MissionStatus.Draft);
        ApplyDraftSelection(mission, assessment, personnel, droneIds, request.ConfirmationDeadline, request.ManagerInstructions);
        await MissionRepository.ApplyPriorityDefectsAsync(_db, mission, request.PriorityDefects, ct);
        _db.Missions.Add(mission);
        Audit(mission.Id, "MISSION_DRAFT_SAVED", "{}", "{}", "Missions");
        await SaveTranslatingConstraintsAsync(ct);
        return mission;
    }

    /// <summary>Ghi người và UAV đã chọn vào nháp. UAV đầu danh sách là UAV chính (Mission.UavId), các UAV còn lại ở booking Draft.</summary>
    private void ApplyDraftSelection(
        Mission mission, PreMissionAssessment assessment, IReadOnlyList<MissionPersonnelAssignmentRequest> personnel,
        IReadOnlyList<Guid> droneIds, DateTime? confirmationDeadline, string? managerInstructions)
    {
        mission.AssignedToUserId = personnel
            .Where(p => string.Equals(p.Role, MissionAssignment.InspectorRole, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.UserId)
            .FirstOrDefault(personnel.Count > 0 ? personnel[0].UserId : _current.UserId);
        mission.UavId = droneIds.Count > 0 ? droneIds[0] : null;
        mission.DroneCode = string.Empty;
        mission.ConfirmationDeadline = confirmationDeadline.HasValue ? ToUtc(confirmationDeadline.Value) : null;
        mission.ManagerInstructions = TrimInstructions(managerInstructions);
        AddAssignments(mission, personnel);

        foreach (var droneId in droneIds)
        {
            _db.ResourceBookings.Add(new ResourceBooking
            {
                MissionId = mission.Id,
                DroneId = droneId,
                StartAt = assessment.PlannedStart,
                EndAt = assessment.PlannedEnd,
                Status = ResourceBookingStatus.Draft
            });
        }
    }

    public async Task<Mission> CreateMissionAsync(
        Guid assessmentId,
        string title,
        Guid inspectorId,
        Guid droneId,
        CancellationToken ct)
    {
        var request = new CreateMissionFromAssessmentRequest(
            assessmentId,
            title,
            null,
            new List<MissionPersonnelAssignmentRequest> { new(inspectorId, "INSPECTOR", true) },
            new List<Guid> { droneId }
        );
        return await CreateMissionFromAssessmentAsync(request, ct);
    }

    public async Task<DraftMissionDto> GetDraftMissionAsync(Guid missionId, CancellationToken ct)
    {
        await RequireManager(ct);
        var (mission, assessment) = await LoadDraftAsync(missionId, ct);
        await EnsureManagerHasAssessmentAccessAsync(assessment, ct);
        return ToDraftDto(mission, assessment);
    }

    public async Task<DraftMissionDto> UpdateDraftMissionAsync(Guid missionId, UpdateDraftMissionRequest request, CancellationToken ct)
    {
        await RequireManager(ct);
        var (mission, assessment) = await LoadDraftAsync(missionId, ct);
        await EnsureManagerHasAssessmentAccessAsync(assessment, ct);

        var personnel = request.Personnel ?? new List<MissionPersonnelAssignmentRequest>();
        var droneIds = request.DroneIds ?? new List<Guid>();
        ValidateSelectionShape(assessment, personnel, droneIds);

        mission.Title = request.Title;
        mission.Description = request.Description ?? string.Empty;
        mission.Priority = request.Priority;
        mission.Objective = request.Objective;
        mission.TriggerReason = request.EmergencyReason;
        mission.IsImmediate = request.IsImmediate;

        // Nháp chưa khóa lịch và chưa báo ai, nên thay hẳn danh sách người và UAV đã chọn.
        _db.MissionAssignments.RemoveRange(mission.Assignments);
        mission.Assignments.Clear();
        _db.ResourceBookings.RemoveRange(DraftDroneBookings(mission));
        ApplyDraftSelection(mission, assessment, personnel, droneIds, request.ConfirmationDeadline, request.ManagerInstructions);
        await MissionRepository.ApplyPriorityDefectsAsync(_db, mission, request.PriorityDefects, ct);

        Audit(mission.Id, "MISSION_DRAFT_UPDATED", "{}", "{}", "Missions");
        await SaveTranslatingConstraintsAsync(ct);
        return ToDraftDto(mission, assessment);
    }

    public async Task<Mission> DispatchDraftMissionAsync(Guid missionId, DispatchDraftMissionRequest? request, CancellationToken ct)
    {
        await RequireManager(ct);
        var (mission, assessment) = await LoadDraftAsync(missionId, ct);
        await EnsureManagerHasAssessmentAccessAsync(assessment, ct);

        if (assessment.Status == PreMissionAssessmentStatus.Completed)
            throw new BusinessRuleException("ASSESSMENT_ALREADY_COMPLETED", "Đánh giá tiền nhiệm vụ đã hoàn thành tạo nhiệm vụ bay.");
        await EnsureAssessmentUsableAsync(assessment, ct);

        // Kiểm tra lại toàn bộ như lúc tạo thẳng; trượt thì ném lỗi trước khi ghi gì, nháp giữ nguyên để sửa tiếp.
        var dispatchRequest = DraftAsRequest(mission, assessment.Id, request?.ConfirmationDeadline);
        var targetIds = mission.MissionTargets.Where(t => !t.IsDeleted).Select(t => t.TowerId).ToList();
        var plan = await ValidateDispatchAsync(assessment, dispatchRequest, mission.Id, ct, targetIds);

        // Booking Draft chỉ ghi lựa chọn; khi gửi xác nhận thay bằng booking Active khóa lịch thật.
        _db.ResourceBookings.RemoveRange(DraftDroneBookings(mission));
        return await CommitDispatchAsync(mission, assessment, dispatchRequest, plan, "MISSION_DISPATCHED_FROM_DRAFT", ct);
    }

    private async Task<(Mission Mission, PreMissionAssessment Assessment)> LoadDraftAsync(Guid missionId, CancellationToken ct)
    {
        var mission = await _db.Missions
            .Include(m => m.Project)
            .Include(m => m.Assignments)
            .Include(m => m.MissionTargets)
            .Include(m => m.ResourceBookings)
            .Include(m => m.PriorityDefects).ThenInclude(p => p.Category)
            .SingleOrDefaultAsync(m => m.Id == missionId, ct)
            ?? throw new NotFoundException("Mission", missionId);
        if (mission.Status != MissionStatus.Draft)
            throw new BusinessRuleException("INVALID_MISSION_STATE", "Chỉ nhiệm vụ nháp mới được sửa hoặc gửi xác nhận theo cách này.");
        if (!mission.PreMissionAssessmentId.HasValue)
            throw new BusinessRuleException("INVALID_MISSION_STATE", "Nhiệm vụ nháp không gắn hồ sơ tiền nhiệm vụ.");

        var assessment = await LoadAssessmentForMissionAsync(mission.PreMissionAssessmentId.Value, ct);
        return (mission, assessment);
    }

    private static List<ResourceBooking> DraftDroneBookings(Mission mission) => mission.ResourceBookings
        .Where(b => b.Status == ResourceBookingStatus.Draft && b.DroneId.HasValue)
        .ToList();

    /// <summary>UAV đã chọn theo đúng thứ tự: UAV chính trước, sau đó các UAV còn lại trong booking Draft.</summary>
    private static List<Guid> DraftDroneIds(Mission mission)
    {
        var droneIds = DraftDroneBookings(mission).Select(b => b.DroneId!.Value).ToList();
        if (mission.UavId.HasValue && droneIds.Remove(mission.UavId.Value))
            droneIds.Insert(0, mission.UavId.Value);
        return droneIds;
    }

    private static List<MissionPersonnelAssignmentRequest> DraftPersonnel(Mission mission) => mission.Assignments
        .Where(a => a.Status == MissionAssignmentStatus.Active && !a.IsDeleted)
        .Select(a => new MissionPersonnelAssignmentRequest(a.UserId, a.AssignmentRole, a.IsRequired))
        .ToList();

    private static List<string> DraftPriorityDefects(Mission mission) => mission.PriorityDefects
        .Where(p => p.Category != null)
        .Select(p => p.Category!.CategoryCode)
        .ToList();

    private static CreateMissionFromAssessmentRequest DraftAsRequest(Mission mission, Guid assessmentId, DateTime? confirmationDeadline) => new(
        assessmentId,
        mission.Title,
        mission.Description,
        DraftPersonnel(mission),
        DraftDroneIds(mission),
        mission.IdempotencyKey,
        mission.Priority,
        mission.Objective,
        DraftPriorityDefects(mission),
        mission.TriggerReason,
        mission.IsImmediate,
        confirmationDeadline ?? mission.ConfirmationDeadline,
        mission.ManagerInstructions);

    private static DraftMissionDto ToDraftDto(Mission mission, PreMissionAssessment assessment) => new(
        mission.Id,
        mission.MissionCode,
        assessment.Id,
        mission.Title,
        mission.Description,
        DraftPersonnel(mission),
        DraftDroneIds(mission),
        mission.Priority,
        mission.Objective,
        DraftPriorityDefects(mission),
        mission.TriggerReason,
        mission.IsImmediate,
        mission.ConfirmationDeadline,
        mission.ManagerInstructions,
        mission.ProjectId ?? assessment.ProjectId,
        mission.Project?.ProjectCode ?? assessment.Project?.ProjectCode,
        mission.Project?.Name ?? assessment.Project?.Name);

    public async Task<PreMissionAssessment> MarkCompletedAsync(Guid assessmentId, Guid? missionId, CancellationToken ct)
    {
        await RequireManager(ct);

        var assessment = await _db.PreMissionAssessments
            .Include(a => a.Project)
            .Include(a => a.Manager)
            .Include(a => a.Mission)
            .Include(x => x.Towers)
            .Include(x => x.PersonnelCandidates)
            .Include(x => x.DroneCandidates)
            .Include(x => x.Region)
            .SingleOrDefaultAsync(x => x.Id == assessmentId, ct)
            ?? throw new NotFoundException("PreMissionAssessment", assessmentId);

        await EnsureManagerHasAssessmentAccessAsync(assessment, ct);

        if (assessment.Status == PreMissionAssessmentStatus.Completed
            || await _db.Missions.AnyAsync(m => m.PreMissionAssessmentId == assessmentId && m.Id != missionId, ct))
            throw new BusinessRuleException("ASSESSMENT_ALREADY_COMPLETED");

        if (assessment.Status != PreMissionAssessmentStatus.Ready)
            throw new BusinessRuleException("INVALID_ASSESSMENT_STATUS", "Chỉ bản đánh giá ở trạng thái Ready mới có thể đánh dấu hoàn thành.");

        if (!missionId.HasValue || missionId.Value == Guid.Empty)
            throw new BusinessRuleException("MISSION_REQUIRED", "Cần cung cấp mã nhiệm vụ hợp lệ để hoàn tất bản đánh giá.");

        var mission = await _db.Missions.SingleOrDefaultAsync(m => m.Id == missionId.Value, ct)
            ?? throw new NotFoundException("Mission", missionId.Value);

        if (mission.PreMissionAssessmentId != assessmentId)
        {
            throw new BusinessRuleException("INVALID_MISSION_REFERENCE", "Nhiệm vụ được tham chiếu không thuộc về bản đánh giá này.");
        }

        assessment.Status = PreMissionAssessmentStatus.Completed;
        assessment.Version++;

        Audit(assessment.Id, "ASSESSMENT_MARKED_COMPLETED");
        await SaveWithConcurrency(ct);

        if (_notifier != null)
        {
            await _notifier.NotifyAssessmentAsync(new AssessmentRealtimeEventDto
            {
                AssessmentId = assessment.Id.ToString(),
                RegionId = assessment.RegionId.ToString(),
                Type = "AssessmentCompleted",
                Status = assessment.Status.ToString(),
                ConsumedMissionId = mission.Id.ToString(),
                ConsumedMissionCode = mission.MissionCode,
                ActorId = _current.UserId.ToString(),
                ActorName = _current.Username ?? "Manager",
                ActorRole = "MANAGER",
                Timestamp = DateTime.UtcNow,
                Message = $"Bản thẩm định {assessment.Id} đã được đánh dấu hoàn tất cho nhiệm vụ {mission.MissionCode ?? mission.Id.ToString()}."
            }, ct);
        }

        return assessment;
    }

    public async Task<PreMissionAssessment> CancelAsync(Guid id, string? reason, CancellationToken ct)
    {
        await RequireManager(ct);

        var assessment = await _db.PreMissionAssessments
            .Include(a => a.Manager)
            .Include(a => a.Mission)
            .Include(x => x.Towers)
            .Include(x => x.PersonnelCandidates)
            .Include(x => x.DroneCandidates)
            .Include(x => x.Region)
            .SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("PreMissionAssessment", id);

        await EnsureManagerHasAssessmentAccessAsync(assessment, ct);

        if (assessment.Status == PreMissionAssessmentStatus.Completed)
            throw new BusinessRuleException("ASSESSMENT_ALREADY_COMPLETED", "Bản đánh giá đã hoàn thành tạo nhiệm vụ bay, không thể hủy.");

        // BR-05 (Table 58): Expired and Cancelled are final. Expiry is applied first so an outdated assessment is
        // reported as Expired instead of being turned into Cancelled.
        if (assessment.Status == PreMissionAssessmentStatus.Cancelled)
            throw new BusinessRuleException("ASSESSMENT_CANCELLED", "Bản đánh giá đã bị hủy trước đó.");

        if (assessment.Status == PreMissionAssessmentStatus.Expired || await ApplyExpiryAsync(assessment, ct))
            throw new BusinessRuleException("ASSESSMENT_EXPIRED", "Bản đánh giá đã hết hạn, không thể hủy.");

        assessment.Status = PreMissionAssessmentStatus.Cancelled;
        assessment.Version++;

        Audit(assessment.Id, "ASSESSMENT_CANCELLED");
        await SaveWithConcurrency(ct);

        if (_notifier != null)
        {
            await _notifier.NotifyAssessmentAsync(new AssessmentRealtimeEventDto
            {
                AssessmentId = assessment.Id.ToString(),
                RegionId = assessment.RegionId.ToString(),
                Type = "AssessmentCancelled",
                Status = assessment.Status.ToString(),
                ActorId = _current.UserId.ToString(),
                ActorName = _current.Username ?? "Manager",
                ActorRole = "MANAGER",
                Timestamp = DateTime.UtcNow,
                Message = $"Bản thẩm định {assessment.Id} đã bị hủy bởi Quản lý. Lý do: {reason ?? "Không có"}"
            }, ct);
        }

        return assessment;
    }

    private async Task RequireManager(CancellationToken ct)
    {
        if (!_current.IsAuthenticated || _current.UserId == Guid.Empty)
            throw new ForbiddenException("AUTHENTICATION_REQUIRED");

        var isManager = _current.Roles.Contains(UserRoles.Manager, StringComparer.OrdinalIgnoreCase) ||
                        _current.Roles.Contains(UserRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase);

        if (!isManager)
            throw new ForbiddenException("ASSESSMENT_PERMISSION_REQUIRED");

        if (!await _db.Users.AnyAsync(x => x.Id == _current.UserId && (x.Status == "Active" || x.Status == "Enabled"), ct))
            throw new ForbiddenException("ACTIVE_USER_REQUIRED");
    }

    /// <summary>
    /// BD-07: mọi role đang hoạt động được ĐỌC Pre-Mission trong vùng được gán (chỉ đọc); phạm vi vùng kiểm tra ở từng truy vấn.
    /// Ghi (tạo, đánh giá, hủy...) vẫn chỉ SystemAdmin và Manager của vùng.
    /// </summary>
    private async Task RequireAssessmentReader(CancellationToken ct)
    {
        if (!_current.IsAuthenticated || _current.UserId == Guid.Empty)
            throw new ForbiddenException("AUTHENTICATION_REQUIRED");
        if (!await _db.Users.AnyAsync(x => x.Id == _current.UserId && (x.Status == "Active" || x.Status == "Enabled"), ct))
            throw new ForbiddenException("ACTIVE_USER_REQUIRED");
    }

    /// <summary>
    /// Write access (evaluate, cancel, mark completed, create mission, idempotent replay) – BR-02 / BR-14: a
    /// SystemAdmin, or a Manager who has a scope row for the assessment's region NOW. Having created the assessment
    /// is not enough once the region scope was removed.
    /// </summary>
    private async Task EnsureManagerHasAssessmentAccessAsync(PreMissionAssessment assessment, CancellationToken ct)
    {
        if (!_current.IsAuthenticated || _current.UserId == Guid.Empty)
            throw new ForbiddenException("AUTHENTICATION_REQUIRED");

        if (_current.Roles.Contains(UserRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase))
            return;

        if (!_current.Roles.Contains(UserRoles.Manager, StringComparer.OrdinalIgnoreCase))
            throw new ForbiddenException("ASSESSMENT_ACCESS_DENIED");

        if (!await HasRegionScopeAsync(assessment.RegionId, ct))
            throw new ForbiddenException("REGION_MANAGEMENT_SCOPE_REQUIRED");
    }

    /// <summary>Đọc một hồ sơ (BD-07): SystemAdmin, hoặc người có vùng của hồ sơ. Người tạo đã mất vùng không còn đọc được.</summary>
    private async Task EnsureAssessmentReadAccessAsync(PreMissionAssessment assessment, CancellationToken ct)
    {
        if (!_current.IsAuthenticated || _current.UserId == Guid.Empty)
            throw new ForbiddenException("AUTHENTICATION_REQUIRED");

        if (_current.Roles.Contains(UserRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase))
            return;

        if (await HasRegionScopeAsync(assessment.RegionId, ct))
            return;

        throw new ForbiddenException("ASSESSMENT_ACCESS_DENIED");
    }

    /// <summary>UserGeographicScope.RegionId is non-nullable: there is no "global scope" row (BR-02).</summary>
    private Task<bool> HasRegionScopeAsync(Guid regionId, CancellationToken ct) =>
        _db.UserGeographicScopes.AnyAsync(s => s.UserId == _current.UserId && s.RegionId == regionId, ct);

    private void Audit(Guid id, string action, string oldValues = "{}", string newValues = "{}", string tableName = "PreMissionAssessments") =>
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = _current.UserId,
            TableName = tableName,
            RecordId = id,
            ActionType = action.Length > 100 ? action[..100] : action,
            OldValues = oldValues,
            NewValues = newValues,
            IpAddress = _current.IpAddress ?? "",
            UserAgent = _current.UserAgent ?? ""
        });

    private void Notify(Guid userId, Mission m, string type, string? role = null)
    {
        var roleText = !string.IsNullOrWhiteSpace(role) ? $"vai trò {role}" : "nhiệm vụ";
        var deadlineText = m.ConfirmationDeadline.HasValue 
            ? $" Hạn chót xác nhận: {m.ConfirmationDeadline.Value:dd/MM/yyyy HH:mm}." 
            : string.Empty;
        var instructionsText = !string.IsNullOrWhiteSpace(m.ManagerInstructions)
            ? $" Lời dặn: \"{m.ManagerInstructions}\""
            : string.Empty;

        var notification = new Notification
        {
            UserId = userId,
            Type = type == "MISSION_DISPATCHED" ? "MISSION_DISPATCH" : type,
            ReferenceType = "MISSION",
            ReferenceId = m.Id,
            Title = $"[MF02 ĐIỀU PHỐI] Yêu cầu xác nhận nhiệm vụ: {m.MissionCode}",
            Body = $"Bạn được phân công tham gia {roleText} trong nhiệm vụ \"{m.Title}\".{deadlineText}{instructionsText}",
            SentAt = DateTime.UtcNow
        };
        _db.Notifications.Add(notification);
        // Cùng transaction với bản ghi: NotificationService nhận sự kiện và đẩy chuông SignalR, không phải F5.
        _db.OutboxMessages.Add(MaintenanceTicketNotifications.PushEventFor(notification));
    }

    private async Task SaveWithConcurrency(CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            var entityNames = string.Join(", ", ex.Entries.Select(e => $"{e.Metadata.ClrType.Name} ({e.State})"));
            throw new BusinessRuleException("ASSESSMENT_CONCURRENCY_CONFLICT", $"{entityNames}: {ex.Message}");
        }
    }

    private async Task<InspectionProject> EnsureAssessmentProjectConstraintsAsync(
        Guid projectId,
        Guid regionId,
        DateTime plannedStart,
        DateTime plannedEnd,
        IReadOnlyCollection<Guid> towerIds,
        CancellationToken ct)
    {
        var project = await _db.InspectionProjects.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new NotFoundException("InspectionProject", projectId);

        if (project.Status != InspectionProjectStatus.Active)
            throw new BusinessRuleException(ConflictErrorCodes.ProjectNotActive, "Chỉ dự án ở trạng thái Active mới được tạo hoặc điều phối MF01.");

        if (project.RegionId != regionId)
            throw new BusinessRuleException("ASSESSMENT_PROJECT_REGION_MISMATCH", "Khu vực hồ sơ MF01 phải khớp với khu vực của dự án.");

        if (plannedStart < project.StartDate || plannedEnd > project.EndDate)
            throw new BusinessRuleException("ASSESSMENT_OUTSIDE_PROJECT_DATES", "Khung thời gian MF01/nhiệm vụ phải nằm trong khung ngày của dự án.");

        var scopeTowerIds = await _db.InspectionProjectTowers.AsNoTracking()
            .Where(pt => pt.ProjectId == projectId)
            .Select(pt => pt.TowerId)
            .ToListAsync(ct);
        var scopeSet = scopeTowerIds.ToHashSet();
        if (towerIds.Any(id => !scopeSet.Contains(id)))
            throw new BusinessRuleException("TOWER_OUTSIDE_PROJECT_SCOPE", "Toàn bộ cột điện của MF01/nhiệm vụ phải thuộc phạm vi hiện tại của dự án.");

        return project;
    }

    private async Task EnsureProjectTowerLockAvailableAsync(
        Guid projectId,
        IReadOnlyCollection<Guid> targetTowerIds,
        Guid? excludeMissionId,
        CancellationToken ct)
    {
        if (targetTowerIds.Count == 0)
            return;

        // Kiểm tra toàn DB xem có cột nào đang bị Mission đã điều phối khác CÙNG dự án giữ hay không.
        var lockedTowers = await _db.MissionTargets.AsNoTracking()
            .Where(mt => targetTowerIds.Contains(mt.TowerId)
                && mt.Mission != null && !mt.Mission.IsDeleted
                && (!excludeMissionId.HasValue || mt.MissionId != excludeMissionId.Value)
                && mt.Mission.ProjectId == projectId
                && mt.Mission.Status != MissionStatus.Draft
                && mt.Mission.Status != MissionStatus.Completed
                && mt.Mission.Status != MissionStatus.Cancelled)
            .Select(mt => mt.Tower != null ? mt.Tower.TowerCode : mt.TowerId.ToString())
            .Distinct()
            .ToListAsync(ct);

        if (lockedTowers.Count > 0)
        {
            throw new BusinessRuleException(
                ConflictErrorCodes.TowerLockedInProject,
                $"Cột đang bị nhiệm vụ đã điều phối khác trong cùng dự án giữ: {string.Join(", ", lockedTowers)}.");
        }
    }

    private async Task SnapshotAdjacentMissionSpansAsync(Mission mission, CancellationToken ct)
    {
        var targetTowerIds = mission.MissionTargets
            .Where(t => !t.IsDeleted)
            .Select(t => t.TowerId)
            .Distinct()
            .ToList();
        if (targetTowerIds.Count == 0)
            return;

        var candidateSpans = await _db.Spans.AsNoTracking()
            .Include(s => s.FromTower)
            .Include(s => s.ToTower)
            .Where(s => s.IsActive && (targetTowerIds.Contains(s.FromTowerId) || targetTowerIds.Contains(s.ToTowerId)))
            .ToListAsync(ct);

        var adjacentSpans = ProjectRules.SelectAdjacentActiveSpans(candidateSpans, targetTowerIds);
        if (adjacentSpans.Count == 0)
            return;

        var factory = NtsGeometryServices.Instance.CreateGeometryFactory(4326);
        foreach (var span in adjacentSpans)
        {
            if (mission.MissionSpans.Any(ms => ms.SpanId == span.Id))
                continue;

            var coords = span.Geom?.Coordinates.Select(c => new Coordinate(c.X, c.Y)).ToArray();
            if (coords is not { Length: >= 2 } && span.FromTower?.Geom != null && span.ToTower?.Geom != null)
            {
                coords =
                [
                    new Coordinate(span.FromTower.Geom.Coordinate.X, span.FromTower.Geom.Coordinate.Y),
                    new Coordinate(span.ToTower.Geom.Coordinate.X, span.ToTower.Geom.Coordinate.Y)
                ];
            }

            var snapshotGeom = factory.CreateLineString(coords ?? []);
            snapshotGeom.SRID = 4326;

            var missionSpan = new MissionSpan
            {
                Id = Guid.NewGuid(),
                MissionId = mission.Id,
                SpanId = span.Id,
                SnapshotGeom = snapshotGeom,
                SpanCodeSnapshot = span.SpanCode,
                SequenceOrder = span.SequenceOrder
            };
            mission.MissionSpans.Add(missionSpan);
            _db.MissionSpans.Add(missionSpan);
        }
    }
}

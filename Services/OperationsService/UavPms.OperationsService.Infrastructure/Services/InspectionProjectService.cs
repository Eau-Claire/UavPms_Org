using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using UavPms.OperationsService.Application.Common.DTOs;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.Interfaces;
using UavPms.OperationsService.Application.Features.Projects;
using UavPms.OperationsService.Application.Features.Projects.DTOs;
using UavPms.OperationsService.Application.Features.Regions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Quản lý vòng đời Dự án kiểm tra (InspectionProject) gắn 1 tuyến (BE-REQ-202, BE-REQ-226).
/// Phạm vi cột = các cột đang hoạt động của tuyến, đọc động mỗi lần (không lưu bảng phạm vi).
/// </summary>
public sealed class InspectionProjectService : IInspectionProjectService
{
    private readonly ApplicationDbContext _db;
    private readonly ICurrentUserServices _current;
    private readonly GeographicAccessFilter _accessFilter;
    private readonly IRegionScopeAuthorizer _regionScope;
    private readonly DateTime? _missionProgressCutover;

    public InspectionProjectService(
        ApplicationDbContext db,
        ICurrentUserServices current,
        GeographicAccessFilter accessFilter,
        IRegionScopeAuthorizer regionScope,
        IConfiguration? configuration = null)
    {
        _db = db;
        _current = current;
        _accessFilter = accessFilter;
        _regionScope = regionScope;
        _missionProgressCutover = ProjectMissionProgressCutover.Read(configuration);
    }

    public async Task<PaginatedProjectsResponse> GetPagedAsync(
        int page,
        int pageSize,
        Guid? regionId,
        string? status,
        string? search,
        CancellationToken ct)
    {
        await RequireManagerOrAdminAsync(ct);

        var query = _accessFilter.ApplyToProjects(_db.InspectionProjects.AsNoTracking())
            .Include(p => p.Region)
            .Include(p => p.TransmissionLine)
            .Include(p => p.Manager)
            .AsQueryable();

        if (regionId.HasValue && regionId.Value != Guid.Empty)
            query = query.Where(p => p.RegionId == regionId.Value);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = Enum.TryParse<InspectionProjectStatus>(status.Trim(), true, out var parsed)
                ? query.Where(p => p.Status == parsed)
                : query.Where(_ => false);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(p =>
                p.ProjectCode.ToLower().Contains(term) ||
                p.Name.ToLower().Contains(term));
        }

        var totalCount = await query.CountAsync(ct);
        var projects = await query
            .OrderByDescending(p => p.CreatedAt)
            .ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = new List<InspectionProjectDto>(projects.Count);
        foreach (var project in projects)
            items.Add(await BuildProjectDtoAsync(project, ct));

        var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);
        return new PaginatedProjectsResponse(items, new PaginationMetaData(page, pageSize, totalCount, totalPages));
    }

    public async Task<InspectionProjectDetailDto> GetByIdAsync(Guid projectId, CancellationToken ct)
    {
        await RequireManagerOrAdminAsync(ct);

        var project = await _accessFilter.ApplyToProjects(_db.InspectionProjects.AsNoTracking())
            .Include(p => p.Region)
            .Include(p => p.TransmissionLine)
            .Include(p => p.Manager)
            .FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new NotFoundException("InspectionProject", projectId);

        return await BuildProjectDetailDtoAsync(project, ct);
    }

    public async Task<InspectionProjectDto> CreateAsync(CreateInspectionProjectRequest request, CancellationToken ct)
    {
        await RequireManagerOrAdminAsync(ct);
        await _regionScope.EnsureRegionGrantedAsync(request.RegionId, ct);

        var code = request.ProjectCode.Trim();
        var name = request.Name.Trim();
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(name))
            throw new BusinessRuleException("VALIDATION_ERROR", "Mã và tên dự án không được để trống.");

        var startDate = ProjectRules.ToUtc(request.StartDate);
        var endDate = ProjectRules.ToUtc(request.EndDate);
        if (endDate <= startDate)
            throw new BusinessRuleException("INVALID_PROJECT_DATES", "EndDate phải sau StartDate.");

        var region = await _db.Regions.AsNoTracking().FirstOrDefaultAsync(r => r.Id == request.RegionId, ct)
            ?? throw new NotFoundException("Region", request.RegionId);
        RegionOperationalRules.EnsureOperational(region);

        var duplicateCode = await _db.InspectionProjects.AsNoTracking()
            .AnyAsync(p => p.ProjectCode.ToLower() == code.ToLower(), ct);
        if (duplicateCode)
            throw new BusinessRuleException(ConflictErrorCodes.DuplicateProjectCode, $"ProjectCode '{code}' already exists.");

        var line = await RequireProjectLineAsync(request.TransmissionLineId!.Value, region.Id, ct);

        var project = new InspectionProject
        {
            Id = Guid.NewGuid(),
            ProjectCode = code,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            RegionId = region.Id,
            TransmissionLineId = line.Id,
            ManagerId = _current.UserId,
            Status = InspectionProjectStatus.Draft,
            StartDate = startDate,
            EndDate = endDate
        };

        _db.InspectionProjects.Add(project);
        Audit(project.Id, "PROJECT_CREATED", new { project.ProjectCode, project.RegionId, project.TransmissionLineId });
        await SaveTranslatingConstraintsAsync(ct);

        project.Region = region;
        project.TransmissionLine = line;
        project.Manager = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == _current.UserId, ct);
        return await BuildProjectDtoAsync(project, ct);
    }

    public async Task<InspectionProjectDto> UpdateAsync(Guid projectId, UpdateInspectionProjectRequest request, CancellationToken ct)
    {
        await RequireManagerOrAdminAsync(ct);
        var project = await LoadProjectForWriteAsync(projectId, ct);

        if (project.Status is InspectionProjectStatus.Completed or InspectionProjectStatus.Cancelled)
            throw new BusinessRuleException(ConflictErrorCodes.InvalidProjectState, "Không thể cập nhật dự án đã đóng hoặc đã hủy.");

        if (request.RegionId != project.RegionId)
        {
            await _regionScope.EnsureRegionGrantedAsync(request.RegionId, ct);
            if (await IsScopeLockedAsync(project, ct))
                throw new BusinessRuleException(ConflictErrorCodes.ProjectRegionLocked, "Không thể đổi vùng khi dự án đã kích hoạt hoặc đã có dữ liệu liên kết.");
        }

        var targetLineId = request.TransmissionLineId ?? project.TransmissionLineId;
        if (targetLineId != project.TransmissionLineId && await IsLineLockedAsync(project, ct))
            throw new BusinessRuleException(ConflictErrorCodes.ProjectRegionLocked, "Không thể đổi tuyến khi dự án đã kích hoạt hoặc đã có MF01/nhiệm vụ.");

        // Kiểm tra lại vùng ngay cả khi giữ nguyên regionId cũ để chặn sửa dự án gắn vùng Cấp 1 / ngừng hoạt động.
        var targetRegion = await _db.Regions.AsNoTracking().FirstOrDefaultAsync(r => r.Id == request.RegionId, ct)
            ?? throw new NotFoundException("Region", request.RegionId);
        RegionOperationalRules.EnsureOperational(targetRegion);

        var code = request.ProjectCode.Trim();
        var duplicateCode = await _db.InspectionProjects.AsNoTracking()
            .AnyAsync(p => p.Id != project.Id && p.ProjectCode.ToLower() == code.ToLower(), ct);
        if (duplicateCode)
            throw new BusinessRuleException(ConflictErrorCodes.DuplicateProjectCode, $"ProjectCode '{code}' already exists.");

        var startDate = ProjectRules.ToUtc(request.StartDate);
        var endDate = ProjectRules.ToUtc(request.EndDate);
        if (endDate <= startDate)
            throw new BusinessRuleException("INVALID_PROJECT_DATES", "EndDate phải sau StartDate.");

        await EnsureNoChildDateConflictAsync(project.Id, startDate, endDate, ct);

        // Tuyến (mới hoặc giữ nguyên) phải cùng vùng đích; dự án legacy chưa có tuyến được giữ null.
        TransmissionLine? targetLine = null;
        if (targetLineId.HasValue)
            targetLine = await RequireProjectLineAsync(targetLineId.Value, request.RegionId, ct, allowInactive: targetLineId == project.TransmissionLineId);

        project.ProjectCode = code;
        project.Name = request.Name.Trim();
        project.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        project.RegionId = request.RegionId;
        project.TransmissionLineId = targetLineId;
        project.StartDate = startDate;
        project.EndDate = endDate;

        Audit(project.Id, "PROJECT_UPDATED", new { project.ProjectCode, project.TransmissionLineId, project.StartDate, project.EndDate });
        await SaveTranslatingConstraintsAsync(ct);

        project.Region = await _db.Regions.AsNoTracking().FirstOrDefaultAsync(r => r.Id == project.RegionId, ct);
        project.TransmissionLine = targetLine;
        return await BuildProjectDtoAsync(project, ct);
    }

    public async Task<InspectionProjectDto> ActivateAsync(Guid projectId, CancellationToken ct)
    {
        await RequireManagerOrAdminAsync(ct);
        var project = await LoadProjectForWriteAsync(projectId, ct);

        if (project.Status != InspectionProjectStatus.Draft)
            throw new BusinessRuleException(ConflictErrorCodes.InvalidProjectState, $"Chỉ kích hoạt dự án từ Draft (hiện tại: {project.Status}).");

        if (project.EndDate <= project.StartDate)
            throw new BusinessRuleException("INVALID_PROJECT_DATES", "EndDate phải sau StartDate.");

        // BE-REQ-226 FR-003: cần tuyến và tuyến có ít nhất 1 cột đang hoạt động.
        var hasTowers = project.TransmissionLineId.HasValue && await _db.Towers.AsNoTracking()
            .AnyAsync(t => t.TransmissionLineId == project.TransmissionLineId && t.IsActive, ct);
        if (!hasTowers)
            throw new BusinessRuleException("PROJECT_SCOPE_REQUIRED", "Dự án cần gắn tuyến có ít nhất 1 cột điện đang hoạt động trước khi kích hoạt.");

        project.Status = InspectionProjectStatus.Active;
        project.Version++;
        Audit(project.Id, "PROJECT_ACTIVATED", new { project.Status });
        await SaveTranslatingConstraintsAsync(ct);

        return await BuildProjectDtoAsync(project, ct);
    }

    public async Task<InspectionProjectDto> CompleteAsync(Guid projectId, string? earlyCloseReason, CancellationToken ct)
    {
        await RequireManagerOrAdminAsync(ct);
        var project = await LoadProjectForWriteAsync(projectId, ct);

        if (project.Status != InspectionProjectStatus.Active)
            throw new BusinessRuleException(ConflictErrorCodes.InvalidProjectState, $"Chỉ đóng dự án từ Active (hiện tại: {project.Status}).");

        await EnsureNoActiveDispatchedMissionsAsync(project.Id, ct);

        var missionProgress = await ReadMissionProgressAsync(project, ct);
        if (missionProgress is { Drafts: > 0 })
            throw new BusinessRuleException(ConflictErrorCodes.InvalidProjectState, "Cần xử lý hết nhiệm vụ nháp trước khi đóng đợt.");
        if (missionProgress is { Completed: 0 })
            throw new BusinessRuleException(ConflictErrorCodes.InvalidProjectState, "Đợt chưa có nhiệm vụ hoàn thành. Dùng Hủy đợt nếu đủ điều kiện.");

        var scopeTowers = await LoadScopeTowersAsync(project, ct);
        var inspected = await LoadInspectedTowersAsync(project.Id, ct);
        var inspectedCount = scopeTowers.Count(t => inspected.ContainsKey(t.Id));

        var requiresReason = missionProgress?.RequiresReason
            ?? ProjectRules.IsEarlyCloseReasonRequired(inspectedCount, scopeTowers.Count);
        var validateReason = requiresReason || (missionProgress is not null && !string.IsNullOrWhiteSpace(earlyCloseReason));
        if (validateReason && !ProjectRules.IsValidEarlyCloseReason(earlyCloseReason))
        {
            throw new BusinessRuleException(
                "EARLY_CLOSE_REASON_REQUIRED",
                $"Nhập lý do đóng đợt từ {ProjectRules.EarlyCloseReasonMinLength} đến {ProjectRules.EarlyCloseReasonMaxLength} ký tự.");
        }

        project.Status = InspectionProjectStatus.Completed;
        project.EarlyCloseReason = string.IsNullOrWhiteSpace(earlyCloseReason) ? null : earlyCloseReason.Trim();
        project.ClosedAt = DateTime.UtcNow;
        project.ClosedById = _current.UserId;
        project.Version++;

        if (missionProgress is null)
            Audit(project.Id, "PROJECT_COMPLETED", new { inspectedCount, Total = scopeTowers.Count, project.EarlyCloseReason });
        else
            Audit(project.Id, "PROJECT_COMPLETED", new
            {
                ProgressBasis = "mission", missionProgress.Completed, missionProgress.Eligible,
                missionProgress.Cancelled, project.EarlyCloseReason
            });
        await SaveTranslatingConstraintsAsync(ct);

        return await BuildProjectDtoAsync(project, ct);
    }

    public async Task<InspectionProjectDto> CancelAsync(Guid projectId, string? reason, CancellationToken ct)
    {
        await RequireManagerOrAdminAsync(ct);
        var project = await LoadProjectForWriteAsync(projectId, ct);

        if (project.Status is not (InspectionProjectStatus.Draft or InspectionProjectStatus.Active))
            throw new BusinessRuleException(ConflictErrorCodes.InvalidProjectState, $"Không thể hủy dự án ở trạng thái {project.Status}.");

        await EnsureNoActiveDispatchedMissionsAsync(project.Id, ct);

        project.Status = InspectionProjectStatus.Cancelled;
        project.EarlyCloseReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        project.ClosedAt = DateTime.UtcNow;
        project.ClosedById = _current.UserId;
        project.Version++;

        Audit(project.Id, "PROJECT_CANCELLED", new { project.EarlyCloseReason });
        await SaveTranslatingConstraintsAsync(ct);

        return await BuildProjectDtoAsync(project, ct);
    }

    // ---------------------------------------------------------------- Helpers

    private async Task RequireManagerOrAdminAsync(CancellationToken ct)
    {
        if (!_current.IsAuthenticated || _current.UserId == Guid.Empty)
            throw new UnauthorizedAccessException("Chưa xác thực người dùng.");

        if (!RegionScope.HasRole(_current, UserRoles.SystemAdmin) && !RegionScope.HasRole(_current, UserRoles.Manager))
            throw new ForbiddenException("INSUFFICIENT_PERMISSIONS");

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == _current.UserId, ct);
        if (user == null || (!string.Equals(user.Status, "Active", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(user.Status, "Enabled", StringComparison.OrdinalIgnoreCase)))
        {
            throw new ForbiddenException("USER_ACCOUNT_DISABLED");
        }
    }

    private async Task<InspectionProject> LoadProjectForWriteAsync(Guid projectId, CancellationToken ct)
    {
        var project = await _db.InspectionProjects
            .Include(p => p.Region)
            .Include(p => p.TransmissionLine)
            .Include(p => p.Manager)
            .FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new NotFoundException("InspectionProject", projectId);

        await _regionScope.EnsureRegionGrantedAsync(project.RegionId, ct);
        return project;
    }

    /// <summary>Tuyến của dự án phải tồn tại, cùng vùng với dự án và đang hoạt động (BE-REQ-226 FR-001).</summary>
    private async Task<TransmissionLine> RequireProjectLineAsync(Guid lineId, Guid projectRegionId, CancellationToken ct, bool allowInactive = false)
    {
        var line = await _db.TransmissionLines.AsNoTracking().FirstOrDefaultAsync(l => l.Id == lineId, ct)
            ?? throw new NotFoundException("TransmissionLine", lineId);
        if (line.RegionId != projectRegionId)
            throw new BusinessRuleException(ProjectRules.LineRegionMismatchCode, "Tuyến phải thuộc cùng vùng với dự án.");
        if (!line.IsActive && !allowInactive)
            throw new BusinessRuleException(ProjectRules.LineInactiveCode, "Tuyến đang ngừng hoạt động.");
        return line;
    }

    /// <summary>Đổi vùng (và tuyến của dự án đã có tuyến) chỉ khi còn Draft và chưa có MF01/nhiệm vụ.</summary>
    private async Task<bool> IsScopeLockedAsync(InspectionProject project, CancellationToken ct) =>
        project.Status != InspectionProjectStatus.Draft
        || await _db.PreMissionAssessments.AnyAsync(a => a.ProjectId == project.Id, ct)
        || await _db.Missions.AnyAsync(m => m.ProjectId == project.Id, ct);

    /// <summary>
    /// Dự án legacy chưa có tuyến được gán tuyến khi không còn MF01/nhiệm vụ đang mở (FR-002);
    /// dự án đã có tuyến theo luật khóa phạm vi chung.
    /// </summary>
    private async Task<bool> IsLineLockedAsync(InspectionProject project, CancellationToken ct)
    {
        if (project.TransmissionLineId.HasValue)
            return await IsScopeLockedAsync(project, ct);

        var hasOpenAssessment = await _db.PreMissionAssessments.AnyAsync(a => a.ProjectId == project.Id
            && (a.Status == PreMissionAssessmentStatus.Evaluating
                || a.Status == PreMissionAssessmentStatus.Ready
                || a.Status == PreMissionAssessmentStatus.NotReady), ct);
        if (hasOpenAssessment)
            return true;

        return await _db.Missions.AnyAsync(m => m.ProjectId == project.Id
            && m.Status != MissionStatus.Completed && m.Status != MissionStatus.Cancelled, ct);
    }

    private async Task EnsureNoChildDateConflictAsync(Guid projectId, DateTime startDate, DateTime endDate, CancellationToken ct)
    {
        var assessmentOutOfRange = await _db.PreMissionAssessments.AsNoTracking()
            .AnyAsync(a => a.ProjectId == projectId
                && (a.Status == PreMissionAssessmentStatus.Evaluating
                    || a.Status == PreMissionAssessmentStatus.Ready
                    || a.Status == PreMissionAssessmentStatus.NotReady)
                && (a.PlannedStart < startDate || a.PlannedEnd > endDate), ct);

        if (assessmentOutOfRange)
            throw new BusinessRuleException(ConflictErrorCodes.ProjectDateRangeConflict, "Không thể thu hẹp khung ngày làm hồ sơ MF01 hiệu lực bị vượt khung.");

        var missionOutOfRange = await _db.Missions.AsNoTracking()
            .AnyAsync(m => m.ProjectId == projectId
                && m.Status != MissionStatus.Completed && m.Status != MissionStatus.Cancelled
                && ((m.PlannedStart.HasValue && m.PlannedStart.Value < startDate)
                    || (m.PlannedEnd.HasValue && m.PlannedEnd.Value > endDate)), ct);

        if (missionOutOfRange)
            throw new BusinessRuleException(ConflictErrorCodes.ProjectDateRangeConflict, "Không thể thu hẹp khung ngày làm nhiệm vụ đang hiệu lực bị vượt khung.");
    }

    private async Task EnsureNoActiveDispatchedMissionsAsync(Guid projectId, CancellationToken ct)
    {
        // Kiểm tra toàn DB (không lọc theo scope người gọi), tuyệt đối không tự hủy dây chuyền Mission con.
        var hasDispatched = await _db.Missions.AsNoTracking()
            .AnyAsync(m => m.ProjectId == projectId
                && m.Status != MissionStatus.Draft
                && m.Status != MissionStatus.Completed
                && m.Status != MissionStatus.Cancelled, ct);

        if (hasDispatched)
            throw new BusinessRuleException(ConflictErrorCodes.ProjectHasActiveMissions, "Dự án còn nhiệm vụ đã điều phối chưa kết thúc.");
    }

    private sealed record ScopeTower(Guid Id, string TowerCode, Guid? LineId, string? LineCode, int SequenceOrder, string? TowerType);

    /// <summary>Phạm vi dự án: cột đang hoạt động của tuyến, theo thứ tự tuyến. Dự án legacy chưa có tuyến = rỗng.</summary>
    private async Task<List<ScopeTower>> LoadScopeTowersAsync(InspectionProject project, CancellationToken ct)
    {
        if (!project.TransmissionLineId.HasValue)
            return [];

        return await _db.Towers.AsNoTracking()
            .Where(t => t.TransmissionLineId == project.TransmissionLineId && t.IsActive)
            .OrderBy(t => t.SequenceOrder)
            .ThenBy(t => t.TowerCode)
            .Select(t => new ScopeTower(t.Id, t.TowerCode, t.TransmissionLineId, t.TransmissionLine!.LineCode, t.SequenceOrder, t.TowerType))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Cột đã kiểm = mục tiêu của nhiệm vụ Completed thuộc dự án (BE-REQ-224 FR-003, BE-REQ-226 FR-007), kèm EndedAt mới nhất.
    /// Mục tiêu từng ghi Skipped (lịch sử trước BE-REQ-216) không được tính là đã kiểm để không suy diễn kết quả.
    /// </summary>
    private async Task<Dictionary<Guid, DateTime?>> LoadInspectedTowersAsync(Guid projectId, CancellationToken ct)
    {
        var rows = await _db.MissionTargets.AsNoTracking()
            .Where(mt => mt.InspectionStatus != MissionTargetInspectionStatus.Skipped
                && mt.Mission != null && !mt.Mission.IsDeleted
                && mt.Mission.ProjectId == projectId
                && mt.Mission.Status == MissionStatus.Completed)
            .Select(mt => new { mt.TowerId, mt.Mission!.EndedAt })
            .ToListAsync(ct);

        return rows
            .GroupBy(r => r.TowerId)
            .ToDictionary(g => g.Key, g => g.Max(r => r.EndedAt));
    }

    private async Task<InspectionProjectDto> BuildProjectDtoAsync(InspectionProject project, CancellationToken ct)
    {
        var scopeTowers = await LoadScopeTowersAsync(project, ct);
        var inspected = await LoadInspectedTowersAsync(project.Id, ct);
        var inspectedCount = scopeTowers.Count(t => inspected.ContainsKey(t.Id));
        var missionProgress = await ReadMissionProgressAsync(project, ct);
        var activeMissionCount = await _db.Missions.AsNoTracking()
            .CountAsync(m => m.ProjectId == project.Id
                && m.Status != MissionStatus.Draft
                && m.Status != MissionStatus.Completed
                && m.Status != MissionStatus.Cancelled, ct);

        return new InspectionProjectDto(
            project.Id,
            project.ProjectCode,
            project.Name,
            project.Description,
            project.RegionId,
            project.Region?.Name,
            project.TransmissionLineId,
            project.TransmissionLine?.LineCode,
            project.TransmissionLine?.Name,
            project.ManagerId,
            project.Manager?.FullName ?? project.Manager?.Email,
            project.Status.ToString(),
            DateTime.SpecifyKind(project.StartDate, DateTimeKind.Utc),
            DateTime.SpecifyKind(project.EndDate, DateTimeKind.Utc),
            project.EarlyCloseReason,
            project.ClosedAt.HasValue ? DateTime.SpecifyKind(project.ClosedAt.Value, DateTimeKind.Utc) : null,
            project.ClosedById,
            scopeTowers.Count,
            inspectedCount,
            ProjectRules.CalculateProgressPercent(inspectedCount, scopeTowers.Count),
            activeMissionCount,
            DateTime.SpecifyKind(project.CreatedAt, DateTimeKind.Utc),
            project.UpdatedAt.HasValue ? DateTime.SpecifyKind(project.UpdatedAt.Value, DateTimeKind.Utc) : null)
        {
            ProgressBasis = missionProgress is null ? "tower" : "mission",
            CompletedMissionCount = missionProgress?.Completed,
            EligibleMissionCount = missionProgress?.Eligible,
            DraftMissionCount = missionProgress?.Drafts,
            CancelledMissionCount = missionProgress?.Cancelled,
            MissionProgressPercent = missionProgress?.Percent,
            CanComplete = missionProgress is null ? null : CanComplete(project, missionProgress, activeMissionCount),
            RequiresScopeReductionReason = missionProgress?.RequiresReason
        };
    }

    private async Task<InspectionProjectDetailDto> BuildProjectDetailDtoAsync(InspectionProject project, CancellationToken ct)
    {
        var scopeTowers = await LoadScopeTowersAsync(project, ct);
        var inspected = await LoadInspectedTowersAsync(project.Id, ct);
        var inspectedCount = scopeTowers.Count(t => inspected.ContainsKey(t.Id));
        var missionProgress = await ReadMissionProgressAsync(project, ct);
        var missions = await _db.Missions.AsNoTracking()
            .Where(m => m.ProjectId == project.Id)
            .OrderByDescending(m => m.CreatedAt)
            .Select(m => new ProjectMissionSummaryDto(
                m.Id,
                m.MissionCode,
                m.Title,
                m.Status.ToString(),
                m.PlannedStart.HasValue ? DateTime.SpecifyKind(m.PlannedStart.Value, DateTimeKind.Utc) : null,
                m.PlannedEnd.HasValue ? DateTime.SpecifyKind(m.PlannedEnd.Value, DateTimeKind.Utc) : null,
                DateTime.SpecifyKind(m.CreatedAt, DateTimeKind.Utc)))
            .ToListAsync(ct);

        var activeMissionCount = await _db.Missions.AsNoTracking()
            .CountAsync(m => m.ProjectId == project.Id
                && m.Status != MissionStatus.Draft
                && m.Status != MissionStatus.Completed
                && m.Status != MissionStatus.Cancelled, ct);

        var towers = scopeTowers.Select(t => new ProjectTowerDto(
            t.Id,
            t.TowerCode,
            t.LineId,
            t.LineCode,
            t.SequenceOrder,
            t.TowerType,
            inspected.ContainsKey(t.Id),
            ToUtc(inspected.GetValueOrDefault(t.Id)))).ToList();

        return new InspectionProjectDetailDto(
            project.Id,
            project.ProjectCode,
            project.Name,
            project.Description,
            project.RegionId,
            project.Region?.Name,
            project.TransmissionLineId,
            project.TransmissionLine?.LineCode,
            project.TransmissionLine?.Name,
            project.ManagerId,
            project.Manager?.FullName ?? project.Manager?.Email,
            project.Status.ToString(),
            DateTime.SpecifyKind(project.StartDate, DateTimeKind.Utc),
            DateTime.SpecifyKind(project.EndDate, DateTimeKind.Utc),
            project.EarlyCloseReason,
            project.ClosedAt.HasValue ? DateTime.SpecifyKind(project.ClosedAt.Value, DateTimeKind.Utc) : null,
            project.ClosedById,
            scopeTowers.Count,
            inspectedCount,
            ProjectRules.CalculateProgressPercent(inspectedCount, scopeTowers.Count),
            activeMissionCount,
            DateTime.SpecifyKind(project.CreatedAt, DateTimeKind.Utc),
            project.UpdatedAt.HasValue ? DateTime.SpecifyKind(project.UpdatedAt.Value, DateTimeKind.Utc) : null,
            towers,
            missions)
        {
            ProgressBasis = missionProgress is null ? "tower" : "mission",
            CompletedMissionCount = missionProgress?.Completed,
            EligibleMissionCount = missionProgress?.Eligible,
            DraftMissionCount = missionProgress?.Drafts,
            CancelledMissionCount = missionProgress?.Cancelled,
            MissionProgressPercent = missionProgress?.Percent,
            CanComplete = missionProgress is null ? null : CanComplete(project, missionProgress, activeMissionCount),
            RequiresScopeReductionReason = missionProgress?.RequiresReason
        };
    }

    private async Task<MissionProgress?> ReadMissionProgressAsync(InspectionProject project, CancellationToken ct)
    {
        if (!ProjectMissionProgressCutover.UsesMissionProgress(_missionProgressCutover, project))
            return null;

        var missions = await _db.Missions.AsNoTracking().Where(m => m.ProjectId == project.Id)
            .Select(m => new { m.Id, m.Status }).ToListAsync(ct);
        var completed = missions.Count(m => m.Status == MissionStatus.Completed);
        var drafts = missions.Count(m => m.Status == MissionStatus.Draft);
        var cancelled = missions.Where(m => m.Status == MissionStatus.Cancelled).Select(m => m.Id).ToArray();
        var eligible = missions.Count - drafts - cancelled.Length;
        var requiresReason = cancelled.Length > 0 && await HasScopeReductionAsync(cancelled, ct);
        return new(completed, eligible, drafts, cancelled.Length, requiresReason);
    }

    private async Task<bool> HasScopeReductionAsync(Guid[] cancelled, CancellationToken ct)
    {
        var evidence = await _db.AuditLogs.AsNoTracking()
            .Where(a => a.TableName == "Missions" &&
                (a.ActionType == ProjectMissionProgressCutover.CancelledAudit || a.ActionType == "Modified")
                && cancelled.Contains(a.RecordId))
            .Select(a => new { a.RecordId, a.ActionType, a.OldValues, a.NewValues }).ToListAsync(ct);
        var draftCancellations = evidence.Where(a => a.ActionType == ProjectMissionProgressCutover.CancelledAudit
                ? IsProvenDraftCancellation(a.NewValues)
                : AuditHasStatus(a.OldValues, MissionStatus.Draft) && AuditHasStatus(a.NewValues, MissionStatus.Cancelled))
            .Select(a => a.RecordId).ToHashSet();
        return cancelled.Any(id => !draftCancellations.Contains(id));
    }

    private static bool AuditHasStatus(string? values, MissionStatus status)
    {
        if (string.IsNullOrEmpty(values))
            return false;
        using var audit = JsonDocument.Parse(values);
        return audit.RootElement.ValueKind == JsonValueKind.Object
            && audit.RootElement.TryGetProperty(nameof(Mission.Status), out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var number) && number == (int)status;
    }

    private static bool IsProvenDraftCancellation(string? values)
    {
        if (string.IsNullOrEmpty(values))
            return false;
        using var audit = JsonDocument.Parse(values);
        return audit.RootElement.ValueKind == JsonValueKind.Object
            && audit.RootElement.TryGetProperty(ProjectMissionProgressCutover.PreviousStatus, out var status)
            && status.ValueKind == JsonValueKind.String
            && status.GetString() == nameof(MissionStatus.Draft);
    }

    private static bool CanComplete(InspectionProject project, MissionProgress progress, int activeMissionCount) =>
        project.Status == InspectionProjectStatus.Active && progress.Drafts == 0
        && progress.Completed > 0 && activeMissionCount == 0;

    private sealed record MissionProgress(int Completed, int Eligible, int Drafts, int Cancelled, bool RequiresReason)
    {
        public double? Percent => Eligible == 0 ? null : ProjectRules.CalculateProgressPercent(Completed, Eligible);
    }

    private static DateTime? ToUtc(DateTime? value) =>
        value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : null;

    private void Audit(Guid projectId, string actionType, object newValues)
    {
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = _current.UserId == Guid.Empty ? null : _current.UserId,
            TableName = "InspectionProjects",
            RecordId = projectId,
            ActionType = actionType,
            OldValues = "{}",
            NewValues = System.Text.Json.JsonSerializer.Serialize(newValues),
            IpAddress = _current.IpAddress ?? string.Empty,
            UserAgent = _current.UserAgent ?? string.Empty
        });
    }

    private async Task SaveTranslatingConstraintsAsync(CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (DbConstraintErrors.TranslateSaveFailure(ex) is { } translated)
        {
            throw translated;
        }
    }
}

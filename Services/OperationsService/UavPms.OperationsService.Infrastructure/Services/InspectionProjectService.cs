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
/// Quản lý vòng đời Dự án kiểm tra (InspectionProject), phạm vi cột và danh sách bay bù (BE-REQ-202).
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

        var initialTowerIds = await ResolveValidatedScopeTowerIdsAsync(
            request.RegionId, request.TransmissionLineIds, request.TowerIds, allowEmpty: true, ct);

        var project = new InspectionProject
        {
            Id = Guid.NewGuid(),
            ProjectCode = code,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            RegionId = region.Id,
            ManagerId = _current.UserId,
            Status = InspectionProjectStatus.Draft,
            StartDate = startDate,
            EndDate = endDate
        };

        foreach (var towerId in initialTowerIds)
        {
            project.Towers.Add(new InspectionProjectTower
            {
                Id = Guid.NewGuid(),
                ProjectId = project.Id,
                TowerId = towerId
            });
        }

        _db.InspectionProjects.Add(project);
        Audit(project.Id, "PROJECT_CREATED", new { project.ProjectCode, project.RegionId, TowerCount = initialTowerIds.Count });
        await SaveTranslatingConstraintsAsync(ct);

        project.Region = region;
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
            var hasLinkedData = project.Status != InspectionProjectStatus.Draft
                || await _db.InspectionProjectTowers.AnyAsync(t => t.ProjectId == project.Id, ct)
                || await _db.PreMissionAssessments.AnyAsync(a => a.ProjectId == project.Id, ct)
                || await _db.Missions.AnyAsync(m => m.ProjectId == project.Id, ct);
            if (hasLinkedData)
                throw new BusinessRuleException(ConflictErrorCodes.ProjectRegionLocked, "Không thể đổi vùng khi dự án đã kích hoạt hoặc đã có dữ liệu liên kết.");
        }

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

        project.ProjectCode = code;
        project.Name = request.Name.Trim();
        project.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        project.RegionId = request.RegionId;
        project.StartDate = startDate;
        project.EndDate = endDate;

        Audit(project.Id, "PROJECT_UPDATED", new { project.ProjectCode, project.StartDate, project.EndDate });
        await SaveTranslatingConstraintsAsync(ct);

        project.Region = await _db.Regions.AsNoTracking().FirstOrDefaultAsync(r => r.Id == project.RegionId, ct);
        return await BuildProjectDtoAsync(project, ct);
    }

    public async Task<InspectionProjectDetailDto> UpdateTowersAsync(Guid projectId, UpdateProjectTowersRequest request, CancellationToken ct)
    {
        await RequireManagerOrAdminAsync(ct);
        var project = await LoadProjectForWriteAsync(projectId, ct);

        if (project.Status is InspectionProjectStatus.Completed or InspectionProjectStatus.Cancelled)
            throw new BusinessRuleException(ConflictErrorCodes.InvalidProjectState, "Không thể sửa phạm vi cột của dự án đã đóng hoặc đã hủy.");

        var targetTowerIds = await ResolveValidatedScopeTowerIdsAsync(
            project.RegionId, request.TransmissionLineIds, request.TowerIds, allowEmpty: false, ct);

        var currentRows = await _db.InspectionProjectTowers
            .Where(t => t.ProjectId == project.Id)
            .ToListAsync(ct);

        var targetSet = targetTowerIds.ToHashSet();
        var removedRows = currentRows.Where(r => !targetSet.Contains(r.TowerId)).ToList();
        if (removedRows.Count > 0)
            await EnsureTowersCanBeRemovedAsync(project.Id, removedRows, ct);

        if (removedRows.Count > 0)
            _db.InspectionProjectTowers.RemoveRange(removedRows);

        var existingIds = currentRows.Select(r => r.TowerId).ToHashSet();
        foreach (var towerId in targetTowerIds.Where(id => !existingIds.Contains(id)))
        {
            _db.InspectionProjectTowers.Add(new InspectionProjectTower
            {
                Id = Guid.NewGuid(),
                ProjectId = project.Id,
                TowerId = towerId
            });
        }

        Audit(project.Id, "PROJECT_TOWERS_UPDATED", new { Added = targetTowerIds.Count(id => !existingIds.Contains(id)), Removed = removedRows.Count });
        await SaveTranslatingConstraintsAsync(ct);

        return await BuildProjectDetailDtoAsync(project, ct);
    }

    public async Task<InspectionProjectDto> ActivateAsync(Guid projectId, CancellationToken ct)
    {
        await RequireManagerOrAdminAsync(ct);
        var project = await LoadProjectForWriteAsync(projectId, ct);

        if (project.Status != InspectionProjectStatus.Draft)
            throw new BusinessRuleException(ConflictErrorCodes.InvalidProjectState, $"Chỉ kích hoạt dự án từ Draft (hiện tại: {project.Status}).");

        if (project.EndDate <= project.StartDate)
            throw new BusinessRuleException("INVALID_PROJECT_DATES", "EndDate phải sau StartDate.");

        var hasTowers = await _db.InspectionProjectTowers.AnyAsync(t => t.ProjectId == project.Id, ct);
        if (!hasTowers)
            throw new BusinessRuleException("PROJECT_SCOPE_REQUIRED", "Dự án cần ít nhất 1 cột điện trong phạm vi trước khi kích hoạt.");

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

        var scopeTowerIds = await _db.InspectionProjectTowers.AsNoTracking()
            .Where(t => t.ProjectId == project.Id)
            .Select(t => t.TowerId)
            .ToListAsync(ct);
        var inspectedCount = await CountInspectedTowersAsync(project.Id, scopeTowerIds, ct);

        var requiresReason = missionProgress?.RequiresReason
            ?? ProjectRules.IsEarlyCloseReasonRequired(inspectedCount, scopeTowerIds.Count);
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
            Audit(project.Id, "PROJECT_COMPLETED", new { inspectedCount, Total = scopeTowerIds.Count, project.EarlyCloseReason });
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

    public async Task<PaginatedMakeupTowersResponse> GetMakeupTowersAsync(Guid projectId, int page, int pageSize, CancellationToken ct)
    {
        await RequireManagerOrAdminAsync(ct);

        var existsAccessible = await _accessFilter.ApplyToProjects(_db.InspectionProjects.AsNoTracking())
            .AnyAsync(p => p.Id == projectId, ct);
        if (!existsAccessible)
            throw new NotFoundException("InspectionProject", projectId);

        var scopeRows = await _db.InspectionProjectTowers.AsNoTracking()
            .Where(t => t.ProjectId == projectId)
            .Include(t => t.Tower!).ThenInclude(tw => tw.TransmissionLine)
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.TowerId)
            .ToListAsync(ct);

        var scopeTowerIds = scopeRows.Select(r => r.TowerId).ToList();
        var inspectedSet = await GetInspectedTowerSetAsync(projectId, scopeRows, ct);
        var lockedSet = await GetLockedTowerSetAsync(projectId, ct);

        var eligibleRows = scopeRows
            .Where(r => !inspectedSet.Contains(r.TowerId) && !lockedSet.Contains(r.TowerId))
            .ToList();

        var totalCount = eligibleRows.Count;
        var pageRows = eligibleRows.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        var pageTowerIds = pageRows.Select(r => r.TowerId).ToHashSet();

        // Lấy lý do Skipped gần nhất trong các nhiệm vụ đã kết thúc của dự án.
        var skippedHistory = await _db.MissionTargets.AsNoTracking()
            .Where(mt => pageTowerIds.Contains(mt.TowerId)
                && mt.InspectionStatus == MissionTargetInspectionStatus.Skipped
                && mt.Mission != null && !mt.Mission.IsDeleted
                && mt.Mission.ProjectId == projectId
                && (mt.Mission.Status == MissionStatus.Completed || mt.Mission.Status == MissionStatus.Cancelled))
            .Select(mt => new
            {
                mt.TowerId,
                mt.Notes,
                mt.Mission!.MissionCode,
                EventAt = mt.Mission.EndedAt ?? mt.UpdatedAt ?? mt.CreatedAt
            })
            .ToListAsync(ct);

        var latestSkipByTower = skippedHistory
            .GroupBy(x => x.TowerId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.EventAt).First());

        var items = pageRows.Select(row =>
        {
            var tower = row.Tower!;
            var hasSkip = latestSkipByTower.TryGetValue(row.TowerId, out var skip);
            return new ProjectMakeupTowerDto(
                row.TowerId,
                tower.TowerCode,
                tower.TransmissionLineId,
                tower.TransmissionLine?.LineCode,
                tower.SequenceOrder,
                tower.TowerType,
                hasSkip ? "Skipped" : "Pending",
                hasSkip ? skip!.Notes : null,
                hasSkip ? skip!.MissionCode : null,
                hasSkip ? DateTime.SpecifyKind(skip!.EventAt, DateTimeKind.Utc) : null,
                DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc));
        }).ToList();

        var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);
        return new PaginatedMakeupTowersResponse(items, new PaginationMetaData(page, pageSize, totalCount, totalPages));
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
            .Include(p => p.Manager)
            .FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new NotFoundException("InspectionProject", projectId);

        await _regionScope.EnsureRegionGrantedAsync(project.RegionId, ct);
        return project;
    }

    private async Task<List<Guid>> ResolveValidatedScopeTowerIdsAsync(
        Guid projectRegionId,
        IReadOnlyCollection<Guid>? transmissionLineIds,
        IReadOnlyCollection<Guid>? towerIds,
        bool allowEmpty,
        CancellationToken ct)
    {
        var resolved = new HashSet<Guid>();

        if (transmissionLineIds is { Count: > 0 })
        {
            var lineIds = transmissionLineIds.Where(id => id != Guid.Empty).Distinct().ToList();
            var lines = await _db.TransmissionLines.AsNoTracking()
                .Where(l => lineIds.Contains(l.Id))
                .Select(l => new { l.Id, l.RegionId })
                .ToListAsync(ct);

            if (lines.Count != lineIds.Count)
                throw new NotFoundException("TransmissionLine", lineIds.First(id => lines.All(l => l.Id != id)));
            if (lines.Any(l => l.RegionId != projectRegionId))
                throw new BusinessRuleException("PROJECT_TOWER_REGION_MISMATCH", "Tuyến dây phải thuộc cùng vùng với dự án.");

            var lineTowerIds = await _db.Towers.AsNoTracking()
                .Where(t => t.TransmissionLineId.HasValue && lineIds.Contains(t.TransmissionLineId.Value) && t.IsActive)
                .Select(t => t.Id)
                .ToListAsync(ct);
            foreach (var tid in lineTowerIds)
                resolved.Add(tid);
        }

        if (towerIds is { Count: > 0 })
        {
            foreach (var tid in towerIds.Where(id => id != Guid.Empty))
                resolved.Add(tid);
        }

        if (resolved.Count == 0)
        {
            if (allowEmpty)
                return [];
            throw new BusinessRuleException("PROJECT_SCOPE_REQUIRED", "Phạm vi dự án cần ít nhất 1 cột điện hợp lệ.");
        }

        var towers = await _db.Towers.AsNoTracking()
            .Where(t => resolved.Contains(t.Id))
            .Select(t => new { t.Id, t.RegionId, t.IsActive })
            .ToListAsync(ct);

        if (towers.Count != resolved.Count || towers.Any(t => !t.IsActive))
            throw new BusinessRuleException("PROJECT_TOWER_INACTIVE", "Cột điện không tồn tại hoặc đang ngừng hoạt động.");

        if (towers.Any(t => t.RegionId != projectRegionId))
            throw new BusinessRuleException("PROJECT_TOWER_REGION_MISMATCH", "Cột điện phải thuộc cùng vùng với dự án.");

        return resolved.ToList();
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

    private async Task EnsureTowersCanBeRemovedAsync(Guid projectId, IReadOnlyCollection<InspectionProjectTower> removedRows, CancellationToken ct)
    {
        var removedIds = removedRows.Select(r => r.TowerId).ToHashSet();

        if (removedRows.Any(r => r.IsInspected))
            throw new BusinessRuleException(ConflictErrorCodes.TowerHasInspectionResult, "Không thể bỏ cột đã có kết quả kiểm tra trong dự án.");

        var projectMissionIds = await _db.Missions.AsNoTracking()
            .Where(m => m.ProjectId == projectId)
            .Select(m => m.Id)
            .ToListAsync(ct);

        if (projectMissionIds.Count > 0)
        {
            var treatCompletedScopeAsCovered = ProjectMissionProgressCutover.IsActive(_missionProgressCutover);
            var hasCompletedInspected = await _db.MissionTargets.AsNoTracking()
                .AnyAsync(mt => removedIds.Contains(mt.TowerId)
                    && (mt.InspectionStatus == MissionTargetInspectionStatus.Inspected || treatCompletedScopeAsCovered)
                    && mt.Mission != null && !mt.Mission.IsDeleted
                    && mt.Mission.ProjectId == projectId
                    && mt.Mission.Status == MissionStatus.Completed, ct);
            if (hasCompletedInspected)
                throw new BusinessRuleException(ConflictErrorCodes.TowerHasInspectionResult, "Không thể bỏ cột đã xác nhận kiểm tra trong dự án.");

            var hasMedia = await _db.InspectionMedia.AsNoTracking()
                .AnyAsync(im => im.TowerId.HasValue && removedIds.Contains(im.TowerId.Value)
                    && im.MissionId.HasValue && projectMissionIds.Contains(im.MissionId.Value), ct);
            if (hasMedia)
                throw new BusinessRuleException(ConflictErrorCodes.TowerHasInspectionResult, "Không thể bỏ cột đã có media kiểm tra trong dự án.");

            var hasAnomaly = await _db.DetectedAnomalies.AsNoTracking()
                .AnyAsync(da => da.TowerId.HasValue && removedIds.Contains(da.TowerId.Value)
                    && da.Media != null && da.Media.MissionId.HasValue && projectMissionIds.Contains(da.Media.MissionId.Value), ct);
            if (hasAnomaly)
                throw new BusinessRuleException(ConflictErrorCodes.TowerHasInspectionResult, "Không thể bỏ cột đã ghi nhận khuyết tật trong dự án.");
        }

        var inActiveMf01 = await _db.PreMissionAssessmentTowers.AsNoTracking()
            .AnyAsync(at => removedIds.Contains(at.TowerId)
                && at.Assessment != null && !at.Assessment.IsDeleted
                && at.Assessment.ProjectId == projectId
                && (at.Assessment.Status == PreMissionAssessmentStatus.Evaluating
                    || at.Assessment.Status == PreMissionAssessmentStatus.Ready
                    || at.Assessment.Status == PreMissionAssessmentStatus.NotReady), ct);
        if (inActiveMf01)
            throw new BusinessRuleException(ConflictErrorCodes.TowerInActiveAssessmentOrMission, "Không thể bỏ cột đang nằm trong hồ sơ MF01 hiệu lực của dự án.");

        var inActiveMission = await _db.MissionTargets.AsNoTracking()
            .AnyAsync(mt => removedIds.Contains(mt.TowerId)
                && mt.Mission != null && !mt.Mission.IsDeleted
                && mt.Mission.ProjectId == projectId
                && mt.Mission.Status != MissionStatus.Completed
                && mt.Mission.Status != MissionStatus.Cancelled, ct);
        if (inActiveMission)
            throw new BusinessRuleException(ConflictErrorCodes.TowerInActiveAssessmentOrMission, "Không thể bỏ cột đang nằm trong nhiệm vụ chưa kết thúc của dự án.");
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

    private async Task<HashSet<Guid>> GetInspectedTowerSetAsync(
        Guid projectId, IReadOnlyCollection<InspectionProjectTower> scopeRows, CancellationToken ct)
    {
        var inspectedSet = scopeRows.Where(r => r.IsInspected).Select(r => r.TowerId).ToHashSet();
        var scopeIds = scopeRows.Select(r => r.TowerId).ToHashSet();
        if (scopeIds.Count == 0)
            return inspectedSet;

        var fromCompletedMissions = await _db.MissionTargets.AsNoTracking()
            .Where(mt => scopeIds.Contains(mt.TowerId)
                && mt.InspectionStatus == MissionTargetInspectionStatus.Inspected
                && mt.Mission != null && !mt.Mission.IsDeleted
                && mt.Mission.ProjectId == projectId
                && mt.Mission.Status == MissionStatus.Completed)
            .Select(mt => mt.TowerId)
            .Distinct()
            .ToListAsync(ct);

        foreach (var tid in fromCompletedMissions)
            inspectedSet.Add(tid);

        return inspectedSet;
    }

    private async Task<int> CountInspectedTowersAsync(Guid projectId, IReadOnlyCollection<Guid> scopeTowerIds, CancellationToken ct)
    {
        if (scopeTowerIds.Count == 0)
            return 0;

        var rows = await _db.InspectionProjectTowers.AsNoTracking()
            .Where(t => t.ProjectId == projectId)
            .ToListAsync(ct);
        var set = await GetInspectedTowerSetAsync(projectId, rows, ct);
        return set.Count;
    }

    private async Task<HashSet<Guid>> GetLockedTowerSetAsync(Guid projectId, CancellationToken ct)
    {
        var locked = await _db.MissionTargets.AsNoTracking()
            .Where(mt => mt.Mission != null && !mt.Mission.IsDeleted
                && mt.Mission.ProjectId == projectId
                && mt.Mission.Status != MissionStatus.Draft
                && mt.Mission.Status != MissionStatus.Completed
                && mt.Mission.Status != MissionStatus.Cancelled)
            .Select(mt => mt.TowerId)
            .Distinct()
            .ToListAsync(ct);

        return locked.ToHashSet();
    }

    private async Task<InspectionProjectDto> BuildProjectDtoAsync(InspectionProject project, CancellationToken ct)
    {
        var scopeRows = await _db.InspectionProjectTowers.AsNoTracking()
            .Where(t => t.ProjectId == project.Id)
            .ToListAsync(ct);
        var inspectedSet = await GetInspectedTowerSetAsync(project.Id, scopeRows, ct);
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
            project.ManagerId,
            project.Manager?.FullName ?? project.Manager?.Email,
            project.Status.ToString(),
            DateTime.SpecifyKind(project.StartDate, DateTimeKind.Utc),
            DateTime.SpecifyKind(project.EndDate, DateTimeKind.Utc),
            project.EarlyCloseReason,
            project.ClosedAt.HasValue ? DateTime.SpecifyKind(project.ClosedAt.Value, DateTimeKind.Utc) : null,
            project.ClosedById,
            scopeRows.Count,
            inspectedSet.Count,
            ProjectRules.CalculateProgressPercent(inspectedSet.Count, scopeRows.Count),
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
        var scopeRows = await _db.InspectionProjectTowers.AsNoTracking()
            .Where(t => t.ProjectId == project.Id)
            .Include(t => t.Tower!).ThenInclude(tw => tw.TransmissionLine)
            .OrderBy(t => t.Tower!.SequenceOrder)
            .ThenBy(t => t.Tower!.TowerCode)
            .ToListAsync(ct);

        var inspectedSet = await GetInspectedTowerSetAsync(project.Id, scopeRows, ct);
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

        var towers = scopeRows.Select(r => new ProjectTowerDto(
            r.TowerId,
            r.Tower!.TowerCode,
            r.Tower.TransmissionLineId,
            r.Tower.TransmissionLine?.LineCode,
            r.Tower.SequenceOrder,
            r.Tower.TowerType,
            inspectedSet.Contains(r.TowerId),
            r.LastConfirmedAt.HasValue ? DateTime.SpecifyKind(r.LastConfirmedAt.Value, DateTimeKind.Utc) : null)).ToList();

        return new InspectionProjectDetailDto(
            project.Id,
            project.ProjectCode,
            project.Name,
            project.Description,
            project.RegionId,
            project.Region?.Name,
            project.ManagerId,
            project.Manager?.FullName ?? project.Manager?.Email,
            project.Status.ToString(),
            DateTime.SpecifyKind(project.StartDate, DateTimeKind.Utc),
            DateTime.SpecifyKind(project.EndDate, DateTimeKind.Utc),
            project.EarlyCloseReason,
            project.ClosedAt.HasValue ? DateTime.SpecifyKind(project.ClosedAt.Value, DateTimeKind.Utc) : null,
            project.ClosedById,
            scopeRows.Count,
            inspectedSet.Count,
            ProjectRules.CalculateProgressPercent(inspectedSet.Count, scopeRows.Count),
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

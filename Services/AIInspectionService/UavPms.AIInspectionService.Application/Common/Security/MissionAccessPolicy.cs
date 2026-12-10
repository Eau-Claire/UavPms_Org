using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UavPms.AIInspectionService.Domain.Common;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.AIInspectionService.Application.Common.Security;

/// <summary>
/// Quyền trên nhiệm vụ và defect của nhiệm vụ (spec §4 v2.1), dùng chung cho mọi API của AIInspectionService.
/// Cùng luật với <c>MissionScope</c> bên OperationsService, tách theo role (nhiều role thì hợp quyền):
/// SystemAdmin tất cả; Manager theo vùng trực tiếp; thành viên thực thi đọc theo vùng hoặc nhiệm vụ được giao;
/// nhiệm vụ standalone (STD-) chỉ người upload. Người tạo / phụ trách không được ngoại lệ vượt vùng.
/// </summary>
public interface IMissionAccessPolicy
{
    /// <summary>Phạm vi để lọc danh sách defect trong SQL.</summary>
    Task<MissionVisibility> GetVisibilityAsync();

    /// <summary>
    /// Xem defect: SystemAdmin, thành viên được giao, Manager của vùng nhiệm vụ, chủ nhiệm vụ standalone.
    /// Defect không gắn nhiệm vụ (<paramref name="mission"/> null) chỉ SystemAdmin xem.
    /// </summary>
    Task<bool> CanViewAsync(Mission? mission);

    /// <summary>Duyệt defect, đổi cột, chạy lại AI: SystemAdmin hoặc Analyst được giao vai trò ANALYST trong nhiệm vụ.</summary>
    Task<bool> CanReviewAsync(Mission? mission);

    /// <summary>
    /// Upload ảnh/video: vào nhiệm vụ là SystemAdmin, Inspector/Analyst được giao (vai trò khớp role tài khoản);
    /// standalone (<paramref name="mission"/> null) là SystemAdmin và Analyst. Manager, Technician không upload.
    /// </summary>
    Task<bool> CanUploadAsync(Mission? mission);

    /// <summary>Kiểm tra vùng được gán trực tiếp trong UserGeographicScopes (SystemAdmin luôn true).</summary>
    Task<bool> IsInDirectRegionAsync(Guid regionId);

    /// <summary>Quyền xem/duyệt defect (hỗ trợ cả defect thuộc Mission và báo lỗi hiện trường không gắn Mission).</summary>
    Task<bool> CanAccessAnomalyAsync(DetectedAnomaly anomaly, bool requireReviewPermission);
}

public sealed class MissionAccessPolicy : IMissionAccessPolicy
{
    private readonly IGenericRepository<MissionAssignment> _assignments;
    private readonly IGenericRepository<UserGeographicScope> _scopes;
    private readonly ICurrentUserServices _currentUser;

    public MissionAccessPolicy(
        IGenericRepository<MissionAssignment> assignments,
        IGenericRepository<UserGeographicScope> scopes,
        IGenericRepository<Region> regions,
        ICurrentUserServices currentUser)
    {
        _assignments = assignments;
        _scopes = scopes;
        _currentUser = currentUser;
    }

    public async Task<MissionVisibility> GetVisibilityAsync()
    {
        if (HasRole(UserRoles.SystemAdmin))
            return MissionVisibility.Everything;

        var assignedRegions = await RegionIdsAsync();
        return new MissionVisibility(false, _currentUser.UserId, assignedRegions)
        {
            AssignmentRoles = _currentUser.Roles.Select(role => role.ToUpperInvariant()).ToArray(),
            CanViewStandalone = HasRole(UserRoles.Analyst),
            CanViewDraft = HasRole(UserRoles.Manager),
            CanViewAssignedTickets = HasRole(UserRoles.Technician)
        };
    }

    public async Task<bool> CanViewAsync(Mission? mission)
    {
        if (HasRole(UserRoles.SystemAdmin))
            return true;
        if (mission == null)
            return false;
        if (IsStandalone(mission))
            return HasRole(UserRoles.Analyst) && mission.ManagerId == _currentUser.UserId;
        if (!mission.RegionId.HasValue)
            return false;
        if (mission.Status == Mission.DraftStatus)
            return HasRole(UserRoles.Manager) && await IsInRegionAsync(mission);
        if (await IsInRegionAsync(mission))
            return true;
        return await IsAssignedAsync(mission.Id, role: null);
    }

    public async Task<bool> CanReviewAsync(Mission? mission)
    {
        if (HasRole(UserRoles.SystemAdmin))
            return true;
        if (mission == null || !HasRole(UserRoles.Analyst))
            return false;
        if (!await IsInRegionAsync(mission))
            return false;
        return await IsAssignedAsync(mission.Id, MissionAssignment.AnalystRole);
    }

    public async Task<bool> CanUploadAsync(Mission? mission)
    {
        if (HasRole(UserRoles.SystemAdmin))
            return true;
        if (mission == null)
            return HasRole(UserRoles.Analyst);
        if (!await IsInRegionAsync(mission))
            return false;

        // Vai trò phân công phải khớp role của tài khoản (giống OperationsService).
        if (HasRole(UserRoles.Inspector) && await IsAssignedAsync(mission.Id, MissionAssignment.InspectorRole))
            return true;
        return HasRole(UserRoles.Analyst) && await IsAssignedAsync(mission.Id, MissionAssignment.AnalystRole);
    }

    public async Task<bool> IsInDirectRegionAsync(Guid regionId)
    {
        if (HasRole(UserRoles.SystemAdmin))
            return true;
        return (await RegionIdsAsync()).Contains(regionId);
    }

    public async Task<bool> CanAccessAnomalyAsync(DetectedAnomaly anomaly, bool requireReviewPermission)
    {
        if (HasRole(UserRoles.SystemAdmin))
            return true;

        if (anomaly.Media?.Mission != null)
        {
            return requireReviewPermission
                ? await CanReviewAsync(anomaly.Media.Mission)
                : await CanViewAsync(anomaly.Media.Mission);
        }

        // Báo lỗi hiện trường (không gắn Mission): kiểm tra UserGeographicScopes trực tiếp theo vùng của Tower/Span.
        if (!anomaly.ReportedById.HasValue)
            return false;
        if (requireReviewPermission && !HasRole(UserRoles.Analyst))
            return false;
        if (!requireReviewPermission && HasRole(UserRoles.Technician) &&
            anomaly.SourceTicket is { IsDeleted: false } ticket && ticket.TechnicianId == _currentUser.UserId)
            return true;

        var assetRegionId = anomaly.Tower?.RegionId ?? anomaly.Span?.TransmissionLine?.RegionId;
        return assetRegionId.HasValue && await IsInDirectRegionAsync(assetRegionId.Value);
    }

    private static bool IsStandalone(Mission mission) =>
        mission.MissionCode.StartsWith(Mission.StandaloneCodePrefix, StringComparison.Ordinal);

    private bool HasRole(string role) => _currentUser.Roles.Contains(role, StringComparer.OrdinalIgnoreCase);

    private async Task<bool> IsAssignedAsync(Guid missionId, string? role)
    {
        var userId = _currentUser.UserId;
        var rows = await _assignments.FindAsync(a =>
            a.MissionId == missionId &&
            a.UserId == userId &&
            !a.IsDeleted && a.Status == MissionAssignment.ActiveStatus);
        return rows.Any(a =>
            (HasRole(UserRoles.Inspector) && string.Equals(MissionAssignment.InspectorRole, a.AssignmentRole, StringComparison.OrdinalIgnoreCase) ||
             HasRole(UserRoles.Analyst) && string.Equals(MissionAssignment.AnalystRole, a.AssignmentRole, StringComparison.OrdinalIgnoreCase) ||
             HasRole(UserRoles.Technician) && string.Equals(MissionAssignment.TechnicianRole, a.AssignmentRole, StringComparison.OrdinalIgnoreCase)) &&
            (role == null || string.Equals(a.AssignmentRole, role, StringComparison.OrdinalIgnoreCase)));
    }

    private async Task<bool> IsInRegionAsync(Mission mission) =>
        mission.RegionId is Guid regionId && (await RegionIdsAsync()).Contains(regionId);

    /// <summary>Chỉ vùng được gán trực tiếp; không giữ quyền đã bị thu hồi trong cache.</summary>
    private async Task<IReadOnlyCollection<Guid>> RegionIdsAsync()
    {
        var userId = _currentUser.UserId;
        var granted = (await _scopes.FindAsync(s => s.UserId == userId && !s.IsDeleted)).Select(s => s.RegionId).ToList();
        return granted;
    }
}

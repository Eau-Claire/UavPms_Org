using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Domain.Interfaces.Repositories;

public interface IMissionRepository : IGenericRepository<Mission>
{
    Task<(IReadOnlyList<Mission> Items, int TotalCount)> GetMissionsPagedAsync(
        int page,
        int pageSize,
        string? search,
        string? status,
        string? sortBy = "createdAt",
        bool sortDescending = true,
        string? priority = null);

    /// <summary>Nhiệm vụ của người gọi: đang được giao hoặc do mình tạo, trong phạm vi người gọi còn được xem.</summary>
    Task<IReadOnlyList<Mission>> GetMissionsByAssignedUserAsync(Guid userId);
    
    Task<Mission?> GetMissionDetailsByIdAsync(Guid id);
    /// <summary>Người gọi hiện tại có được xem nhiệm vụ này không (luật tách theo role, spec §4).</summary>
    Task<bool> CurrentUserCanViewAsync(Guid missionId, CancellationToken cancellationToken);
    Task<bool> UserCanManageAsync(Guid missionId, Guid userId, bool global, CancellationToken cancellationToken);

    /// <summary>Cancels the mission's Active resource bookings (saved with the unit of work).</summary>
    Task CancelActiveBookingsAsync(Guid missionId, CancellationToken cancellationToken = default);

    /// <summary>Ghi danh sách lỗi ưu tiên (mã hoặc tên DefectCategories) vào bảng MissionPriorityDefects; mã không tồn tại bị bỏ qua.</summary>
    Task SetPriorityDefectsAsync(Mission mission, IEnumerable<string>? categoryCodes, CancellationToken cancellationToken = default);

    /// <summary>Còn nhiệm vụ chưa kết thúc (khác Completed / Cancelled) nhắm tới cột này.</summary>
    Task<bool> HasUnfinishedMissionForTowerAsync(Guid towerId, CancellationToken cancellationToken = default);

    /// <summary>Còn nhiệm vụ chưa kết thúc nhắm tới ít nhất một cột trong tập truyền vào.</summary>
    Task<bool> HasUnfinishedMissionForAnyTowerAsync(IReadOnlyCollection<Guid> towerIds, CancellationToken cancellationToken = default);

    /// <summary>Còn nhiệm vụ chưa kết thúc nhắm tới bất kỳ cột nào của tuyến.</summary>
    Task<bool> HasUnfinishedMissionForLineAsync(Guid transmissionLineId, CancellationToken cancellationToken = default);

    /// <summary>Còn nhiệm vụ chưa kết thúc (khác Completed / Cancelled) thuộc vùng này.</summary>
    Task<bool> HasUnfinishedMissionInRegionAsync(Guid regionId, CancellationToken cancellationToken = default);
}

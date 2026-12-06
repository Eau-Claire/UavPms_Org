using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UavPms.AIInspectionService.Domain.Common;
using UavPms.AIInspectionService.Domain.Entities;

namespace UavPms.AIInspectionService.Domain.Interfaces.Repositories;

public interface IAnomalyRepository : IGenericRepository<DetectedAnomaly>
{
    Task<DetectedAnomaly?> GetByIdWithDetailAsync(Guid id);
    /// <summary>Defect hiện hành (chưa bị thay thế) mà người gọi được xem.</summary>
    Task<IReadOnlyList<DetectedAnomaly>> GetAllWithDetailsAsync(MissionVisibility visibility);
    /// <summary>Defect đang chờ duyệt mà người gọi được xem.</summary>
    Task<IReadOnlyList<DetectedAnomaly>> GetPendingWithDetailsAsync(MissionVisibility visibility);
    Task<IReadOnlyList<DetectedAnomaly>> GetByTowerIdWithDetailsAsync(Guid towerId);
    /// <summary>Danh sách báo lỗi hiện trường phân trang 1-based, sắp xếp mới nhất trước (BE-REQ-203).</summary>
    Task<(IReadOnlyList<DetectedAnomaly> Items, int TotalCount)> GetFieldReportsPagedAsync(
        IReadOnlyCollection<Guid>? allowedRegionIds,
        int page,
        int pageSize,
        string? status = null,
        string? severity = null,
        string? targetAssetType = null,
        Guid? regionFilterId = null,
        string? search = null,
        CancellationToken cancellationToken = default);
}

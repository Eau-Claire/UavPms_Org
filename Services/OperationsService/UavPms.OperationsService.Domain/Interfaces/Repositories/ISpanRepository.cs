using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Domain.Interfaces.Repositories;

public interface ISpanRepository : IGenericRepository<Span>
{
    Task<(IReadOnlyList<Span> Items, int TotalCount)> GetPagedAsync(
        int page,
        int pageSize,
        Guid? regionId,
        Guid? transmissionLineId,
        bool includeInactive,
        string? search,
        string? sortBy = null,
        string? sortOrder = null,
        CancellationToken cancellationToken = default);

    /// <summary>Đọc chi tiết khoảng cột theo ID trong phạm vi vùng (bỏ lọc Span.IsActive để xem lịch sử).</summary>
    Task<Span?> GetAccessibleByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Lấy toàn bộ Span đang active của tuyến (không lọc scope, dùng cho đồng bộ topology).</summary>
    Task<IReadOnlyList<Span>> GetActiveByLineIdAsync(Guid transmissionLineId, bool track = true, CancellationToken cancellationToken = default);

    /// <summary>Lấy mọi Span (!IsDeleted, cả active và inactive) của tuyến để ưu tiên khôi phục đúng Id cũ khi bật lại cột (BE-REQ-208 B2).</summary>
    Task<IReadOnlyList<Span>> GetAllByLineIdAsync(Guid transmissionLineId, bool track = true, CancellationToken cancellationToken = default);

    /// <summary>Lấy toàn bộ Span đang active liền kề với cột (FromTowerId hoặc ToTowerId).</summary>
    Task<IReadOnlyList<Span>> GetActiveAdjacentToTowerAsync(Guid towerId, bool track = true, CancellationToken cancellationToken = default);

    Task AddRangeAsync(IEnumerable<Span> spans, CancellationToken cancellationToken = default);
}

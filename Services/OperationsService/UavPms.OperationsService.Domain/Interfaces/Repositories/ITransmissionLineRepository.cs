using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Domain.Interfaces.Repositories;

public interface ITransmissionLineRepository : IGenericRepository<TransmissionLine>
{
    Task<(IReadOnlyList<TransmissionLine> Items, int TotalCount)> GetPagedAsync(
        int page,
        int pageSize,
        Guid? regionId,
        bool? isActive,
        string? search,
        string? sortBy = null,
        string? sortOrder = null,
        CancellationToken cancellationToken = default,
        bool includeInactive = false);

    /// <summary>Lấy chi tiết tuyến kèm cột và khoảng cột trong phạm vi vùng người gọi (ngoài vùng trả null → 404).</summary>
    Task<TransmissionLine?> GetAccessibleDetailByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Đọc tuyến theo ID không lọc scope (dùng cho write handler trước khi kiểm quyền ghi 403).</summary>
    Task<TransmissionLine?> GetByIdUnscopedAsync(Guid id, bool track = true, CancellationToken cancellationToken = default);

    /// <summary>Tra cứu danh sách tuyến theo mã LineCode (không lọc scope, phục vụ import CSV/Excel).</summary>
    Task<IReadOnlyList<TransmissionLine>> GetByCodesUnscopedAsync(IEnumerable<string> lineCodes, CancellationToken cancellationToken = default);

    /// <summary>Kiểm trùng LineCode (không phân biệt hoa thường, bỏ qua bản ghi đã xóa mềm).</summary>
    Task<bool> LineCodeExistsAsync(string lineCode, Guid? excludeId = null, CancellationToken cancellationToken = default);

    /// <summary>Kiểm tuyến vẫn còn ít nhất một cột chưa xóa mềm.</summary>
    Task<bool> HasNonDeletedTowersAsync(Guid lineId, CancellationToken cancellationToken = default);

    /// <summary>Kiểm tuyến đang được dự án tham chiếu (kể cả dự án đã xóa mềm, vì FK tổ hợp tuyến–vùng tính mọi dòng).</summary>
    Task<bool> HasProjectsAsync(Guid lineId, CancellationToken cancellationToken = default);
}

using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Domain.Interfaces.Repositories;

public interface IRegionRepository : IGenericRepository<Region>
{
    Task<(IReadOnlyList<Region> Items, int TotalCount)> GetRegionsPagedAsync(
        int page,
        int pageSize,
        string? searchTerm,
        bool includeInactive = false,
        string? type = null,
        Guid? parentId = null
    );

    /// <summary>Đọc vùng bỏ qua lọc phạm vi người gọi để kiểm tra vùng cha Cấp 1 khi Manager sửa vùng Cấp 2.</summary>
    Task<Region?> GetByIdUnscopedAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Kiểm tra vùng còn tuyến/cột/UAV/dự án hoặc vùng con đang hoạt động (BE-REQ-208 B3).</summary>
    Task<bool> HasActiveAssetsOrChildrenAsync(Guid regionId, CancellationToken cancellationToken = default);

    /// <summary>Mã đã được khu vực khác dùng (tính cả khu vực đã xóa mềm và ngoài phạm vi người gọi).</summary>
    Task<bool> CodeExistsAsync(string code, Guid? excludeId);
}
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Domain.Entities;

namespace UavPms.OperationsService.Domain.Interfaces.Repositories;

public interface ITowerRepository : IGenericRepository<Tower>
{
    Task<IReadOnlyList<Tower>> GetTowersInBoundingBoxAsync(double minLat, double minLng, double maxLat, double maxLng);
    Task<IReadOnlyList<Tower>> GetTowersWithinDistanceAsync(double latitude, double longitude, double distanceInMeters);

    Task<(IReadOnlyList<Tower> Items, int TotalCount)> GetTowersPagedAsync(
        int page,
        int pageSize,
        Guid? regionId,
        string? search,
        Guid? transmissionLineId = null,
        bool? isActive = null,
        string? sortBy = null,
        string? sortOrder = null,
        bool includeInactive = false);

    /// <summary>Tower (with region &amp; transmission line) if it exists and the current user may see it.</summary>
    Task<Tower?> GetAccessibleByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Đọc cột theo ID không lọc scope (dùng cho write handler trước khi kiểm quyền ghi 403).</summary>
    Task<Tower?> GetByIdUnscopedAsync(Guid id, bool track = true, CancellationToken cancellationToken = default);

    /// <summary>Kiểm trùng (TransmissionLineId, TowerCode) trên các cột chưa xóa mềm.</summary>
    Task<bool> ExistsInLineAsync(Guid transmissionLineId, string towerCode, Guid? excludeTowerId = null, CancellationToken cancellationToken = default);

    /// <summary>Lấy danh sách cột thuộc một tuyến theo thứ tự SequenceOrder tăng dần (không lọc scope).</summary>
    Task<IReadOnlyList<Tower>> GetByLineIdUnscopedAsync(Guid transmissionLineId, bool activeOnly = false, bool track = true, CancellationToken cancellationToken = default);

    /// <summary>Accessible towers whose point lies inside or on the polygon.</summary>
    Task<IReadOnlyList<Tower>> GetTowersIntersectingAsync(Polygon polygon, Guid? regionId, Guid? transmissionLineId = null, CancellationToken cancellationToken = default);

    /// <summary>Mọi mã cột đã dùng, kể cả cột ngoài vùng người gọi và cột đã xóa mềm.</summary>
    Task<IReadOnlyList<string>> GetAllTowerCodesAsync(CancellationToken cancellationToken = default);

    /// <summary>Mã cột trong phạm vi một vùng (dùng cho import legacy theo RegionCode).</summary>
    Task<IReadOnlyList<string>> GetCodesByRegionAsync(Guid regionId, CancellationToken cancellationToken = default);
}

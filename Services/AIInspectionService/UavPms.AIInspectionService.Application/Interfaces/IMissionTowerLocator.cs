namespace UavPms.AIInspectionService.Application.Interfaces;

public interface IMissionTowerLocator
{
    Task<Guid?> NearestTowerAsync(Guid missionId, double latitude, double longitude, CancellationToken cancellationToken);

    /// <summary>Khoảng cột đang hoạt động gần nhất có cả hai cột đầu mút là cột mục tiêu của nhiệm vụ; null khi không có.</summary>
    Task<Guid?> NearestSpanAsync(Guid missionId, double latitude, double longitude, CancellationToken cancellationToken);
}

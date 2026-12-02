namespace UavPms.AIInspectionService.Application.Interfaces;

public interface IMissionTowerLocator
{
    Task<Guid?> NearestTowerAsync(Guid missionId, double latitude, double longitude, CancellationToken cancellationToken);
}

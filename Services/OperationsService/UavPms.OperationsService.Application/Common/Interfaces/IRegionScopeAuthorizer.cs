namespace UavPms.OperationsService.Application.Common.Interfaces;

/// <summary>
/// Kiểm tra quyền ghi của người gọi đối với khu vực cụ thể theo UserGeographicScopes trực tiếp.
/// </summary>
public interface IRegionScopeAuthorizer
{
    Task EnsureRegionGrantedAsync(Guid regionId, CancellationToken cancellationToken = default);
}

using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.Interfaces;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;

namespace UavPms.OperationsService.Infrastructure.Authorization;

public sealed class RegionScopeAuthorizer : IRegionScopeAuthorizer
{
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserServices _currentUser;

    public RegionScopeAuthorizer(ApplicationDbContext context, ICurrentUserServices currentUser)
    {
        _context = context;
        _currentUser = currentUser;
    }

    public async Task EnsureRegionGrantedAsync(Guid regionId, CancellationToken cancellationToken = default)
    {
        if (!await RegionScope.IsGrantedAsync(_context, _currentUser, regionId, cancellationToken))
        {
            throw new ForbiddenException("REGION_OUTSIDE_MANAGER_SCOPE");
        }
    }
}

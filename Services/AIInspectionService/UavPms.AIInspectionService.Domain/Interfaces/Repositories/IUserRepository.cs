using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UavPms.AIInspectionService.Domain.Entities;

namespace UavPms.AIInspectionService.Domain.Interfaces.Repositories;

public interface IUserRepository : IGenericRepository<User>
{
    Task<User?> GetByEmailWithRolesAsync(string email);
    Task<List<User>> GetUsersByRoleAsync(string roleName);
    Task<User?> GetByIdWithRolesAsync(Guid id);
    Task<(List<User> Items, int TotalItems)> GetUsersPagedAsync(int page, int pageSize, string? search);
    Task<IReadOnlyList<Guid>> GetActiveUserIdsByRoleInRegionAsync(Guid regionId, string roleName, CancellationToken cancellationToken = default);
}

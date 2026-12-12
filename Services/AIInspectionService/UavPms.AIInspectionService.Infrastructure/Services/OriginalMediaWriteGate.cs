using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.AIInspectionService.Infrastructure.Services;

public sealed class OriginalMediaWriteGate : IOriginalMediaWriteGate
{
    private readonly ApplicationDbContext _db;

    public OriginalMediaWriteGate(ApplicationDbContext db) => _db = db;

    public async Task ExecuteAsync(Guid missionId, Func<CancellationToken, Task> persistAsync, CancellationToken cancellationToken = default)
    {
        if (!_db.Database.IsRelational())
        {
            var status = await _db.Missions.AsNoTracking()
                .Where(m => m.Id == missionId && !m.IsDeleted)
                .Select(m => m.Status)
                .SingleOrDefaultAsync(cancellationToken);
            EnsureOpenForOriginalMedia(status);
            await persistAsync(cancellationToken);
            return;
        }

        await _db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
            // Khóa hàng Missions để tuần tự hóa với CompleteAsync ở OperationsService.
            await _db.Database.ExecuteSqlInterpolatedAsync($"""
                SELECT "Id" FROM "Missions" WHERE "Id" = {missionId} FOR UPDATE
                """, cancellationToken);
            var status = await _db.Missions.AsNoTracking()
                .Where(m => m.Id == missionId && !m.IsDeleted)
                .Select(m => m.Status)
                .SingleOrDefaultAsync(cancellationToken);
            EnsureOpenForOriginalMedia(status);

            await persistAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
    }

    private static void EnsureOpenForOriginalMedia(string? status)
    {
        if (string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException(
                ConflictErrorCodes.MissionOriginalMediaClosed,
                "Cannot upload original media after the mission has completed.");
        }
    }
}

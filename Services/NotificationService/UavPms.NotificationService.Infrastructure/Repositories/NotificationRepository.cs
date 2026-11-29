namespace UavPms.NotificationService.Infrastructure.Repositories;

using UavPms.NotificationService.Domain.Entities;
using UavPms.NotificationService.Domain.Interfaces.Repositories;
using UavPms.NotificationService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public class NotificationRepository : GenericRepository<Notification>, INotificationRepository
{
    public NotificationRepository(ApplicationDbContext context) : base(context)
    {
    }

    public async Task<List<Notification>> GetByUserAsync(Guid userId)
    {
        return await _context.Notifications
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.SentAt)
            .ToListAsync();
    }

    public async Task<int> GetUnreadCountByUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _context.Notifications
            .CountAsync(x => x.UserId == userId && x.ReadAt == null, cancellationToken);
    }

    public Task<Notification?> GetByOwnerAsync(Guid id, Guid userId, CancellationToken cancellationToken)
    {
        return _context.Notifications.FirstOrDefaultAsync(
            notification => notification.Id == id && notification.UserId == userId, cancellationToken);
    }

    public async Task<List<Notification>> GetUnpushedNotificationsWithActiveUserAsync(int maxCount)
    {
        return await _context.Notifications
            .Include(x => x.User)
            .Where(x => x.PushedAt == null)
            .OrderBy(x => x.SentAt)
            .Take(maxCount)
            .ToListAsync();
    }
}

using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Infrastructure.Persistence;

namespace UavPms.OperationsService.Infrastructure.Repositories;

public class AuditLogRepository : GenericRepository<AuditLog>, IAuditLogRepository
{
    private static readonly string[] ExcludedTechnicalTables =
    [
        "refreshtokens",
        "trusteddevices",
        "usertrusteddevices",
        "otpverifications",
        "notifications",
        "outboxmessages",
        "inboxmessages",
        "processedinboxevents"
    ];

    public AuditLogRepository(ApplicationDbContext context) : base(context)
    {
    }

    public async Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAuditLogsPagedAsync(int page, int pageSize, string? search, string? tableName, string? actionType)
    {
        // Chỉ hiển thị nhật ký thao tác của người dùng thật, ẩn sự kiện hệ thống nền và bảng kỹ thuật nội bộ.
        var query = _context.AuditLogs
            .Include(x => x.User)
            .AsNoTracking()
            .Where(x => x.UserId != null
                && (x.TableName == null || !ExcludedTechnicalTables.Contains(x.TableName.ToLower())));

        if (!string.IsNullOrEmpty(tableName))
        {
            var lowerTable = tableName.ToLower();
            query = query.Where(x => x.TableName.ToLower() == lowerTable);
        }

        if (!string.IsNullOrEmpty(actionType))
        {
            var lowerAction = actionType.ToLower();
            query = query.Where(x => x.ActionType.ToLower() == lowerAction);
        }

        if (!string.IsNullOrEmpty(search))
        {
            var lowerSearch = search.ToLower();
            query = query.Where(x =>
                (x.TableName != null && x.TableName.ToLower().Contains(lowerSearch))
                || (x.ActionType != null && x.ActionType.ToLower().Contains(lowerSearch))
                || (x.IpAddress != null && x.IpAddress.ToLower().Contains(lowerSearch))
                || (x.UserAgent != null && x.UserAgent.ToLower().Contains(lowerSearch))
                || (x.User != null && x.User.Email.ToLower().Contains(lowerSearch)));
        }
        
        var totalCount = await query.CountAsync();
        var items = await query
            .OrderByDescending(x => x.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();
        
        return (items, totalCount);
    }
}
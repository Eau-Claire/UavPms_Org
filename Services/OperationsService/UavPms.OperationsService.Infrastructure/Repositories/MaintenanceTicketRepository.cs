using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;

namespace UavPms.OperationsService.Infrastructure.Repositories;

public class MaintenanceTicketRepository : GenericRepository<MaintenanceTicket>, IMaintenanceTicketRepository
{
    private readonly GeographicAccessFilter? _access;

    public MaintenanceTicketRepository(ApplicationDbContext context, GeographicAccessFilter? access = null) : base(context)
    {
        _access = access;
    }

    public async Task<MaintenanceTicket?> GetByIdWithDetailsAsync(Guid id)
    {
        return await _context.MaintenanceTickets
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Tower)
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Media)
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Category)
            .Include(t => t.Manager)
            .Include(t => t.Technician)
            .Include(t => t.MaintenanceProofs)
            .FirstOrDefaultAsync(t => t.Id == id);
    }

    public async Task<MaintenanceTicket?> GetByCodeWithDetailsAsync(string ticketCode)
    {
        return await _context.MaintenanceTickets
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Tower)
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Media)
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Category)
            .Include(t => t.Manager)
            .Include(t => t.Technician)
            .Include(t => t.MaintenanceProofs)
            .FirstOrDefaultAsync(t => t.TicketCode == ticketCode);
    }

    public async Task<IReadOnlyList<MaintenanceTicket>> GetAllWithDetailsAsync()
    {
        return await _context.MaintenanceTickets
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Tower)
            .Include(t => t.Anomaly)
            .Include(t => t.Manager)
            .Include(t => t.Technician)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<MaintenanceTicket>> GetByTechnicianIdWithDetailsAsync(Guid technicianId)
    {
        return await _context.MaintenanceTickets
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Tower)
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Category)
            .Include(t => t.Manager)
            .Include(t => t.Technician)
            .Where(t => t.TechnicianId == technicianId)
            .ToListAsync();
    }

    public Task<(IReadOnlyList<MaintenanceTicket> Items, int TotalCount)> GetByTowerIdPagedAsync(
        Guid towerId, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken cancellationToken = default)
        => GetHistoryPagedAsync(t => t.Anomaly!.TowerId == towerId, from, to, page, pageSize, cancellationToken);

    public Task<(IReadOnlyList<MaintenanceTicket> Items, int TotalCount)> GetBySpanIdPagedAsync(
        Guid spanId, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken cancellationToken = default)
        => GetHistoryPagedAsync(t => t.Anomaly!.SpanId == spanId, from, to, page, pageSize, cancellationToken);

    public Task<IReadOnlyDictionary<TicketStatus, int>> CountByTowerGroupedByStatusAsync(Guid towerId, CancellationToken cancellationToken = default)
        => CountHistoryByStatusAsync(t => t.Anomaly!.TowerId == towerId, cancellationToken);

    public Task<IReadOnlyDictionary<TicketStatus, int>> CountBySpanGroupedByStatusAsync(Guid spanId, CancellationToken cancellationToken = default)
        => CountHistoryByStatusAsync(t => t.Anomaly!.SpanId == spanId, cancellationToken);

    // Phiếu thuộc cột/khoảng cột qua bất thường gốc; hai trang lịch sử chỉ khác điều kiện tài sản.
    private async Task<(IReadOnlyList<MaintenanceTicket> Items, int TotalCount)> GetHistoryPagedAsync(
        Expression<Func<MaintenanceTicket, bool>> ofAsset, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = HistoryTickets().Where(ofAsset);
        if (from.HasValue) query = query.Where(t => t.CreatedAt >= from.Value);
        if (to.HasValue) query = query.Where(t => t.CreatedAt <= to.Value);

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .Include(t => t.Anomaly!)
                .ThenInclude(a => a.Category)
            .Include(t => t.MaintenanceProofs)
            .OrderByDescending(t => t.CreatedAt).ThenBy(t => t.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
        return (items, total);
    }

    private async Task<IReadOnlyDictionary<TicketStatus, int>> CountHistoryByStatusAsync(
        Expression<Func<MaintenanceTicket, bool>> ofAsset, CancellationToken cancellationToken)
    {
        return await HistoryTickets()
            .Where(ofAsset)
            .GroupBy(t => t.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, cancellationToken);
    }

    private IQueryable<MaintenanceTicket> HistoryTickets()
    {
        var query = _context.MaintenanceTickets.AsNoTracking();
        return _access?.ApplyToTickets(query) ?? query;
    }
}

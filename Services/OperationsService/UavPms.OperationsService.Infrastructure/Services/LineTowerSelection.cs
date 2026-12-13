using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Projects;
using UavPms.OperationsService.Infrastructure.Persistence;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// BE-REQ-230 FR-004/FR-005: luật chọn cột dùng chung cho MF01 và nhiệm vụ. Cột phải đang hoạt động, cùng vùng,
/// nằm trên đúng 1 tuyến được phép và liền nhau theo SequenceOrder (cột ngừng hoạt động không làm đứt đoạn).
/// Tuyến của MF01/nhiệm vụ suy ra từ cột, không lưu riêng.
/// </summary>
internal static class LineTowerSelection
{
    /// <param name="allowedLineIds">Tuyến của dự án; null = nhiệm vụ cũ không thuộc dự án (chỉ cần cùng 1 tuyến).</param>
    /// <returns>Id cột theo thứ tự trên tuyến, để lưu Sequence.</returns>
    public static async Task<IReadOnlyList<Guid>> OrderContiguousAsync(
        ApplicationDbContext db,
        IReadOnlyCollection<Guid> towerIds,
        Guid? regionId,
        IReadOnlyCollection<Guid>? allowedLineIds,
        CancellationToken ct)
    {
        var activeTowers = db.Towers.AsNoTracking().Where(t => t.IsActive);
        if (regionId.HasValue)
            activeTowers = activeTowers.Where(t => t.RegionId == regionId.Value);

        var selected = await activeTowers
            .Where(t => towerIds.Contains(t.Id))
            .Select(t => new { t.Id, t.TransmissionLineId, t.SequenceOrder })
            .ToListAsync(ct);
        var outsideScope = selected.Count != towerIds.Distinct().Count()
            || selected.Any(t => t.TransmissionLineId == null)
            || (allowedLineIds != null && selected.Any(t => !allowedLineIds.Contains(t.TransmissionLineId!.Value)));
        if (outsideScope)
            throw new BusinessRuleException(ProjectRules.TowerOutsideProjectLineCode, "Toàn bộ cột phải là cột đang hoạt động trên tuyến của dự án.");

        // Cột trải nhiều tuyến cũng là không liền nhau: một MF01/nhiệm vụ chỉ nằm trên một tuyến.
        var lineIds = selected.Select(t => t.TransmissionLineId).Distinct().ToList();
        if (lineIds.Count != 1)
            throw new BusinessRuleException(ProjectRules.TowersNotContiguousCode, "Các cột được chọn phải liền nhau trên cùng một tuyến.");

        var lineOrders = await activeTowers
            .Where(t => t.TransmissionLineId == lineIds[0])
            .Select(t => t.SequenceOrder)
            .ToListAsync(ct);
        var orderById = selected.ToDictionary(t => t.Id, t => t.SequenceOrder);
        if (!ProjectRules.IsContiguousOnLine(towerIds.Select(id => orderById[id]).ToList(), lineOrders))
            throw new BusinessRuleException(ProjectRules.TowersNotContiguousCode, "Các cột được chọn phải liền nhau trên cùng một tuyến.");

        return towerIds.Distinct().OrderBy(id => orderById[id]).ToList();
    }
}

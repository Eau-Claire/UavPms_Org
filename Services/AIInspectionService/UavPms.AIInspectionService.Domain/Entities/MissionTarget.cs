using UavPms.AIInspectionService.Domain.Common;

namespace UavPms.AIInspectionService.Domain.Entities;

/// <summary>
/// Minimal read model of the shared MissionTargets table (owned by OperationsService): các cột mục tiêu của nhiệm vụ,
/// dùng để gắn lỗi trong video vào cột gần nhất theo GPS của frame.
/// </summary>
public class MissionTarget : BaseEntity
{
    public Guid MissionId { get; set; }
    public Guid TowerId { get; set; }
    public int Sequence { get; set; }
}

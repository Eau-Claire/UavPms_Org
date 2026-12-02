using UavPms.NotificationService.Domain.Common;

namespace UavPms.NotificationService.Domain.Entities;

/// <summary>
/// Read model tối thiểu của bảng PreMissionAssessments (OperationsService sở hữu): chỉ cần vùng để kiểm tra quyền vào
/// nhóm realtime của hồ sơ đánh giá.
/// </summary>
public class PreMissionAssessment : BaseEntity
{
    public Guid RegionId { get; set; }
}

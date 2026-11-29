using System;
using UavPms.NotificationService.Domain.Common;

namespace UavPms.NotificationService.Domain.Entities;

/// <summary>Vùng gán trực tiếp cho user (bảng chung do OperationsService sở hữu; ở đây chỉ đọc để chọn người nhận).</summary>
public class UserGeographicScope : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid RegionId { get; set; }
}

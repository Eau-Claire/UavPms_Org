using System;
using UavPms.OperationsService.Domain.Common;

namespace UavPms.OperationsService.Domain.Entities;

/// <summary>
/// Bảng nối nhiều-nhiều giữa khuyết tật (DetectedAnomaly) và ảnh/video đính kèm (InspectionMedia) (BE-REQ-203).
/// </summary>
public class AnomalyMedia : BaseEntity
{
    public Guid AnomalyId { get; set; }
    public Guid MediaId { get; set; }
    public int DisplayOrder { get; set; }

    public virtual DetectedAnomaly? Anomaly { get; set; }
    public virtual InspectionMedia? Media { get; set; }
}

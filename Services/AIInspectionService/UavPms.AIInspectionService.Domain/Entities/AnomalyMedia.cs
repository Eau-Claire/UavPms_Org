using System;
using UavPms.AIInspectionService.Domain.Common;

namespace UavPms.AIInspectionService.Domain.Entities;

public class AnomalyMedia : BaseEntity
{
    public Guid AnomalyId { get; set; }
    public Guid MediaId { get; set; }
    public int DisplayOrder { get; set; }

    public virtual DetectedAnomaly? Anomaly { get; set; }
    public virtual InspectionMedia? Media { get; set; }
}

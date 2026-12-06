using System;
using System.Collections.Generic;
using UavPms.AIInspectionService.Domain.Common;

namespace UavPms.AIInspectionService.Domain.Entities;

public class TransmissionLine : BaseEntity
{
    public Guid RegionId { get; set; }
    public string LineCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int VoltageKv { get; set; } = 110;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    public virtual Region? Region { get; set; }
    public virtual ICollection<Tower> Towers { get; set; } = new List<Tower>();
    public virtual ICollection<Span> Spans { get; set; } = new List<Span>();
}

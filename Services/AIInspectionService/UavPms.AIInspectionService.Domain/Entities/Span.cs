using System;
using NetTopologySuite.Geometries;
using UavPms.AIInspectionService.Domain.Common;

namespace UavPms.AIInspectionService.Domain.Entities;

public class Span : BaseEntity
{
    public Guid TransmissionLineId { get; set; }
    public Guid FromTowerId { get; set; }
    public Guid ToTowerId { get; set; }
    public string SpanCode { get; set; } = string.Empty;
    public int SequenceOrder { get; set; }
    public LineString? Geom { get; set; }
    public double LengthMeters { get; set; }
    public bool IsActive { get; set; } = true;

    public virtual TransmissionLine? TransmissionLine { get; set; }
    public virtual Tower? FromTower { get; set; }
    public virtual Tower? ToTower { get; set; }
}

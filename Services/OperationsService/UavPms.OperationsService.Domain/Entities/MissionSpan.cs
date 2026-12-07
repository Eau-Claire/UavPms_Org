using NetTopologySuite.Geometries;
using UavPms.OperationsService.Domain.Common;

namespace UavPms.OperationsService.Domain.Entities;

/// <summary>
/// Snapshot bất biến các Span kề cột mục tiêu của Mission tại thời điểm Dispatch (BE-REQ-202).
/// </summary>
public class MissionSpan : BaseEntity
{
    public const int SpanCodeSnapshotMaxLength = 100;

    public Guid MissionId { get; set; }
    public Guid SpanId { get; set; }
    public LineString? SnapshotGeom { get; set; }
    public string SpanCodeSnapshot { get; set; } = string.Empty;
    public int SequenceOrder { get; set; }

    public virtual Mission? Mission { get; set; }
    public virtual Span? Span { get; set; }
}

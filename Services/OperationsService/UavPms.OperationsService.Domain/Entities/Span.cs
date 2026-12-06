using System;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Domain.Common;

namespace UavPms.OperationsService.Domain.Entities;

/// <summary>
/// Khoảng cột giữa hai cột điện liền kề trên tuyến 110kV.
/// Khi ngắt kết nối luôn giữ lịch sử bằng IsActive = false, không xóa vật lý.
/// </summary>
public class Span : BaseEntity
{
    public const int SpanCodeMaxLength = 100;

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

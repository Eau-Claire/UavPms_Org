using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Domain.Common;

namespace UavPms.OperationsService.Domain.Entities;

/// <summary>
/// Cột điện: đơn vị hạ tầng thuộc một khu vực và gắn tuyến 110kV theo thứ tự tuyến tính (nullable tạm cho cột cũ theo Q1=C).
/// </summary>
public class Tower : BaseEntity
{
    public Guid RegionId { get; set; }
    public Guid? TransmissionLineId { get; set; }
    public string TowerCode { get; set; } = string.Empty;
    public string? TowerType { get; set; }
    public string? Address { get; set; }
    public Geometry? Geom { get; set; }
    public int SequenceOrder { get; set; } = 1;
    public bool IsActive { get; set; } = true;

    public virtual Region? Region { get; set; }
    public virtual TransmissionLine? TransmissionLine { get; set; }
    public virtual ICollection<Span> OutgoingSpans { get; set; } = new List<Span>();
    public virtual ICollection<Span> IncomingSpans { get; set; } = new List<Span>();
    public virtual ICollection<MissionTarget> MissionTargets { get; set; } = new List<MissionTarget>();
    public virtual ICollection<InspectionMedia> InspectionMedia { get; set; } = new List<InspectionMedia>();
    public virtual ICollection<DetectedAnomaly> DetectedAnomalies { get; set; } = new List<DetectedAnomaly>();
    public virtual ICollection<IncidentReport> IncidentReports { get; set; } = new List<IncidentReport>();
}

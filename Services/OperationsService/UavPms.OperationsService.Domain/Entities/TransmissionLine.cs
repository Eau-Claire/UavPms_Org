using System;
using System.Collections.Generic;
using UavPms.OperationsService.Domain.Common;

namespace UavPms.OperationsService.Domain.Entities;

/// <summary>
/// Tuyến dây 110kV tuyến tính thuộc trực tiếp một khu vực (Region → TransmissionLine → Tower &amp; Span).
/// </summary>
public class TransmissionLine : BaseEntity
{
    public const int LineCodeMaxLength = 50;
    public const int NameMaxLength = 150;
    public const int DescriptionMaxLength = 500;
    public const int SupportedVoltageKv = 110;

    public Guid RegionId { get; set; }
    public string LineCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int VoltageKv { get; set; } = SupportedVoltageKv;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    public virtual Region? Region { get; set; }
    public virtual ICollection<Tower> Towers { get; set; } = new List<Tower>();
    public virtual ICollection<Span> Spans { get; set; } = new List<Span>();
}

using NetTopologySuite.Geometries;
using UavPms.OperationsService.Domain.Common;

namespace UavPms.OperationsService.Domain.Entities;

public class Region : BaseEntity
{
    public const int CodeMaxLength = 50;
    public const int NameMaxLength = 150;
    public const int DescriptionMaxLength = 500;

    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Guid? ParentId { get; set; }
    public bool IsActive { get; set; } = true;
    public Geometry? Geom { get; set; }

    public virtual Region? Parent { get; set; }
    public virtual ICollection<Region> Children { get; set; } = new List<Region>();
    public virtual ICollection<TransmissionLine> TransmissionLines { get; set; } = new List<TransmissionLine>();
    public virtual ICollection<Tower> Towers { get; set; } = new List<Tower>();
}

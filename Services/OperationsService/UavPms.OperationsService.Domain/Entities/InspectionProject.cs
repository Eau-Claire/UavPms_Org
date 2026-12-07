using UavPms.OperationsService.Domain.Common;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.Domain.Entities;

/// <summary>
/// Tầng Dự án kiểm tra (cha của MF01 PreMissionAssessment → Mission) trong phạm vi 1 Region.
/// </summary>
public class InspectionProject : BaseEntity
{
    public const int ProjectCodeMaxLength = 50;
    public const int NameMaxLength = 200;
    public const int EarlyCloseReasonMaxLength = 500;

    public string ProjectCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Guid RegionId { get; set; }
    public Guid ManagerId { get; set; }
    public InspectionProjectStatus Status { get; set; } = InspectionProjectStatus.Draft;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string? EarlyCloseReason { get; set; }
    public DateTime? ClosedAt { get; set; }
    public Guid? ClosedById { get; set; }
    public uint Version { get; set; } = 1;

    public virtual Region? Region { get; set; }
    public virtual User? Manager { get; set; }
    public virtual User? ClosedBy { get; set; }
    public virtual ICollection<InspectionProjectTower> Towers { get; set; } = new List<InspectionProjectTower>();
    public virtual ICollection<PreMissionAssessment> Assessments { get; set; } = new List<PreMissionAssessment>();
    public virtual ICollection<Mission> Missions { get; set; } = new List<Mission>();
}

/// <summary>
/// Cột thuộc phạm vi của Dự án; theo dõi trạng thái đã xác nhận kiểm tra (Q1 = A).
/// </summary>
public class InspectionProjectTower : BaseEntity
{
    public Guid ProjectId { get; set; }
    public Guid TowerId { get; set; }
    public bool IsInspected { get; set; }
    public DateTime? LastConfirmedAt { get; set; }

    public virtual InspectionProject? Project { get; set; }
    public virtual Tower? Tower { get; set; }
}

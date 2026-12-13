using UavPms.OperationsService.Domain.Common;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.Domain.Entities;

/// <summary>
/// Tầng Dự án kiểm tra (cha của MF01 PreMissionAssessment → Mission) trên 1..n tuyến của 1 Region (BE-REQ-230).
/// Phạm vi cột = các cột đang hoạt động của các tuyến, đọc động, không lưu bảng phạm vi cột riêng.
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
    /// <summary>Tuyến của dự án (cùng vùng). Rỗng chỉ còn ở dự án cũ trước BE-REQ-226.</summary>
    public virtual ICollection<InspectionProjectLine> Lines { get; set; } = new List<InspectionProjectLine>();
    public virtual ICollection<PreMissionAssessment> Assessments { get; set; } = new List<PreMissionAssessment>();
    public virtual ICollection<Mission> Missions { get; set; } = new List<Mission>();
}


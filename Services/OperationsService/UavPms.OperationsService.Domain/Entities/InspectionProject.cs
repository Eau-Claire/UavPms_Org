using UavPms.OperationsService.Domain.Common;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.Domain.Entities;

/// <summary>
/// Tầng Dự án kiểm tra (cha của MF01 PreMissionAssessment → Mission) trên đúng 1 tuyến của 1 Region (BE-REQ-226).
/// Phạm vi cột = các cột đang hoạt động của tuyến, đọc động, không lưu bảng phạm vi riêng.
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
    /// <summary>Bắt buộc với dự án mới; null chỉ còn ở dự án legacy trải nhiều tuyến trước BE-REQ-226.</summary>
    public Guid? TransmissionLineId { get; set; }
    public Guid ManagerId { get; set; }
    public InspectionProjectStatus Status { get; set; } = InspectionProjectStatus.Draft;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string? EarlyCloseReason { get; set; }
    public DateTime? ClosedAt { get; set; }
    public Guid? ClosedById { get; set; }
    public uint Version { get; set; } = 1;

    public virtual Region? Region { get; set; }
    public virtual TransmissionLine? TransmissionLine { get; set; }
    public virtual User? Manager { get; set; }
    public virtual User? ClosedBy { get; set; }
    public virtual ICollection<PreMissionAssessment> Assessments { get; set; } = new List<PreMissionAssessment>();
    public virtual ICollection<Mission> Missions { get; set; } = new List<Mission>();
}


using System;
using UavPms.AIInspectionService.Domain.Common;

namespace UavPms.AIInspectionService.Domain.Entities;

/// <summary>
/// Minimal read model of the shared MissionAssignments table (owned by OperationsService).
/// Used to resolve the inspector/pilot of a mission.
/// </summary>
public class MissionAssignment : BaseEntity
{
    public const string ActiveStatus = "Active";
    public const string InspectorRole = "INSPECTOR";
    public const string AnalystRole = "ANALYST";
    public const string TechnicianRole = "TECHNICIAN";

    public Guid MissionId { get; set; }
    public Guid UserId { get; set; }

    /// <summary>INSPECTOR/ANALYST/TECHNICIAN</summary>
    public string AssignmentRole { get; set; } = string.Empty;

    /// <summary>Active/Unavailable/Revoked</summary>
    public string Status { get; set; } = ActiveStatus;

    /// <summary>Thời điểm phân công; thứ tự bất biến để chọn Technician nhận phiếu bảo trì (FR-013).</summary>
    public DateTime AssignedAt { get; set; }

    public virtual Mission? Mission { get; set; }
    public virtual User? User { get; set; }
}

using System;
using System.Collections.Generic;
using UavPms.OperationsService.Domain.Common;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.Domain.Entities;

public class MaintenanceTicket : BaseEntity
{
    public string TicketCode { get; set; } = string.Empty;
    public Guid AnomalyId { get; set; }
    public Guid? MissionId { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid ManagerId { get; set; }
    // NULL while no technician is assigned yet (tickets auto-created on anomaly approval).
    public Guid? TechnicianId { get; set; }
    public TicketStatus Status { get; set; } = TicketStatus.Open;
    public TicketPriority Priority { get; set; } = TicketPriority.Medium;
    public string Description { get; set; } = string.Empty;
    public string? RootCause { get; set; }
    public string? CorrectiveAction { get; set; }
    public string? ExecutionMethod { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime? AssignedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? ActualCompletedAt { get; set; }
    public string? VerificationNotes { get; set; }
    public DateTime? ResolvedAt { get; set; }
    /// <summary>NULL = chưa nhắc sắp đến hạn; đặt lại khi đổi hạn (spec §5.6)</summary>
    public DateTime? DueReminderNotifiedAt { get; set; }
    /// <summary>NULL = chưa báo quá hạn; đặt lại khi đổi hạn (spec §5.6)</summary>
    public DateTime? OverdueNotifiedAt { get; set; }

    public virtual DetectedAnomaly? Anomaly { get; set; }
    public virtual Mission? Mission { get; set; }
    public virtual InspectionProject? Project { get; set; }
    public virtual User? Manager { get; set; }
    public virtual User? Technician { get; set; }

    public virtual ICollection<MaintenanceProof> MaintenanceProofs { get; set; } = new List<MaintenanceProof>();
    public virtual ICollection<MaterialLog> MaterialLogs { get; set; } = new List<MaterialLog>();
    public virtual ICollection<MaintenanceTicketRework> Reworks { get; set; } = new List<MaintenanceTicketRework>();
    
    #region Rich Domain Methods
    public void AssignToTechnician(Guid technicianId)
    {
        if (Status is not (TicketStatus.Open or TicketStatus.Assigned))
        {
            throw new InvalidOperationException($"Cannot assign technician on ticket in status '{Status}'. Must be Open or Assigned.");
        }
        TechnicianId = technicianId;
        AssignedAt = DateTime.UtcNow;
        Status = TicketStatus.Assigned;
    }
    public void StartProgress()
    {
        if (Status is not (TicketStatus.Open or TicketStatus.Assigned))
        {
            throw new InvalidOperationException($"Cannot start progress on ticket in status '{Status}'. Must be Open or Assigned.");
        }
        if (TechnicianId == null)
        {
            throw new InvalidOperationException("Cannot start progress on a ticket that has no technician assigned.");
        }
        Status = TicketStatus.InProgress;
        // Chỉ ghi mốc ActualStartedAt (StartedAt) lần đầu chuyển InProgress; giữ nguyên khi rework.
        StartedAt ??= DateTime.UtcNow;
    }
    public void SubmitForVerification()
    {
        if (Status != TicketStatus.InProgress)
        {
            throw new InvalidOperationException($"Cannot submit ticket for verification from status '{Status}'. Must be InProgress.");
        }
        Status = TicketStatus.PendingVerification;
    }
    public void Resolve()
    {
        Status = TicketStatus.Closed;
        ResolvedAt = DateTime.UtcNow;
    }
    public void Close()
    {
        Status = TicketStatus.Closed;
    }
    #endregion
}

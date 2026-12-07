using System;
using System.Collections.Generic;

namespace UavPms.OperationsService.Application.Features.Maintenance.DTOs;

public class CreateMaintenanceTicketRequest
{
    public Guid AnomalyId { get; set; }
    /// <summary>Optional: null tạo phiếu Open để Manager giao sau; truyền ID sẽ kiểm tra vùng và tạo Assigned.</summary>
    public Guid? TechnicianId { get; set; }
    public string Priority { get; set; } = "High";
    public string Description { get; set; } = string.Empty;
    public DateTime? DueDate { get; set; }
}

public class UpdateTicketStatusRequest
{
    public string Status { get; set; } = string.Empty;

    /// <summary>Lý do tương thích ngược cho Rework / Cancelled.</summary>
    public string? Reason { get; set; }

    /// <summary>Bắt buộc khi trả phiếu PendingVerification về InProgress để làm lại (BE-REQ-204).</summary>
    public string? ReworkReason { get; set; }

    /// <summary>Bắt buộc khi hủy phiếu Open / Assigned (BE-REQ-204).</summary>
    public string? CancelReason { get; set; }

    /// <summary>Nguyên nhân gốc rễ (10–2000 ký tự) khi gửi nghiệm thu PendingVerification.</summary>
    public string? RootCause { get; set; }

    /// <summary>Biện pháp khắc phục (10–2000 ký tự) khi gửi nghiệm thu PendingVerification.</summary>
    public string? CorrectiveAction { get; set; }

    /// <summary>Phương thức thi công (PowerCut | Hotline) khi gửi nghiệm thu PendingVerification.</summary>
    public string? ExecutionMethod { get; set; }

    /// <summary>Thời điểm hoàn thành thực tế UTC (>= ActualStartedAt và <= hiện tại) khi gửi nghiệm thu.</summary>
    public DateTime? ActualCompletedAt { get; set; }

    /// <summary>Ghi chú nghiệm thu bắt buộc khi đóng phiếu (Closed).</summary>
    public string? VerificationNotes { get; set; }
}

public class CloseMaintenanceTicketRequest
{
    public string? VerificationNotes { get; set; }
}

public class LogMaterialRequest
{
    public string ComponentName { get; set; } = string.Empty;
    public string? ComponentCode { get; set; }
    public int QuantityUsed { get; set; }
    public string Unit { get; set; } = string.Empty;
    public string? FieldObservations { get; set; }
}

public class MaintenanceTicketDto
{
    public Guid Id { get; set; }
    public string TicketCode { get; set; } = string.Empty;
    public Guid AnomalyId { get; set; }
    public Guid? MissionId { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? TowerId { get; set; }
    public Guid? SpanId { get; set; }
    public Guid ManagerId { get; set; }
    public Guid? TechnicianId { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Priority { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? RootCause { get; set; }
    public string? CorrectiveAction { get; set; }
    public string? ExecutionMethod { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime? AssignedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? ActualStartedAt => StartedAt;
    public DateTime? ActualCompletedAt { get; set; }
    public string? VerificationNotes { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime CreatedAt { get; set; }

    public object? Tower { get; set; }
    public object? Span { get; set; }
    public object? Anomaly { get; set; }
    public object? Manager { get; set; }
    public object? Technician { get; set; }
    public List<MaintenanceProofDto> MaintenanceProofs { get; set; } = new();
    public List<MaterialLogDto> MaterialLogs { get; set; } = new();
    public List<MaintenanceTicketReworkDto> Reworks { get; set; } = new();
}

public class MaintenanceTicketReworkDto
{
    public Guid Id { get; set; }
    public Guid TicketId { get; set; }
    public int ReworkNumber { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid RequestedById { get; set; }
    public string? RequestedByName { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateTime? ResubmittedAt { get; set; }
}

public class MaintenanceProofDto
{
    public Guid Id { get; set; }
    public Guid TicketId { get; set; }
    public Guid UploadedBy { get; set; }
    public string ProofType { get; set; } = "After";
    public string FileUrl { get; set; } = string.Empty;
    public string AfterRepairImageUrl { get; set; } = string.Empty;
    public string TechnicianNotes { get; set; } = string.Empty;
    public DateTime UploadedAt { get; set; }
}

public class MaterialLogDto
{
    public Guid Id { get; set; }
    public Guid TicketId { get; set; }
    public Guid LoggedBy { get; set; }
    public string ComponentName { get; set; } = string.Empty;
    public string ComponentCode { get; set; } = string.Empty;
    public int QuantityUsed { get; set; }
    public string Unit { get; set; } = string.Empty;
    public string FieldObservations { get; set; } = string.Empty;
    public DateTime LoggedAt { get; set; }
}

public class PagedTicketsDto
{
    public IReadOnlyList<MaintenanceTicketDto> Items { get; set; } = Array.Empty<MaintenanceTicketDto>();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageIndex { get; set; }
    public int PageSize { get; set; }
}

public class AssignTechnicianRequest
{
    public Guid TechnicianId { get; set; }
    public DateTime? DueDate { get; set; }
}

public class ExtendTicketDueDateRequest
{
    public DateTime DueDate { get; set; }
}

public class TechnicianSummaryDto
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public int ActiveTicketCount { get; set; }
}

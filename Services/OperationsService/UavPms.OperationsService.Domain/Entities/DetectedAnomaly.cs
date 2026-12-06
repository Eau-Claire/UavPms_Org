using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Domain.Common;

namespace UavPms.OperationsService.Domain.Entities;

public class DetectedAnomaly : BaseEntity
{
    public const string ManualSource = "Manual";
    public const string StatusPending = "Pending";
    public const string StatusInReview = "InReview";
    public const string StatusConfirmed = "Confirmed";
    public const string StatusRejected = "Rejected";
    public const string StatusResolved = "Resolved";
    public const string AssetTypeTower = "Tower";
    public const string AssetTypeSpan = "Span";
    public const string SeverityNormal = "Normal";
    public const string SeverityEmergency = "Emergency";

    /// <summary>Loại lỗi có SeverityWeight từ mức này trở lên được coi là khẩn (cùng luật với IsEmergencySeverity).</summary>
    public const int EmergencySeverityWeight = 4;

    /// <summary>NULL khi báo lỗi hiện trường đính kèm nhiều media qua bảng nối AnomalyMedia.</summary>
    public Guid? MediaId { get; set; }

    /// <summary>Lần chạy AI sinh ra bất thường; NULL = tạo tay</summary>
    public Guid? AnalysisRunId { get; set; }

    /// <summary>Bản edge được kết quả cloud xác nhận/thay thế sẽ trỏ sang bản cloud</summary>
    public Guid? SupersededById { get; set; }

    /// <summary>Loại tài sản lỗi: Tower | Span (bắt buộc đúng 1 trước khi Confirmed hoặc lưu thủ công)</summary>
    public string? TargetAssetType { get; set; }

    /// <summary>Bắt buộc đúng 1 trong TowerId hoặc SpanId trước khi xác nhận (Confirmed)</summary>
    public Guid? TowerId { get; set; }
    public Guid? SpanId { get; set; }
    public Guid? SourceTicketId { get; set; }
    public Guid? ReportedById { get; set; }
    public string? Severity { get; set; }
    public string? Description { get; set; }
    public int CategoryId { get; set; }
    public Guid? AnalystId { get; set; }
    public string BoundingBox { get; set; } = string.Empty; // jsonb
    public string? AiDetectionId { get; set; }
    public int? FrameIndex { get; set; }
    public double? FrameTimeSeconds { get; set; }
    public Point? Location { get; set; }
    public string? ImageUrl { get; set; }
    public string? CropUrl { get; set; }
    public double ConfidenceScore { get; set; }
    public string ValidationStatus { get; set; } = string.Empty;
    public string AnalystNotes { get; set; } = string.Empty;
    public string? AnalystFeedback { get; set; } = "{}";
    public DateTime? ValidatedAt { get; set; }
    /// <summary>NULL = chưa nhắc duyệt defect khẩn quá hạn (spec §5.6)</summary>
    public DateTime? EmergencyReviewNotifiedAt { get; set; }

    public virtual InspectionMedia? Media { get; set; }
    public virtual AIAnalysisRun? AnalysisRun { get; set; }
    public virtual DetectedAnomaly? SupersededBy { get; set; }
    public virtual Tower? Tower { get; set; }
    public virtual Span? Span { get; set; }
    public virtual MaintenanceTicket? SourceTicket { get; set; }
    public virtual User? ReportedBy { get; set; }
    public virtual DefectCategory? Category { get; set; }
    public virtual User? Analyst { get; set; }
    public virtual ICollection<AnomalyMedia> AnomalyMedia { get; set; } = new List<AnomalyMedia>();
    public virtual ICollection<EmergencyAlert> EmergencyAlerts { get; set; } = new List<EmergencyAlert>();
    public virtual ICollection<MaintenanceTicket> MaintenanceTickets { get; set; } = new List<MaintenanceTicket>();

    #region Rich Domain Methods
    public bool IsAwaitingReview =>
        ValidationStatus is StatusInReview or StatusPending || string.IsNullOrWhiteSpace(ValidationStatus);

    public void Confirm(Guid analystId, string? notes, string? feedbackJson = null)
    {
        if (TowerId.HasValue && SpanId.HasValue)
            throw new InvalidOperationException("Anomaly cannot be linked to both a tower and a span.");
        if (!TowerId.HasValue && !SpanId.HasValue)
            throw new InvalidOperationException("Anomaly must be linked to a tower or span before it can be confirmed.");

        TargetAssetType = TowerId.HasValue ? AssetTypeTower : AssetTypeSpan;
        AnalystId = analystId;
        AnalystNotes = notes ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(feedbackJson))
        {
            AnalystFeedback = feedbackJson;
        }
        else if (string.IsNullOrWhiteSpace(AnalystFeedback))
        {
            AnalystFeedback = "{}";
        }
        ValidationStatus = StatusConfirmed;
        ValidatedAt = DateTime.UtcNow;
    }

    public void Reject(Guid analystId, string? notes, string? feedbackJson = null)
    {
        AnalystId = analystId;
        AnalystNotes = notes ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(feedbackJson))
        {
            AnalystFeedback = feedbackJson;
        }
        else if (string.IsNullOrWhiteSpace(AnalystFeedback))
        {
            AnalystFeedback = "{}";
        }
        ValidationStatus = StatusRejected;
        ValidatedAt = DateTime.UtcNow;
    }

    public void Validate(Guid analystId, string notes, bool isConfirmed)
    {
        if (isConfirmed)
            Confirm(analystId, notes);
        else
            Reject(analystId, notes);
    }

    public bool IsEmergencySeverity(string? overrideSeverity = null)
    {
        if (string.Equals(overrideSeverity, "Critical", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(overrideSeverity, "Critical Risk", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(overrideSeverity, "Emergency", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(overrideSeverity, "Urgent", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Severity, SeverityEmergency, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Category != null && (Category.IsEmergencyClass || Category.SeverityWeight >= EmergencySeverityWeight);
    }

    public static bool TryParseReviewDecision(string? decisionOrStatus, out bool isApproved)
    {
        isApproved = false;
        if (string.IsNullOrWhiteSpace(decisionOrStatus))
            return false;

        var normalized = decisionOrStatus.Trim();
        if (string.Equals(normalized, "Confirmed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "Confirm", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "Approved", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "Approve", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "Accepted", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "Accept", StringComparison.OrdinalIgnoreCase))
        {
            isApproved = true;
            return true;
        }

        if (string.Equals(normalized, "Rejected", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "Reject", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "Denied", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "Dismissed", StringComparison.OrdinalIgnoreCase))
        {
            isApproved = false;
            return true;
        }

        return false;
    }
    #endregion
}

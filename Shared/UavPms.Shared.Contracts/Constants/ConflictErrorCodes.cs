using System;
using System.Collections.Generic;

namespace UavPms.Shared.Contracts.Constants;

/// <summary>
/// Shared business error codes that must be mapped to HTTP 409 Conflict across all services.
/// </summary>
public static class ConflictErrorCodes
{
    /// <summary>Xóa cột / vùng / Drone khi còn nhiệm vụ chưa kết thúc dùng tới nó.</summary>
    public const string ResourceInActiveMission = "RESOURCE_IN_ACTIVE_MISSION";

    /// <summary>Defect đã có phiếu bảo trì đang mở (chưa đóng / hủy) thì không tạo thêm phiếu thứ hai.</summary>
    public const string TicketAlreadyOpen = "TICKET_ALREADY_OPEN";

    /// <summary>Hồ sơ tiền nhiệm vụ đã có nhiệm vụ nháp: mở nháp để sửa và gửi xác nhận, không tạo nhiệm vụ thứ hai.</summary>
    public const string AssessmentDraftExists = "ASSESSMENT_DRAFT_EXISTS";

    /// <summary>Mã tuyến 110kV đã tồn tại trên bản ghi chưa xóa mềm.</summary>
    public const string DuplicateLineCode = "DUPLICATE_LINE_CODE";

    /// <summary>Mã cột đã tồn tại trong cùng tuyến truyền tải.</summary>
    public const string DuplicateTowerCode = "DUPLICATE_TOWER_CODE";

    /// <summary>Tuyến vẫn còn cột điện chưa xóa nên không thể xóa hoặc đổi vùng.</summary>
    public const string LineHasTowers = "LINE_HAS_TOWERS";

    private static readonly HashSet<string> Codes = new(StringComparer.Ordinal)
    {
        "INVALID_MISSION_STATE",
        "RESOURCE_BOOKING_CONFLICT",
        "MISSION_CONCURRENCY_CONFLICT",
        "CONCURRENCY_CONFLICT",
        "ASSESSMENT_CONCURRENCY_CONFLICT",
        "ASSESSMENT_EXPIRED_OR_NOT_READY",
        "ASSESSMENT_WEATHER_REEVALUATION_REQUIRED",
        "IDEMPOTENCY_CONFLICT",
        "IDEMPOTENCY_KEY_REUSED",
        "DUPLICATE_MEDIA",
        "DUPLICATE_REQUEST",
        "ALERT_ALREADY_ACTIVE",
        "ALERT_ALREADY_RESOLVED",
        "EMAIL_ALREADY_EXISTS",
        "DUPLICATE_ASSIGNMENT",
        "ASSIGNEE_ALREADY_ASSIGNED",
        "DUPLICATE_CHECK_IN",
        "DUPLICATE_RESOURCE",
        "DRONE_IN_USE",
        "DRONE_NOT_READY",
        "DRONE_REGION_MISMATCH",
        "FC_ALREADY_PAIRED",
        "REQUIRED_ACCEPTANCE_PENDING",
        ResourceInActiveMission,
        TicketAlreadyOpen,
        AssessmentDraftExists,
        DuplicateLineCode,
        DuplicateTowerCode,
        LineHasTowers
    };

    public static bool IsConflict(string? code)
        => !string.IsNullOrWhiteSpace(code) && Codes.Contains(code);
}


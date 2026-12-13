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
    public const string LineHasProjects = "LINE_HAS_PROJECTS";

    /// <summary>Vùng vẫn còn tuyến/cột/UAV/dự án hoặc vùng con đang hoạt động nên không thể ngừng hoạt động (BE-REQ-208 B3).</summary>
    public const string RegionHasActiveAssets = "REGION_HAS_ACTIVE_ASSETS";

    /// <summary>Mã dự án đã tồn tại trên bản ghi chưa xóa mềm.</summary>
    public const string DuplicateProjectCode = "DUPLICATE_PROJECT_CODE";

    /// <summary>Dự án chưa ở trạng thái Active nên không thể tạo MF01 hoặc Mission.</summary>
    public const string ProjectNotActive = "PROJECT_NOT_ACTIVE";

    /// <summary>Không thể đóng/hủy dự án khi còn nhiệm vụ đã điều phối chưa kết thúc.</summary>
    public const string ProjectHasActiveMissions = "PROJECT_HAS_ACTIVE_MISSIONS";

    /// <summary>Thu hẹp khung ngày dự án làm MF01 hoặc nhiệm vụ hiệu lực vượt khung.</summary>
    public const string ProjectDateRangeConflict = "PROJECT_DATE_RANGE_CONFLICT";

    /// <summary>Không thể đổi vùng dự án khi đã kích hoạt hoặc đã có cột/MF01/nhiệm vụ.</summary>
    public const string ProjectRegionLocked = "PROJECT_REGION_LOCKED";

    /// <summary>Trạng thái dự án không hợp lệ cho thao tác hiện tại.</summary>
    public const string InvalidProjectState = "INVALID_PROJECT_STATE";

    /// <summary>Dự án chưa gắn tuyến nào nên chưa thể tạo MF01/nhiệm vụ (BE-REQ-226/230).</summary>
    public const string ProjectLineRequired = "PROJECT_LINE_REQUIRED";

    /// <summary>Dự án đã kích hoạt chỉ được thêm tuyến, không được bỏ tuyến đang có (BE-REQ-230 FR-002).</summary>
    public const string ProjectLineLocked = "PROJECT_LINE_LOCKED";

    /// <summary>Cột đang bị nhiệm vụ đã điều phối khác trong cùng dự án giữ.</summary>
    public const string TowerLockedInProject = "TOWER_LOCKED_IN_PROJECT";

    /// <summary>Không thể bỏ cột đã có kết quả kiểm tra hoặc media/anomaly trong dự án.</summary>
    public const string TowerHasInspectionResult = "TOWER_HAS_INSPECTION_RESULT";

    /// <summary>Không thể bỏ cột đang nằm trong MF01 hoặc nhiệm vụ hiệu lực của dự án.</summary>
    public const string TowerInActiveAssessmentOrMission = "TOWER_IN_ACTIVE_ASSESSMENT_OR_MISSION";

    /// <summary>Nhiệm vụ đã điều phối không được phép sửa danh sách cột mục tiêu (BE-REQ-005 FR-006).</summary>
    public const string MissionLockedAfterDispatch = "MISSION_LOCKED_AFTER_DISPATCH";

    /// <summary>Media còn anomaly chưa bị từ chối nên không thể đánh dấu Clean (BE-REQ-205 Q3).</summary>
    public const string MediaHasUnrejectedAnomalies = "MEDIA_HAS_UNREJECTED_ANOMALIES";

    /// <summary>Media đã khóa cứng Clean nên không thể thêm lỗi Manual (BE-REQ-205 Q3).</summary>
    public const string MediaLockedClean = "MEDIA_LOCKED_CLEAN";

    /// <summary>Hoàn tất Mission yêu cầu >= 1 media hoàn tất AI hoặc đã được Analyst thẩm định (BE-REQ-205 FR-008).</summary>
    public const string MissionCompleteRequiresMediaOrReview = "MISSION_COMPLETE_REQUIRES_MEDIA_OR_REVIEW";

    public const string MissionWindowOutsideAssessment = "MISSION_WINDOW_OUTSIDE_ASSESSMENT";

    public const string InvalidTargetStatus = "INVALID_TARGET_STATUS";

    /// <summary>Nhiệm vụ đã hủy nên chặn thao tác thẩm định / cắt frame / hoàn tất.</summary>
    public const string MissionCancelled = "MISSION_CANCELLED";

    /// <summary>Nhiệm vụ đã hoàn thành nên chặn tải lên ảnh/video gốc mới (BE-REQ-218 FR-001).</summary>
    public const string MissionOriginalMediaClosed = "MISSION_ORIGINAL_MEDIA_CLOSED";

    public const string ReportReadOnly = "REPORT_READ_ONLY";
    public const string ReportPdfNotGenerated = "REPORT_PDF_NOT_GENERATED";
    public const string ReportSourceUnavailable = "REPORT_SOURCE_UNAVAILABLE";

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
        LineHasTowers,
        LineHasProjects,
        RegionHasActiveAssets,
        DuplicateProjectCode,
        ProjectNotActive,
        ProjectHasActiveMissions,
        ProjectDateRangeConflict,
        ProjectRegionLocked,
        InvalidProjectState,
        ProjectLineRequired,
        ProjectLineLocked,
        TowerLockedInProject,
        TowerHasInspectionResult,
        TowerInActiveAssessmentOrMission,
        MissionLockedAfterDispatch,
        MediaHasUnrejectedAnomalies,
        MediaLockedClean,
        MissionCompleteRequiresMediaOrReview,
        MissionOriginalMediaClosed,
        MissionWindowOutsideAssessment,
        InvalidTargetStatus,
        MissionCancelled,
        ReportReadOnly,
        ReportPdfNotGenerated,
        ReportSourceUnavailable
    };

    public static bool IsConflict(string? code)
        => !string.IsNullOrWhiteSpace(code) && Codes.Contains(code);
}


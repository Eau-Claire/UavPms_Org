using System;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.Shared.Contracts.Media;

/// <summary>
/// Trạng thái tách đôi AI vs Analyst của InspectionMedia (BE-REQ-205) và hàm đồng bộ
/// ValidationStatus legacy duy nhất (Q2).
/// </summary>
public static class InspectionMediaStates
{
    public const string AiQueued = "Queued";
    public const string AiProcessing = "Processing";
    public const string AiCompleted = "Completed";
    public const string AiFailed = "Failed";
    public const string AiSkipped = "Skipped";

    public const string ReviewPending = "Pending";
    public const string ReviewClean = "Clean";
    public const string ReviewHasAnomalies = "HasAnomalies";

    public static readonly string[] ValidAiProcessingStatuses =
    [
        AiQueued, AiProcessing, AiCompleted, AiFailed, AiSkipped
    ];

    public static readonly string[] ValidReviewStatuses =
    [
        ReviewPending, ReviewClean, ReviewHasAnomalies
    ];

    /// <summary>
    /// Hàm duy nhất đồng bộ giá trị cột ValidationStatus legacy từ cặp (AiProcessingStatus, ReviewStatus).
    /// </summary>
    public static string SyncLegacyValidationStatus(string aiProcessingStatus, string reviewStatus)
    {
        if (string.Equals(reviewStatus, ReviewClean, StringComparison.OrdinalIgnoreCase))
            return ReviewClean;

        if (string.Equals(reviewStatus, ReviewHasAnomalies, StringComparison.OrdinalIgnoreCase))
            return ReviewHasAnomalies;

        return aiProcessingStatus switch
        {
            AiQueued => "PendingReview",
            AiProcessing => "Processing",
            AiCompleted => "Completed",
            AiFailed => "Failed",
            AiSkipped => "Skipped",
            _ => "PendingReview"
        };
    }

    /// <summary>
    /// Quyết định 7b: Analyst chỉ được Mark Clean / cắt frame / tạo lỗi Manual khi Mission ở InProgress | Suspended | Completed; chặn Cancelled.
    /// Trả mã lỗi conflict/state nếu không hợp lệ, null nếu hợp lệ.
    /// </summary>
    public static (string ErrorCode, string Message)? ValidateMissionStatusForAnalyst(string? missionStatus)
    {
        if (string.Equals(missionStatus, "InProgress", StringComparison.OrdinalIgnoreCase)
            || string.Equals(missionStatus, "Suspended", StringComparison.OrdinalIgnoreCase)
            || string.Equals(missionStatus, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.Equals(missionStatus, "Cancelled", StringComparison.OrdinalIgnoreCase))
            return (ConflictErrorCodes.MissionCancelled, "Không thể thao tác khi nhiệm vụ đã bị hủy.");

        return ("INVALID_MISSION_STATE",
            $"Nhiệm vụ đang ở trạng thái '{missionStatus ?? "Unknown"}', chỉ cho phép thao tác khi InProgress, Suspended hoặc Completed.");
    }

    /// <summary>
    /// Q4: Kiểm tra media cha của captured-frame phải là Video cùng Mission và timestampSeconds >= 0.
    /// Trả (ErrorCode, Message) nếu sai, null nếu hợp lệ.
    /// </summary>
    public static (string ErrorCode, string Message)? ValidateCapturedFrameParent(
        string? parentMediaType,
        string? parentSource,
        double timestampSeconds,
        double? durationSeconds)
    {
        if (!string.Equals(parentMediaType, "Video", StringComparison.OrdinalIgnoreCase)
            || string.Equals(parentSource, "ManualFrame", StringComparison.OrdinalIgnoreCase))
        {
            return ("PARENT_MEDIA_NOT_VIDEO", "Media cha để cắt frame bắt buộc phải là Video gốc.");
        }

        if (double.IsNaN(timestampSeconds)
            || double.IsInfinity(timestampSeconds)
            || timestampSeconds < 0
            || (durationSeconds.HasValue && timestampSeconds > durationSeconds.Value))
        {
            return ("INVALID_TIMESTAMP", "TimestampSeconds không hợp lệ hoặc vượt quá thời lượng video.");
        }

        return null;
    }
}

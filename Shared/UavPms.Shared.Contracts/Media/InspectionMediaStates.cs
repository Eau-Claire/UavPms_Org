using System;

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
        => throw new NotImplementedException();

    /// <summary>
    /// Quyết định 7b: Analyst chỉ được Mark Clean / cắt frame / tạo lỗi Manual khi Mission ở InProgress | Suspended | Completed; chặn Cancelled.
    /// Trả mã lỗi conflict/state nếu không hợp lệ, null nếu hợp lệ.
    /// </summary>
    public static (string ErrorCode, string Message)? ValidateMissionStatusForAnalyst(string? missionStatus)
        => throw new NotImplementedException();

    /// <summary>
    /// Q4: Kiểm tra media cha của captured-frame phải là Video cùng Mission và timestampSeconds >= 0.
    /// Trả (ErrorCode, Message) nếu sai, null nếu hợp lệ.
    /// </summary>
    public static (string ErrorCode, string Message)? ValidateCapturedFrameParent(
        string? parentMediaType,
        string? parentSource,
        double timestampSeconds,
        double? durationSeconds)
        => throw new NotImplementedException();
}

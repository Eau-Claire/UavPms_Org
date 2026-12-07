using System;
using UavPms.OperationsService.Application.Common.Exceptions;

namespace UavPms.OperationsService.Application.Features.Maintenance;

/// <summary>
/// Quy tắc domain/validation cho Phiếu bảo trì V3 (BE-REQ-204):
/// submit nghiệm thu (RootCause, CorrectiveAction, ExecutionMethod, ActualCompletedAt),
/// VerificationNotes khi đóng phiếu và ReworkReason khi trả làm lại.
/// </summary>
public static class MaintenanceTicketV3Rules
{
    public const string ExecutionMethodPowerCut = "PowerCut";
    public const string ExecutionMethodHotline = "Hotline";
    public const int MinTechnicalTextLength = 10;
    public const int MaxTechnicalTextLength = 2000;
    public const int MaxReviewTextLength = 2000;

    public static string ValidateExecutionMethod(string? executionMethod)
    {
        if (string.IsNullOrWhiteSpace(executionMethod))
            throw new BusinessRuleException("INVALID_EXECUTION_METHOD", "ExecutionMethod must be 'PowerCut' or 'Hotline'.");

        var trimmed = executionMethod.Trim();
        if (string.Equals(trimmed, ExecutionMethodPowerCut, StringComparison.OrdinalIgnoreCase))
            return ExecutionMethodPowerCut;
        if (string.Equals(trimmed, ExecutionMethodHotline, StringComparison.OrdinalIgnoreCase))
            return ExecutionMethodHotline;

        throw new BusinessRuleException("INVALID_EXECUTION_METHOD", "ExecutionMethod must be 'PowerCut' or 'Hotline'.");
    }

    public static string ValidateRootCause(string? rootCause) =>
        ValidateBoundedText(rootCause, MinTechnicalTextLength, MaxTechnicalTextLength, "ROOT_CAUSE_REQUIRED", "INVALID_ROOT_CAUSE_LENGTH", "RootCause");

    public static string ValidateCorrectiveAction(string? correctiveAction) =>
        ValidateBoundedText(correctiveAction, MinTechnicalTextLength, MaxTechnicalTextLength, "CORRECTIVE_ACTION_REQUIRED", "INVALID_CORRECTIVE_ACTION_LENGTH", "CorrectiveAction");

    public static DateTime ValidateActualCompletedAt(DateTime? actualCompletedAt, DateTime? startedAt, DateTime utcNow)
    {
        if (!actualCompletedAt.HasValue)
            throw new BusinessRuleException("ACTUAL_COMPLETED_AT_REQUIRED", "ActualCompletedAt is required.");

        var completedUtc = actualCompletedAt.Value.Kind == DateTimeKind.Utc
            ? actualCompletedAt.Value
            : DateTime.SpecifyKind(actualCompletedAt.Value.ToUniversalTime(), DateTimeKind.Utc);

        if (startedAt.HasValue)
        {
            var startedUtc = startedAt.Value.Kind == DateTimeKind.Utc
                ? startedAt.Value
                : DateTime.SpecifyKind(startedAt.Value.ToUniversalTime(), DateTimeKind.Utc);
            if (completedUtc < startedUtc)
                throw new BusinessRuleException("INVALID_ACTUAL_COMPLETED_AT", "ActualCompletedAt cannot be earlier than ActualStartedAt.");
        }

        if (completedUtc > utcNow)
            throw new BusinessRuleException("INVALID_ACTUAL_COMPLETED_AT", "ActualCompletedAt cannot be in the future.");

        return completedUtc;
    }

    public static string ValidateVerificationNotes(string? verificationNotes) =>
        ValidateBoundedText(verificationNotes, 1, MaxReviewTextLength, "VERIFICATION_NOTES_REQUIRED", "INVALID_VERIFICATION_NOTES_LENGTH", "VerificationNotes");

    public static string ValidateReworkReason(string? reason) =>
        ValidateBoundedText(reason, 1, MaxReviewTextLength, "REWORK_REASON_REQUIRED", "INVALID_REWORK_REASON_LENGTH", "ReworkReason");

    private static string ValidateBoundedText(
        string? raw,
        int minLen,
        int maxLen,
        string requiredCode,
        string lengthCode,
        string fieldName)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new BusinessRuleException(requiredCode, $"{fieldName} is required.");

        var trimmed = raw.Trim();
        if (trimmed.Length < minLen || trimmed.Length > maxLen)
            throw new BusinessRuleException(lengthCode, $"{fieldName} must be between {minLen} and {maxLen} characters.");

        return trimmed;
    }
}

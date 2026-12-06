using System;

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
        => throw new NotImplementedException();

    public static string ValidateRootCause(string? rootCause)
        => throw new NotImplementedException();

    public static string ValidateCorrectiveAction(string? correctiveAction)
        => throw new NotImplementedException();

    public static DateTime ValidateActualCompletedAt(DateTime? actualCompletedAt, DateTime? startedAt, DateTime utcNow)
        => throw new NotImplementedException();

    public static string ValidateVerificationNotes(string? verificationNotes)
        => throw new NotImplementedException();

    public static string ValidateReworkReason(string? reason)
        => throw new NotImplementedException();
}

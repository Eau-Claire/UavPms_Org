using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UavPms.Shared.Contracts.Interfaces;

namespace UavPms.AIInspectionService.Application.Features.FieldReports;

/// <summary>
/// Luật nghiệp vụ báo lỗi hiện trường &amp; gắn tài sản XOR (BE-REQ-203).
/// </summary>
public static class FieldReportRules
{
    public const string AssetTypeTower = "Tower";
    public const string AssetTypeSpan = "Span";
    public const string OtherCategoryCode = "OTHER";
    public const string SeverityNormal = "Normal";
    public const string SeverityEmergency = "Emergency";

    public const int DescriptionMinLength = 10;
    public const int DescriptionMaxLength = 500;
    public const int MaxFilesPerReport = 10;

    public const double DefaultOtherNormalRiskScore = 0.6;
    public const double DefaultOtherEmergencyRiskScore = 1.0;
    public const int DefaultStandardSlaDays = 7;
    public const int DefaultEmergencySlaDays = 1;

    public static (string TargetAssetType, Guid AssetId) ValidateAssetXor(
        string? targetAssetType,
        Guid? towerId,
        Guid? spanId)
        => throw new NotImplementedException();

    public static string ValidateDescription(string? description)
        => throw new NotImplementedException();

    public static string ValidateSeverity(string? severity)
        => throw new NotImplementedException();

    public static bool RequiresGrpcEvaluation(string? categoryCode)
        => throw new NotImplementedException();

    public static Task<(double RiskScore, int SlaDays)> ResolveOtherRiskAndSlaAsync(
        string severity,
        ISystemSettingService? settingService,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public static IReadOnlyList<Guid> DedupeRecipientIds(IEnumerable<Guid> userIds)
        => throw new NotImplementedException();
}

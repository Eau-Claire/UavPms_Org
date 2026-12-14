using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.Shared.Contracts.Constants;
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

    /// <summary>Lỗi nằm trên dây dẫn (đứt/bung sợi) thuộc khoảng cột, không thuộc cột.</summary>
    public const string BrokenStrandCategoryCode = "BROKEN_STRAND";

    public static bool IsSpanDefect(string categoryCode)
        => string.Equals(categoryCode, BrokenStrandCategoryCode, StringComparison.OrdinalIgnoreCase);
    public const string SeverityNormal = "Normal";
    public const string SeverityEmergency = "Emergency";

    public const int DescriptionMinLength = 10;
    public const int DescriptionMaxLength = 500;
    public const int MaxFilesPerReport = 10;

    public const double DefaultOtherNormalRiskScore = 0.6;
    public const double DefaultOtherEmergencyRiskScore = 1.0;
    public const int DefaultStandardSlaDays = 7;
    public const int DefaultEmergencySlaDays = 1;

    /// <summary>Xác thực đúng 1 tài sản lỗi (Tower XOR Span); trả về cặp (TargetAssetType, AssetId).</summary>
    public static (string TargetAssetType, Guid AssetId) ValidateAssetXor(
        string? targetAssetType,
        Guid? towerId,
        Guid? spanId)
    {
        if (string.IsNullOrWhiteSpace(targetAssetType))
            throw new BusinessRuleException("INVALID_TARGET_ASSET_TYPE", "TargetAssetType must be 'Tower' or 'Span'.");

        var normalized = targetAssetType.Trim();
        var hasTower = towerId.HasValue && towerId.Value != Guid.Empty;
        var hasSpan = spanId.HasValue && spanId.Value != Guid.Empty;

        if (string.Equals(normalized, AssetTypeTower, StringComparison.OrdinalIgnoreCase))
        {
            if (!hasTower || hasSpan)
                throw new BusinessRuleException("ASSET_XOR_REQUIRED", "Tower report must specify towerId and leave spanId null.");
            return (AssetTypeTower, towerId!.Value);
        }

        if (string.Equals(normalized, AssetTypeSpan, StringComparison.OrdinalIgnoreCase))
        {
            if (!hasSpan || hasTower)
                throw new BusinessRuleException("ASSET_XOR_REQUIRED", "Span report must specify spanId and leave towerId null.");
            return (AssetTypeSpan, spanId!.Value);
        }

        throw new BusinessRuleException("INVALID_TARGET_ASSET_TYPE", "TargetAssetType must be 'Tower' or 'Span'.");
    }

    /// <summary>Mô tả lỗi hiện trường bắt buộc sau Trim dài 10..500 ký tự.</summary>
    public static string ValidateDescription(string? description)
    {
        var trimmed = description?.Trim() ?? string.Empty;
        if (trimmed.Length < DescriptionMinLength || trimmed.Length > DescriptionMaxLength)
        {
            throw new BusinessRuleException(
                "INVALID_DESCRIPTION_LENGTH",
                $"Description must be between {DescriptionMinLength} and {DescriptionMaxLength} characters.");
        }

        return trimmed;
    }

    /// <summary>Chuẩn hóa Severity chỉ nhận Normal hoặc Emergency.</summary>
    public static string ValidateSeverity(string? severity)
    {
        var trimmed = severity?.Trim();
        if (string.Equals(trimmed, SeverityNormal, StringComparison.OrdinalIgnoreCase))
            return SeverityNormal;
        if (string.Equals(trimmed, SeverityEmergency, StringComparison.OrdinalIgnoreCase))
            return SeverityEmergency;

        throw new BusinessRuleException("INVALID_SEVERITY", "Severity must be 'Normal' or 'Emergency'.");
    }

    /// <summary>Mã OTHER bỏ qua bộ chấm điểm detection; các class AI vẫn chấm.</summary>
    public static bool RequiresDetectionEvaluation(string? categoryCode)
        => !string.Equals(categoryCode?.Trim(), OtherCategoryCode, StringComparison.OrdinalIgnoreCase);

    /// <summary>Đọc RiskScore &amp; SLA mặc định cho mã OTHER từ SystemSettings (0.6/7d Normal, 1.0/1d Emergency).</summary>
    public static async Task<(double RiskScore, int SlaDays)> ResolveOtherRiskAndSlaAsync(
        string severity,
        ISystemSettingService? settingService,
        CancellationToken cancellationToken = default)
    {
        var normalizedSeverity = ValidateSeverity(severity);
        var isEmergency = string.Equals(normalizedSeverity, SeverityEmergency, StringComparison.Ordinal);

        var defaultRisk = isEmergency ? DefaultOtherEmergencyRiskScore : DefaultOtherNormalRiskScore;
        var defaultSla = isEmergency ? DefaultEmergencySlaDays : DefaultStandardSlaDays;

        if (settingService == null)
            return (defaultRisk, defaultSla);

        var riskKey = isEmergency ? SettingKeys.DefectOtherEmergencyRiskScore : SettingKeys.DefectOtherNormalRiskScore;
        var slaKey = isEmergency ? SettingKeys.MaintenanceEmergencySlaDays : SettingKeys.MaintenanceStandardSlaDays;

        var risk = await settingService.GetDoubleAsync(riskKey, defaultRisk, cancellationToken);
        var sla = await settingService.GetIntAsync(slaKey, defaultSla, cancellationToken);
        return (risk > 0 ? risk : defaultRisk, sla > 0 ? sla : defaultSla);
    }

    /// <summary>Tính RiskScore thủ công/hiện trường: mã OTHER đọc SystemSettings (bỏ qua bộ chấm điểm detection), class AI dùng SeverityWeight.</summary>
    public static async Task<double> ResolveManualRiskScoreAsync(
        string? categoryCode,
        double categorySeverityWeight,
        string severity,
        ISystemSettingService? settingService,
        CancellationToken cancellationToken = default)
    {
        if (!RequiresDetectionEvaluation(categoryCode))
        {
            var (risk, _) = await ResolveOtherRiskAndSlaAsync(severity, settingService, cancellationToken);
            return risk;
        }

        return string.Equals(severity, SeverityEmergency, StringComparison.OrdinalIgnoreCase)
            ? Math.Max(categorySeverityWeight, DefaultOtherEmergencyRiskScore)
            : categorySeverityWeight;
    }

    /// <summary>Khử trùng lặp danh sách người nhận thông báo (C-05).</summary>
    public static IReadOnlyList<Guid> DedupeRecipientIds(IEnumerable<Guid> userIds)
        => userIds.Where(id => id != Guid.Empty).Distinct().ToList();
}

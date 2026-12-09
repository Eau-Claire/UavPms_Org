using FluentAssertions;
using Moq;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Features.FieldReports;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Interfaces;

namespace UavPms.AIInspectionService.Tests.Features.FieldReports;

/// <summary>
/// BE-REQ-203 Unit Tests (RED -> LOCK -> GREEN):
/// Kiểm tra luật XOR tài sản (Tower/Span), mô tả 10..500, Severity Normal|Emergency,
/// mặc định SystemSettings cho OTHER + bỏ qua gRPC, và dedupe danh sách Analyst nhận thông báo khẩn.
/// </summary>
public sealed class Be203FieldReportUnitTests
{
    [Fact]
    public void ValidateAssetXor_AcceptsExactTowerOrSpan_AndRejectsViolations()
    {
        var towerId = Guid.NewGuid();
        var spanId = Guid.NewGuid();

        var towerResult = FieldReportRules.ValidateAssetXor("tower", towerId, null);
        towerResult.TargetAssetType.Should().Be(FieldReportRules.AssetTypeTower);
        towerResult.AssetId.Should().Be(towerId);

        var spanResult = FieldReportRules.ValidateAssetXor("SPAN", null, spanId);
        spanResult.TargetAssetType.Should().Be(FieldReportRules.AssetTypeSpan);
        spanResult.AssetId.Should().Be(spanId);

        Action both = () => FieldReportRules.ValidateAssetXor("Tower", towerId, spanId);
        both.Should().Throw<BusinessRuleException>().Which.Code.Should().Be("ASSET_XOR_REQUIRED");

        Action neither = () => FieldReportRules.ValidateAssetXor("Tower", null, null);
        neither.Should().Throw<BusinessRuleException>().Which.Code.Should().Be("ASSET_XOR_REQUIRED");

        Action mismatch = () => FieldReportRules.ValidateAssetXor("Tower", null, spanId);
        mismatch.Should().Throw<BusinessRuleException>().Which.Code.Should().Be("ASSET_XOR_REQUIRED");

        Action badType = () => FieldReportRules.ValidateAssetXor("Line", towerId, null);
        badType.Should().Throw<BusinessRuleException>().Which.Code.Should().Be("INVALID_TARGET_ASSET_TYPE");
    }

    [Fact]
    public void ValidateDescription_Enforces10To500TrimmedChars()
    {
        FieldReportRules.ValidateDescription("  Dây chống sét bị tưa tại khoảng cột  ")
            .Should().Be("Dây chống sét bị tưa tại khoảng cột");

        Action tooShort = () => FieldReportRules.ValidateDescription("   123456789   ");
        tooShort.Should().Throw<BusinessRuleException>().Which.Code.Should().Be("INVALID_DESCRIPTION_LENGTH");

        Action tooLong = () => FieldReportRules.ValidateDescription(new string('a', 501));
        tooLong.Should().Throw<BusinessRuleException>().Which.Code.Should().Be("INVALID_DESCRIPTION_LENGTH");

        Action empty = () => FieldReportRules.ValidateDescription("   ");
        empty.Should().Throw<BusinessRuleException>().Which.Code.Should().Be("INVALID_DESCRIPTION_LENGTH");
    }

    [Fact]
    public void ValidateSeverity_AcceptsNormalOrEmergencyOnly()
    {
        FieldReportRules.ValidateSeverity("normal").Should().Be(FieldReportRules.SeverityNormal);
        FieldReportRules.ValidateSeverity(" EMERGENCY ").Should().Be(FieldReportRules.SeverityEmergency);

        Action invalid = () => FieldReportRules.ValidateSeverity("Critical");
        invalid.Should().Throw<BusinessRuleException>().Which.Code.Should().Be("INVALID_SEVERITY");
    }

    [Fact]
    public void RequiresDetectionEvaluation_SkipsOtherAndKeepsAiClasses()
    {
        FieldReportRules.RequiresDetectionEvaluation("OTHER").Should().BeFalse();
        FieldReportRules.RequiresDetectionEvaluation("other").Should().BeFalse();
        FieldReportRules.RequiresDetectionEvaluation("HOTSPOT").Should().BeTrue();
        FieldReportRules.RequiresDetectionEvaluation("CORROSION").Should().BeTrue();
    }

    [Fact]
    public async Task ResolveOtherRiskAndSlaAsync_ReadsSystemSettingsWithV3Defaults()
    {
        var settings = new Mock<ISystemSettingService>();
        settings.Setup(s => s.GetDoubleAsync(SettingKeys.DefectOtherNormalRiskScore, 0.6, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0.6);
        settings.Setup(s => s.GetDoubleAsync(SettingKeys.DefectOtherEmergencyRiskScore, 1.0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1.0);
        settings.Setup(s => s.GetIntAsync(SettingKeys.MaintenanceStandardSlaDays, 7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(7);
        settings.Setup(s => s.GetIntAsync(SettingKeys.MaintenanceEmergencySlaDays, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var (normalRisk, normalSla) = await FieldReportRules.ResolveOtherRiskAndSlaAsync("Normal", settings.Object);
        normalRisk.Should().Be(0.6);
        normalSla.Should().Be(7);

        var (emergencyRisk, emergencySla) = await FieldReportRules.ResolveOtherRiskAndSlaAsync("Emergency", settings.Object);
        emergencyRisk.Should().Be(1.0);
        emergencySla.Should().Be(1);
    }

    [Fact]
    public void DedupeRecipientIds_RemovesEmptyAndDuplicateAnalysts()
    {
        var a1 = Guid.NewGuid();
        var a2 = Guid.NewGuid();

        var deduped = FieldReportRules.DedupeRecipientIds(new[] { a1, Guid.Empty, a2, a1 });
        deduped.Should().Equal(a1, a2);
    }
}

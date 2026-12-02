using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Application.Features.Assessments;
using UavPms.OperationsService.Application.Features.Assessments.Policies;
using UavPms.OperationsService.Application.Features.Drones.DTOs;
using UavPms.OperationsService.Application.Features.Inspections.Commands.UploadImage;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.OperationsService.Tests.Features.SystemSettings;

/// <summary>
/// Human Owner 02/12: luật vận hành chỉnh trong SystemSettings thì BE và FE cùng đổi theo, không viết cứng trong code.
/// - Thông số khả thi chuyến bay MF01 (BR-21): tốc độ bay, pin dự phòng, phút kiểm tra mỗi cột, số chuyến tách tối đa,
///   khoảng cách cột mặc định.
/// - Dung lượng upload tối đa (chỉ hạ được, không vượt trần máy chủ trong cấu hình).
/// - GET /system-settings/public: mọi role đã đăng nhập đọc được các setting không nhạy cảm để FE hiển thị / kiểm tra
///   theo DB; tuyệt đối không trả OTP / token.
/// </summary>
public class OperationalRulesFromSettingsTests
{
    [Fact]
    public void Suitability_UsesConfiguredMaxSplitFlights()
    {
        // 30 km, 3 cột, pin 30 phút: cần 3 chuyến. Cho tách tối đa 4 chuyến thì đạt, chỉ 2 chuyến thì không đạt.
        var fourFlights = new FlightPlanningSettings(36, 20, 3, 4, 0.35);
        var twoFlights = fourFlights with { MaxSplitFlights = 2 };

        UavScopeSuitabilityPolicy.Evaluate(30, 3, 30, 40, fourFlights).Suitability.Should().Be(UavScopeSuitability.SuitableWithSplit);
        UavScopeSuitabilityPolicy.Evaluate(30, 3, 30, 40, twoFlights).Suitability.Should().Be(UavScopeSuitability.Unsuitable);
    }

    [Fact]
    public async Task GisEstimate_ReadsFlightPlanningFromSystemSettings()
    {
        await using var db = Context();
        Seed(db,
            (SettingKeys.AssessmentAverageSpeedKmh, "72"),
            (SettingKeys.AssessmentReserveBatteryPercent, "25"),
            (SettingKeys.AssessmentInspectionMinutesPerTower, "2"));
        await db.SaveChangesAsync();
        var service = new UavManagementService(db, Mock.Of<ICurrentUserServices>(), Mock.Of<IDroneTechnicalInspectionService>());

        var result = await service.EstimateGisScopeDronesAsync(new GisDroneEstimationRequest { CorridorLengthKm = 36, AssetCount = 3 });

        result.AverageSpeedKmh.Should().Be(72);
        result.ReserveBatteryPercent.Should().Be(25);
        result.InspectionMinutesPerAsset.Should().Be(2);
        result.EstimatedMissionDurationMinutes.Should().Be(36); // 36 km / 72 km/h = 30 phút + 3 cột × 2 phút
    }

    [Fact]
    public async Task UploadLimit_ComesFromSettings_ButNeverAboveServerCap()
    {
        var serverCap = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["InspectionMedia:MaxFileSizeBytes"] = (3 * 1024 * 1024).ToString() })
            .Build();
        var settings = new Mock<ISystemSettingService>();

        settings.Setup(s => s.GetIntAsync(SettingKeys.MediaMaxUploadSizeMb, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);
        var oneMb = new UploadInspectionImageCommandValidator(serverCap, settings.Object);
        (await oneMb.ValidateAsync(Command(2 * 1024 * 1024))).Errors.Should().Contain(e => e.ErrorMessage.Contains("1MB"));
        (await oneMb.ValidateAsync(Command(512 * 1024))).Errors.Should().NotContain(e => e.ErrorMessage.Contains("MB limit"));

        // Đặt 500 MB trong DB vẫn bị kẹp về trần máy chủ (3 MB ở đây): gateway / Kestrel không nhận file lớn hơn.
        settings.Setup(s => s.GetIntAsync(SettingKeys.MediaMaxUploadSizeMb, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(500);
        var capped = new UploadInspectionImageCommandValidator(serverCap, settings.Object);
        (await capped.ValidateAsync(Command(4 * 1024 * 1024))).Errors.Should().Contain(e => e.ErrorMessage.Contains("3MB"));
    }

    [Fact]
    public async Task PublicSettings_ReturnOnlyWhitelistedKeys_ToAnySignedInRole()
    {
        var settings = new Mock<ISystemSettingService>();
        settings.Setup(s => s.GetAllAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(new[]
        {
            Dto(SettingKeys.AssessmentAverageSpeedKmh, "36"),
            Dto(SettingKeys.MediaMaxUploadSizeMb, "50"),
            Dto(SettingKeys.MissionCheckInGeofenceRadiusMeters, "50"),
            Dto(SettingKeys.OtpBypassCode, "123456"),
            Dto(SettingKeys.AuthAccessTokenExpiryMinutes, "60"),
            Dto(SettingKeys.AiCriticalScoreThreshold, "90")
        });

        var ok = (await new PublicSystemSettingsController(settings.Object).GetPublic(CancellationToken.None)).Should().BeOfType<OkObjectResult>().Subject;
        var keys = ((IEnumerable<SystemSettingDto>)((ApiResponse)ok.Value!).Data!).Select(s => s.Key).ToList();

        keys.Should().BeEquivalentTo(SettingKeys.AssessmentAverageSpeedKmh, SettingKeys.MediaMaxUploadSizeMb, SettingKeys.MissionCheckInGeofenceRadiusMeters);
        SettingKeys.PublicKeys.Should().NotContain(k => k.StartsWith("Otp:") || k.StartsWith("Auth:"));

        var authorize = typeof(PublicSystemSettingsController).GetMethod(nameof(PublicSystemSettingsController.GetPublic))!
            .GetCustomAttribute<AuthorizeAttribute>()!;
        authorize.Roles.Should().Be(UserRoles.AllAuthenticatedRoles);
        typeof(PublicSystemSettingsController).GetCustomAttribute<AuthorizeAttribute>()?.Roles.Should().NotBe(UserRoles.SystemAdmin);
    }

    private static UploadInspectionImageCommand Command(int bytes) => new()
    {
        MissionId = Guid.NewGuid(), FileName = "a.jpg", ContentType = "image/jpeg", FileStream = new MemoryStream(new byte[bytes])
    };

    private static SystemSettingDto Dto(string key, string value) => new(Guid.NewGuid(), key, value, null, null, null, null);

    private static void Seed(ApplicationDbContext db, params (string Key, string Value)[] settings)
    {
        foreach (var (key, value) in settings)
            db.SystemSettings.Add(new SystemSetting { Id = Guid.NewGuid(), Key = key, Value = value, Category = "Assessment" });
    }

    private static ApplicationDbContext Context() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, Mock.Of<ICurrentUserServices>());
}

using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Application.Common.Interfaces;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.OperationsService.Tests.Infrastructure;

/// <summary>
/// #200: PUT /system-settings chỉ lưu giá trị đúng kiểu + khoảng; khóa không tồn tại trả 404 thay vì tạo dòng mới;
/// thời lượng mission thiếu PlannedEnd đọc từ Schedule:DefaultPlannedDurationHours (không hardcode).
/// </summary>
public class SystemSettingValidationTests
{
    private static ApplicationDbContext CreateContext(ICurrentUserServices? user = null) => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options,
        user ?? Mock.Of<ICurrentUserServices>());

    private static async Task<(ApplicationDbContext Db, SystemSettingService Service)> WithSettingAsync(string key, string value)
    {
        var db = CreateContext();
        db.SystemSettings.Add(new SystemSetting { Id = Guid.NewGuid(), Key = key, Value = value, Category = "TEST" });
        await db.SaveChangesAsync();
        return (db, new SystemSettingService(db, Mock.Of<ILogger<SystemSettingService>>()));
    }

    [Theory]
    [InlineData(SettingKeys.MissionCheckInGeofenceRadiusMeters, "-5")]
    [InlineData(SettingKeys.MissionCheckInGeofenceRadiusMeters, "0")]
    [InlineData(SettingKeys.MissionCheckInGeofenceRadiusMeters, "abc")]
    [InlineData(SettingKeys.DroneCriticalBatteryThreshold, "101")]
    [InlineData(SettingKeys.AssessmentMaxWindMetersPerSecond, "NaN")]
    [InlineData(SettingKeys.AiCriticalScoreThreshold, "90.5")]
    [InlineData(SettingKeys.ReminderCheckInOverdueMinutes, "0")]
    [InlineData(SettingKeys.MaintenanceStandardSlaDays, "1.5")]
    [InlineData(SettingKeys.DefectOtherNormalRiskScore, "1.2")]
    [InlineData(SettingKeys.ScheduleDefaultPlannedDurationHours, "25")]
    [InlineData(SettingKeys.AssessmentValidityHours, "169")]
    [InlineData(SettingKeys.AssessmentReserveBatteryPercent, "100")]
    public async Task Update_InvalidValue_IsRejectedAndNotSaved(string key, string value)
    {
        var (db, service) = await WithSettingAsync(key, "10");
        await using var _ = db;

        var act = () => service.UpdateAsync(key, value);

        await act.Should().ThrowAsync<ArgumentException>();
        (await db.SystemSettings.AsNoTracking().SingleAsync(s => s.Key == key)).Value.Should().Be("10");
    }

    [Theory]
    [InlineData(SettingKeys.MissionCheckInGeofenceRadiusMeters, "150")]
    [InlineData(SettingKeys.MissionCheckInGeofenceRadiusMeters, "75.5")]
    [InlineData(SettingKeys.DroneCriticalBatteryThreshold, "30.0")]
    [InlineData(SettingKeys.AiCriticalScoreThreshold, "90")]
    [InlineData(SettingKeys.MissionStartToleranceMinutes, "0")]
    [InlineData(SettingKeys.DefectOtherEmergencyRiskScore, "1.0")]
    [InlineData(SettingKeys.ScheduleDefaultPlannedDurationHours, "6")]
    [InlineData("AiLabel:insulator", "Cách điện")]
    public async Task Update_ValidValue_IsSaved(string key, string value)
    {
        var (db, service) = await WithSettingAsync(key, "10");
        await using var _ = db;

        var result = await service.UpdateAsync(key, value);

        result.Value.Should().Be(value);
        (await db.SystemSettings.AsNoTracking().SingleAsync(s => s.Key == key)).Value.Should().Be(value);
    }

    [Fact]
    public async Task Update_UnknownKey_ThrowsNotFoundAndCreatesNoRow()
    {
        await using var db = CreateContext();
        var service = new SystemSettingService(db, Mock.Of<ILogger<SystemSettingService>>());

        var act = () => service.UpdateAsync("Mission:CheckInRadiusTypo", "150");

        await act.Should().ThrowAsync<KeyNotFoundException>();
        (await db.SystemSettings.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Controller_UnknownKey_Returns404()
    {
        var service = new Mock<ISystemSettingService>();
        service.Setup(s => s.UpdateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new KeyNotFoundException("missing"));

        var result = await new SystemSettingsController(service.Object)
            .UpdateSetting("Bad:Key", new UpdateSystemSettingRequest("1"), CancellationToken.None);

        var notFound = result.Should().BeOfType<NotFoundObjectResult>().Subject;
        ((ApiResponse)notFound.Value!).ErrorCode.Should().Be("SETTING_NOT_FOUND");
    }

    [Fact]
    public async Task Controller_InvalidValue_Returns400()
    {
        var service = new Mock<ISystemSettingService>();
        service.Setup(s => s.UpdateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentException("out of range"));

        var result = await new SystemSettingsController(service.Object)
            .UpdateSetting(SettingKeys.MissionCheckInGeofenceRadiusMeters, new UpdateSystemSettingRequest("-5"), CancellationToken.None);

        var bad = result.Should().BeOfType<BadRequestObjectResult>().Subject;
        ((ApiResponse)bad.Value!).ErrorCode.Should().Be("UPDATE_SETTING_FAILED");
    }

    [Theory]
    [InlineData(null, 4)] // chưa có dòng setting: mặc định 4 giờ
    [InlineData("6", 6)]
    public async Task AssignDrone_MissionWithoutPlannedEnd_UsesDurationFromSettings(string? settingValue, int expectedHours)
    {
        var adminId = Guid.NewGuid();
        var user = new Mock<ICurrentUserServices>();
        user.SetupGet(u => u.UserId).Returns(adminId);
        user.SetupGet(u => u.IsAuthenticated).Returns(true);
        user.SetupGet(u => u.Roles).Returns(new[] { UserRoles.SystemAdmin });
        await using var db = CreateContext(user.Object);

        if (settingValue != null)
            db.SystemSettings.Add(new SystemSetting { Id = Guid.NewGuid(), Key = SettingKeys.ScheduleDefaultPlannedDurationHours, Value = settingValue });
        var regionId = Guid.NewGuid();
        var droneId = Guid.NewGuid();
        var start = DateTime.UtcNow.AddDays(1);
        db.Users.Add(new User { Id = adminId, Status = "Active" });
        db.Regions.Add(new Region { Id = regionId, Code = "REG-200" });
        db.Uavs.Add(new Uav { Id = droneId, UavCode = "DRONE-200", Model = "Matrice 350", FlightStatus = DroneStatus.Idle, TechnicalHealth = TechnicalHealth.Healthy });
        var mission = new Mission
        {
            Id = Guid.NewGuid(), MissionCode = "MS-200", Title = "No planned end", RegionId = regionId,
            Status = MissionStatus.Confirmed, PlannedStart = start, PlannedEnd = null, ManagerId = adminId
        };
        db.Missions.Add(mission);
        await db.SaveChangesAsync();

        await new MissionLifecycleService(db, user.Object, Mock.Of<IMissionRealtimeNotifier>())
            .AssignDroneAsync(mission.Id, droneId, CancellationToken.None);

        var booking = await db.ResourceBookings.SingleAsync(b => b.MissionId == mission.Id && b.DroneId == droneId);
        booking.StartAt.Should().Be(start);
        booking.EndAt.Should().Be(start.AddHours(expectedHours));
    }
}

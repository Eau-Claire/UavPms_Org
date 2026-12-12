using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

public sealed class Be220Mf01SettingsTests
{
    [Fact]
    public async Task FR002_SeedsMissingMf01DefaultsOnce()
    {
        using var world = new Be101World();
        await world.WithDbAsync(async db =>
        {
            await SystemSettingDefaultsSeeder.AddMissingAsync(db, default);
            var hours = await db.SystemSettings.SingleOrDefaultAsync(s => s.Key == SettingKeys.AssessmentValidityHours);
            var reserve = await db.SystemSettings.SingleOrDefaultAsync(s => s.Key == SettingKeys.AssessmentReserveBatteryPercent);
            Assert.NotNull(hours);
            Assert.NotNull(reserve);
            Assert.Equal("168", hours.Value);
            Assert.Equal("Int", hours.DataType);
            Assert.Equal("20", reserve.Value);
            Assert.Equal("Double", reserve.DataType);
            Assert.Equal(0, await SystemSettingDefaultsSeeder.AddMissingAsync(db, default));
        });
    }

    [Fact]
    public async Task FR002_SeederPreservesCustomAndSoftDeletedMf01Settings()
    {
        using var world = new Be101World();
        await world.WithDbAsync(async db =>
        {
            db.SystemSettings.Add(new SystemSetting { Key = SettingKeys.AssessmentValidityHours, Value = "24" });
            db.SystemSettings.Add(new SystemSetting { Key = SettingKeys.AssessmentReserveBatteryPercent, Value = "15", IsDeleted = true });
            await db.SaveChangesAsync();
            await SystemSettingDefaultsSeeder.AddMissingAsync(db, default);
            var hours = await db.SystemSettings.SingleAsync(s => s.Key == SettingKeys.AssessmentValidityHours);
            var reserve = await db.SystemSettings.IgnoreQueryFilters().SingleAsync(s => s.Key == SettingKeys.AssessmentReserveBatteryPercent);
            Assert.Equal("24", hours.Value);
            Assert.Equal("15", reserve.Value);
            Assert.True(reserve.IsDeleted);
        });
    }

    [Theory]
    [InlineData(SettingKeys.AssessmentValidityHours, "0")]
    [InlineData(SettingKeys.AssessmentValidityHours, "169")]
    [InlineData(SettingKeys.AssessmentValidityHours, "1.5")]
    [InlineData(SettingKeys.AssessmentReserveBatteryPercent, "0")]
    [InlineData(SettingKeys.AssessmentReserveBatteryPercent, "100")]
    [InlineData(SettingKeys.AssessmentReserveBatteryPercent, "NaN")]
    [InlineData(SettingKeys.AssessmentReserveBatteryPercent, "Infinity")]
    public async Task FR003_PutRejectsInvalidMf01ValueAndPreservesExistingValue(string key, string invalid)
    {
        using var world = new Be101World();
        await SeedAsync(world, key, "20");
        using var admin = world.Client(Guid.NewGuid(), UserRoles.SystemAdmin);

        using var result = await admin.PutAsJsonAsync(Route(key), new { value = invalid });

        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal("20", await world.WithDbAsync(db => db.SystemSettings.Where(s => s.Key == key).Select(s => s.Value).SingleAsync()));
    }

    [Theory]
    [InlineData("1", "0.5")]
    [InlineData("168", "99.9")]
    public async Task FR004_PutMakesValidMf01ValuesEffectiveAtNextRead(string hours, string reserve)
    {
        using var world = new Be101World();
        await SeedAsync(world, SettingKeys.AssessmentValidityHours, "20");
        await SeedAsync(world, SettingKeys.AssessmentReserveBatteryPercent, "20");
        using var admin = world.Client(Guid.NewGuid(), UserRoles.SystemAdmin);

        using var validityResponse = await admin.PutAsJsonAsync(Route(SettingKeys.AssessmentValidityHours), new { value = hours });
        using var reserveResponse = await admin.PutAsJsonAsync(Route(SettingKeys.AssessmentReserveBatteryPercent), new { value = reserve });

        Assert.Equal(HttpStatusCode.OK, validityResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, reserveResponse.StatusCode);
        Assert.Equal(hours, await world.WithDbAsync(db => db.SystemSettings
            .Where(s => s.Key == SettingKeys.AssessmentValidityHours).Select(s => s.Value).SingleAsync()));
        using var estimate = await admin.PostAsJsonAsync("/api/v1/drones/estimate-gis-scope", new { corridorLengthKm = 36, assetCount = 3 });
        Assert.Equal(HttpStatusCode.OK, estimate.StatusCode);
        var body = await estimate.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(double.Parse(reserve, System.Globalization.CultureInfo.InvariantCulture),
            body.GetProperty("reserveBatteryPercent").GetDouble());
    }

    [Fact]
    public async Task HC001_OnlySystemAdminCanWriteAndMissingGetRemainsNotFound()
    {
        using var world = new Be101World();
        using var anonymous = world.Factory.CreateClient();
        using var manager = world.Client(Guid.NewGuid(), UserRoles.Manager);
        using var admin = world.Client(Guid.NewGuid(), UserRoles.SystemAdmin);
        var route = Route(SettingKeys.AssessmentValidityHours);
        var body = new { value = "24" };

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(route, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync(route, body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(route)).StatusCode);
    }

    private static string Route(string key) => $"/api/v1/system-settings/{Uri.EscapeDataString(key)}";

    private static Task SeedAsync(Be101World world, string key, string value) => world.WithDbAsync(async db =>
    {
        db.SystemSettings.Add(new SystemSetting { Key = key, Value = value });
        await db.SaveChangesAsync();
    });
}

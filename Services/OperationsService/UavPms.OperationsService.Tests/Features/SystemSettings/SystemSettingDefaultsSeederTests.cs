using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.SystemSettings;

/// <summary>Ngưỡng mới được thêm vào SystemSettings khi khởi động; giá trị Admin đã chỉnh không bị ghi đè.</summary>
public class SystemSettingDefaultsSeederTests
{
    [Fact]
    public async Task MissingKeys_AreAddedWithDefaults_Once()
    {
        await using var db = CreateContext();

        var added = await SystemSettingDefaultsSeeder.AddMissingAsync(db, CancellationToken.None);
        var again = await SystemSettingDefaultsSeeder.AddMissingAsync(db, CancellationToken.None);

        added.Should().Be(SystemSettingDefaultsSeeder.Defaults.Count);
        again.Should().Be(0);
        var upcoming = await db.SystemSettings.SingleAsync(s => s.Key == SettingKeys.ReminderCheckInUpcomingMinutes);
        upcoming.Value.Should().Be("30");
        upcoming.Category.Should().Be("Reminder");
        upcoming.DataType.Should().Be("Int");
        (await db.SystemSettings.SingleAsync(s => s.Key == SettingKeys.ReminderMaintenanceVerificationDays)).Value.Should().Be("2");
    }

    [Fact]
    public async Task ExistingValue_IsNotOverwritten()
    {
        await using var db = CreateContext();
        db.SystemSettings.Add(new SystemSetting { Key = SettingKeys.ReminderMaintenanceVerificationDays, Value = "4" });
        await db.SaveChangesAsync();

        var added = await SystemSettingDefaultsSeeder.AddMissingAsync(db, CancellationToken.None);

        added.Should().Be(SystemSettingDefaultsSeeder.Defaults.Count - 1);
        (await db.SystemSettings.SingleAsync(s => s.Key == SettingKeys.ReminderMaintenanceVerificationDays)).Value.Should().Be("4");
    }

    [Fact]
    public async Task SoftDeletedKey_IsTreatedAsExisting()
    {
        await using var db = CreateContext();
        db.SystemSettings.Add(new SystemSetting { Key = SettingKeys.ReminderCheckInUpcomingMinutes, Value = "45", IsDeleted = true });
        await db.SaveChangesAsync();

        await SystemSettingDefaultsSeeder.AddMissingAsync(db, CancellationToken.None);

        (await db.SystemSettings.IgnoreQueryFilters().CountAsync(s => s.Key == SettingKeys.ReminderCheckInUpcomingMinutes)).Should().Be(1);
    }

    private static ApplicationDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, Mock.Of<ICurrentUserServices>());
}

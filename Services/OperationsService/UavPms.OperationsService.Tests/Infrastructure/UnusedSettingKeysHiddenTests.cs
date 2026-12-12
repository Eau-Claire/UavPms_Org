using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Tests.Infrastructure;

/// <summary>
/// P1-4: các khóa đã seed nhưng chưa có nơi dùng (Ai:DefaultPreferredModel, Ai:TimeoutSeconds) không hiện trên
/// màn System Settings, để Admin không chỉnh một giá trị không có tác dụng.
/// #200: Schedule:DefaultPlannedDurationHours nay đã được MissionLifecycleService đọc nên phải hiện.
/// </summary>
public class UnusedSettingKeysHiddenTests
{
    [Fact]
    public async Task SettingsList_HidesKeysWithoutConsumer()
    {
        await using var db = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
            Mock.Of<ICurrentUserServices>());
        foreach (var key in new[] { SettingKeys.AiDefaultPreferredModel, SettingKeys.AiTimeoutSeconds, SettingKeys.ScheduleDefaultPlannedDurationHours, SettingKeys.AiCriticalScoreThreshold })
            db.SystemSettings.Add(new SystemSetting { Id = Guid.NewGuid(), Key = key, Value = "1", Category = "AI" });
        await db.SaveChangesAsync();

        var keys = (await new SystemSettingService(db, Mock.Of<ILogger<SystemSettingService>>()).GetAllAsync()).Select(s => s.Key);

        keys.Should().BeEquivalentTo(new[] { SettingKeys.ScheduleDefaultPlannedDurationHours, SettingKeys.AiCriticalScoreThreshold });
    }
}

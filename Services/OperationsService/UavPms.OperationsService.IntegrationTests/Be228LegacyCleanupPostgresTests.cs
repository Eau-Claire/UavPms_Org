using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-228 FR-009/FR-010: PostgreSQL thật sau đủ migration — bảng/cột không dùng đã bỏ,
/// khoá chỉ phục vụ cảnh báo khẩn tức thì đã xoá, khoá tính Severity/SLA còn nguyên.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Spec", "BE-REQ-228")]
public sealed class Be228LegacyCleanupPostgresTests(PostgresFixture pg)
{
    [Fact]
    [Trait("Req", "FR-010")]
    public async Task FR010_UnusedColumnsAndTables_AreDropped()
    {
        Assert.True(pg.Available);
        await using var db = pg.CreateContext();

        (await ColumnExistsAsync(db, "Missions", "ScheduleId")).Should().BeFalse();
        (await ColumnExistsAsync(db, "MissionTargets", "InspectionStatus")).Should().BeFalse();
        (await ColumnExistsAsync(db, "MissionTargets", "Notes")).Should().BeFalse();
        (await ScalarAsync(db, "SELECT COUNT(*)::int AS \"Value\" FROM information_schema.tables WHERE table_name = 'MaterialLogs'"))
            .Should().Be(0);
        (await ScalarAsync(db, "SELECT COUNT(*)::int AS \"Value\" FROM pg_constraint WHERE conname = 'CK_MissionTargets_InspectionStatus'"))
            .Should().Be(0);
        // Cột giữ lại của MissionTargets vẫn còn.
        (await ColumnExistsAsync(db, "MissionTargets", "Sequence")).Should().BeTrue();
    }

    [Fact]
    [Trait("Req", "FR-009")]
    public async Task FR009_ImmediateAlertSettingKey_IsDeleted_SeverityKeysKept()
    {
        Assert.True(pg.Available);
        await using var db = pg.CreateContext();

        (await SettingCountAsync(db, "Ai:EmergencyConfidenceThreshold")).Should().Be(0);
        (await SettingCountAsync(db, "Ai:EmergencyWeight")).Should().Be(1, "trọng số dùng tính điểm/Severity");
    }

    private static Task<int> SettingCountAsync(Microsoft.EntityFrameworkCore.DbContext db, string key) =>
        db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM \"SystemSettings\" WHERE \"Key\" = {key}").SingleAsync();

    private static async Task<bool> ColumnExistsAsync(Microsoft.EntityFrameworkCore.DbContext db, string table, string column) =>
        await db.Database.SqlQuery<int>(
            $"SELECT COUNT(*)::int AS \"Value\" FROM information_schema.columns WHERE table_name = {table} AND column_name = {column}")
            .SingleAsync() > 0;

    private static Task<int> ScalarAsync(Microsoft.EntityFrameworkCore.DbContext db, string sql) =>
        db.Database.SqlQueryRaw<int>(sql).SingleAsync();
}

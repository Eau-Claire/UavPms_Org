using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-005 trên PostgreSQL thật: FR-007 (check-in bắt buộc GPS, bán kính mặc định 100 m tính cả biên theo BE-REQ-220, không lộ tọa độ)
/// và FR-008 (chỉ bay từ Ready, người bấm là Inspector đã check-in hoặc Admin, start không tự tạo check-in).
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class Be005MissionFlowTests
{
    // ~1 m theo vĩ độ; dùng 99 m / 101 m để chừa sai số quanh biên 100 m.
    private const double DegreesPerMeterLatitude = 1.0 / 111_320.0;

    private readonly PostgresFixture _pg;

    public Be005MissionFlowTests(PostgresFixture pg) => _pg = pg;

    private static DateTime Hour(int h) => DateTime.UtcNow.AddHours(h);

    [Fact]
    public async Task CheckIn_RequiresGps_WithinRadius_AndErrorDoesNotEchoCoordinates()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);
        var inspector = await w.AddUserAsync();
        var mission = await w.CreateAndDispatchMissionAsync(Hour(0), Hour(2), inspector, await w.AddDroneAsync());
        await w.AcceptAllAsync(mission);
        var tower = await w.Read(db => db.MissionTargets.AsNoTracking().Where(t => t.MissionId == mission.Id)
            .OrderBy(t => t.Sequence).Select(t => t.Tower!.Geom!).FirstAsync());
        var (towerLat, towerLon) = (tower.Coordinate.Y, tower.Coordinate.X);

        var noGps = () => w.AsInspector(inspector, s => s.CheckInAsync(mission.Id, null, null, default));
        (await noGps.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("CHECK_IN_GPS_REQUIRED");
        var nonFinite = () => w.AsInspector(inspector, s => s.CheckInAsync(mission.Id, double.NaN, towerLon, default));
        (await nonFinite.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("CHECK_IN_GPS_REQUIRED");

        var outsideLat = towerLat + 101 * DegreesPerMeterLatitude;
        var outside = () => w.AsInspector(inspector, s => s.CheckInAsync(mission.Id, outsideLat, towerLon, default));
        var error = (await outside.Should().ThrowAsync<BusinessRuleException>()).Which;
        error.Code.Should().Be("CHECKIN_OUTSIDE_GEOFENCE");
        error.Message.Should().NotContain(outsideLat.ToString("F5")).And.Contain("100m");

        await w.AsInspector(inspector, s => s.CheckInAsync(mission.Id, towerLat + 99 * DegreesPerMeterLatitude, towerLon, default));
        (await w.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.Ready);
    }

    [Fact]
    public async Task Start_OnlyFromReady_ByCheckedInInspector_AndDoesNotCreateCheckIns()
    {
        if (!_pg.Available) return;
        var w = await MissionWorld.CreateAsync(_pg);
        var inspector = await w.AddUserAsync();
        var mission = await w.CreateAndDispatchMissionAsync(Hour(0), Hour(2), inspector, await w.AddDroneAsync());
        await w.AcceptAllAsync(mission);

        // Confirmed (đã Accept nhưng chưa check-in) chưa được bay.
        var fromConfirmed = () => w.AsInspector(inspector, s => s.StartAsync(mission.Id, default));
        (await fromConfirmed.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("INVALID_MISSION_STATE");

        await w.CheckInAtFirstTargetAsync(inspector, mission.Id);
        var checkInsBefore = (await w.LoadMissionAsync(mission.Id)).CheckIns.Count;

        // Manager không phải người bay tại hiện trường.
        var byManager = () => w.AsManager(s => s.StartAsync(mission.Id, default));
        (await byManager.Should().ThrowAsync<ForbiddenException>()).Which.Message.Should().Be("START_REQUIRES_CHECKED_IN_INSPECTOR");

        await w.AsInspector(inspector, s => s.StartAsync(mission.Id, default));
        var started = await w.LoadMissionAsync(mission.Id);
        started.Status.Should().Be(MissionStatus.InProgress);
        started.CheckIns.Count.Should().Be(checkInsBefore);

        // Chạy một lần: bấm lại không ghi đè thời điểm bắt đầu.
        var startedAt = started.StartedAt;
        var again = () => w.AsInspector(inspector, s => s.StartAsync(mission.Id, default));
        (await again.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("INVALID_MISSION_STATE");
        (await w.LoadMissionAsync(mission.Id)).StartedAt.Should().Be(startedAt);
    }
}

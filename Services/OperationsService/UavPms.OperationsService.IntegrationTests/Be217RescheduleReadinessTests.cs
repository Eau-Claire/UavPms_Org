using System.Net;
using System.Text;
using System.Text.Json;
using UavPms.Shared.Contracts.Constants;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class Be217RescheduleReadinessTests(PostgresFixture pg)
{
    [Fact]
    public async Task FR004_RescheduledHistoricalPostponementRequiresFreshGpsCheckIn()
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspector = await world.AddUserAsync();
        var start = DateTime.UtcNow.AddHours(1);
        var mission = await world.CreateAndDispatchMissionAsync(start, start.AddHours(1), inspector, await world.AddDroneAsync());
        await world.ReadyAsync(mission);

        // Phiên bản trước cho phép hoãn sau Ready; DB còn check-in từ lịch cũ.
        await world.Write(async db =>
        {
            var saved = await db.Missions.SingleAsync(x => x.Id == mission.Id);
            saved.Status = MissionStatus.Postponed;
        });

        await world.AsManager(s => s.RescheduleAsync(mission.Id, start.AddMinutes(5), start.AddMinutes(45), default));
        await world.AcceptPendingAsync(mission.Id);
        var afterAccept = await world.LoadMissionAsync(mission.Id);
        afterAccept.Status.Should().Be(MissionStatus.Confirmed);
        afterAccept.CheckIns.Single(c => c.UserId == inspector).Status.Should().Be(MissionCheckInStatus.Revoked);

        await world.CheckInAtFirstTargetAsync(inspector, mission.Id);
        (await world.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.Ready);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("42")]
    public async Task FR003_LegacyMalformedBodyRetainsValidationProblemDetails(string body)
    {
        using var fixture = new Be101World();
        using var client = fixture.Client(Guid.NewGuid(), UserRoles.Manager);
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await client.PutAsync($"/api/v1/missions/{Guid.NewGuid()}", content);
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        payload.RootElement.GetProperty("errors").TryGetProperty("$", out _).Should().BeTrue();
    }
}

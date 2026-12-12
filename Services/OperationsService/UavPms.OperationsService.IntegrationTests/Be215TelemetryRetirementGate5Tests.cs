using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

public sealed class Be215TelemetryRetirementGate5Tests
{
    [Theory]
    [InlineData("/api/v1/drones/available")]
    [InlineData("/api/v1/drones?availableOnly=true")]
    [InlineData("/api/v1/drones?detailed=true&availableOnly=true&includeInactive=true")]
    public async Task FR002_AvailabilityRequiresPersistedAvailableAndIdleWithinDirectScope(string path)
    {
        using var world = new Be101World();
        var local = (await world.SeedRegionAsync()).RegionId;
        var foreign = (await world.SeedRegionAsync()).RegionId;
        var manager = await world.SeedUserAsync([UserRoles.Manager], local);
        var ready = Drone("ready", local, DroneOperationalStatus.Available, DroneStatus.Idle);
        await world.WithDbAsync(async db =>
        {
            var deleted = Drone("deleted", local, DroneOperationalStatus.Available, DroneStatus.Idle);
            deleted.IsDeleted = true;
            db.Uavs.AddRange(ready, deleted,
                Drone("flying", local, DroneOperationalStatus.Available, DroneStatus.Flying),
                Drone("inactive", local, DroneOperationalStatus.Unavailable, DroneStatus.Idle),
                Drone("reserved", local, DroneOperationalStatus.Reserved, DroneStatus.Idle),
                Drone("foreign", foreign, DroneOperationalStatus.Available, DroneStatus.Idle));
            await db.SaveChangesAsync();
        });

        using var client = world.Client(manager, UserRoles.Manager);
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        if (payload.ValueKind == JsonValueKind.Object)
            payload = payload.GetProperty("data");
        Assert.Equal(ready.Id, Assert.Single(payload.EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Theory]
    [InlineData("/api/v1/drones/test-drone/telemetry/latest", false)]
    [InlineData("/hubs/telemetry/negotiate?negotiateVersion=1", true)]
    public async Task FR005_RemovedTelemetryOperationsReturnNotFound(string path, bool post)
    {
        using var world = new Be101World();
        var admin = await world.SeedUserAsync([UserRoles.SystemAdmin]);
        using var client = world.Client(admin, UserRoles.SystemAdmin);
        using var response = post ? await client.PostAsync(path, null) : await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static Uav Drone(string label, Guid region, DroneOperationalStatus operational, DroneStatus flight) =>
        new()
        {
            Id = Guid.NewGuid(),
            UavCode = $"BE215-{label}",
            Name = label,
            Model = label,
            AssignedRegionId = region,
            OperationalStatus = operational,
            FlightStatus = flight,
            BatteryLevel = 72
        };
}

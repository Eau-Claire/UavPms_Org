using FluentAssertions;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Application.Features.Missions;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class Be217DraftDispatchGuardTests(PostgresFixture pg)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FR001_LegacyResourceEditsCannotDispatchAnMf01Draft(bool drone)
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspector = await world.AddUserAsync();
        var other = await world.AddUserAsync();
        var primary = await world.AddDroneAsync();
        var replacement = await world.AddDroneAsync();
        var start = DateTime.UtcNow.AddHours(2);
        var selection = await world.WithAllRolesAsync([new MissionPersonnelAssignmentRequest(inspector, "INSPECTOR", true)]);
        var assessment = await world.AddAssessmentAsync(
            start, start.AddHours(1), selection.Select(p => p.UserId), [primary, replacement]);
        var mission = await world.CreateMissionAsync(MissionWorld.Request(assessment, selection, [primary]));

        Func<Task> edit = drone
            ? () => world.AsManager(s => s.AssignDroneAsync(mission.Id, replacement, default))
            : () => world.AsManager(s => s.AssignAsync(mission.Id, new Mf01Assignment(other, "INSPECTOR"), default));
        var error = await edit.Should().ThrowAsync<BusinessRuleException>();

        error.Which.Code.Should().Be("INVALID_MISSION_STATE");
        (await world.LoadMissionAsync(mission.Id)).Status.Should().Be(MissionStatus.Draft);
        (await world.BookingsAsync(mission.Id)).Should().NotContain(b => b.Status == ResourceBookingStatus.Active);
    }
}

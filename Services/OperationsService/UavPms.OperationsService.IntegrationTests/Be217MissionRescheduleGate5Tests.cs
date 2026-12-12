using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class Be217MissionRescheduleGate5Tests(PostgresFixture pg)
{
    [Theory]
    [InlineData("start-only", "PLANNED_WINDOW_REQUIRED")]
    [InlineData("end-only", "PLANNED_WINDOW_REQUIRED")]
    [InlineData("null-start", "PLANNED_WINDOW_REQUIRED")]
    [InlineData("null-end", "PLANNED_WINDOW_REQUIRED")]
    [InlineData("mixed", "MIXED_MISSION_UPDATE")]
    [InlineData("unknown", "MIXED_MISSION_UPDATE")]
    [InlineData("invalid", "INVALID_PLANNED_TIME")]
    [InlineData("no-offset", "INVALID_PLANNED_TIME")]
    [InlineData("nonzero-offset", "INVALID_PLANNED_TIME")]
    [InlineData("past", "INVALID_PLANNED_TIME")]
    [InlineData("equal", "INVALID_PLANNED_TIME")]
    [InlineData("reverse", "INVALID_PLANNED_TIME")]
    public async Task FR003_InvalidPayloadKeepsExistingData(string shape, string error)
    {
        var s = await SeedAsync();
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = Client(factory, s.World.ManagerId, UserRoles.Manager);
        var pair = Window(s.Start, s.End);
        var old = await SnapshotAsync(s);
        using var response = await client.PutAsJsonAsync(Route(s.Id), InvalidPayload(shape, pair, s.Start));

        (await SnapshotAsync(s)).Should().Be(old);
        await AssertErrorAsync(response, HttpStatusCode.BadRequest, error);
    }

    [Theory]
    [InlineData("early", "MISSION_WINDOW_OUTSIDE_ASSESSMENT")]
    [InlineData("late", "MISSION_WINDOW_OUTSIDE_ASSESSMENT")]
    [InlineData("unlinked", "ASSESSMENT_EXPIRED_OR_NOT_READY")]
    [InlineData("no-expiry", "ASSESSMENT_EXPIRED_OR_NOT_READY")]
    [InlineData("expired", "ASSESSMENT_EXPIRED_OR_NOT_READY")]
    [InlineData("expires-before-new-start", "ASSESSMENT_EXPIRED_OR_NOT_READY")]
    [InlineData("expires-at-new-start", "ASSESSMENT_EXPIRED_OR_NOT_READY")]
    public async Task FR003_InvalidAssessmentWindowKeepsExistingData(string problem, string error)
    {
        var s = await SeedAsync();
        await ChangeAssessmentAsync(s, problem);
        var start = problem == "early" ? s.Start.AddHours(-3) : s.Start;
        var end = problem == "late" ? s.End.AddHours(3) : s.End;
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = Client(factory, s.World.ManagerId, UserRoles.Manager);
        await RejectWithoutChangesAsync(s, client, Window(start, end), HttpStatusCode.Conflict, error);
    }

    [Theory]
    [InlineData(MissionStatus.Draft, false)]
    [InlineData(MissionStatus.PendingAcceptance, false)]
    [InlineData(MissionStatus.Confirmed, false)]
    [InlineData(MissionStatus.Ready, false)]
    [InlineData(MissionStatus.InProgress, true)]
    [InlineData(MissionStatus.Suspended, true)]
    [InlineData(MissionStatus.Completed, true)]
    [InlineData(MissionStatus.Cancelled, true)]
    [InlineData(MissionStatus.Postponed, true)]
    public async Task FR003_RejectsEveryStateExceptPostponedWithoutStart(MissionStatus status, bool started)
    {
        var s = await SeedAsync(status, started);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = Client(factory, s.World.ManagerId, UserRoles.Manager);
        await RejectWithoutChangesAsync(s, client, Window(s.Start, s.End), HttpStatusCode.Conflict, "INVALID_MISSION_STATE");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FR003_OverlapForEitherResourceKeepsExistingData(bool drone)
    {
        var s = await SeedAsync();
        await AddBookingAsync(s, drone, s.Start.AddMinutes(45), s.End);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = Client(factory, s.World.ManagerId, UserRoles.Manager);
        await RejectWithoutChangesAsync(s, client, Window(s.Start, s.End), HttpStatusCode.Conflict, "RESOURCE_BOOKING_CONFLICT");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FR003_ReschedulesSameMissionRebooksAndNotifiesOnce(bool admin)
    {
        var s = await SeedAsync();
        // Một booking của Mission này chồng lịch mới; booking khác chạm cả hai đầu nhưng không giao nhau.
        var boundary = admin ? s.Start : s.Start.AddHours(-2);
        await AddBookingAsync(s, false, boundary.AddHours(-1), boundary);
        await AddBookingAsync(s, true, s.End, s.End.AddHours(1));
        var role = admin ? UserRoles.SystemAdmin : UserRoles.Manager;
        var caller = admin ? await s.World.AddUserAsync(role, inScope: false) : s.World.ManagerId;
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = Client(factory, caller, role);
        var before = await s.World.LoadMissionAsync(s.Id);
        var targets = await TargetIdsAsync(s);
        var notices = await NoticeIdsAsync(s);
        var start = admin ? s.Start : s.Start.AddHours(-2);
        var pair = Window(start, s.End);
        if (admin)
            foreach (var key in pair.Keys.ToArray())
                pair[key] = ((string)pair[key]!).Replace("Z", "+00:00");

        using var response = await client.PutAsJsonAsync(Route(s.Id), pair);
        var data = await AssertSuccessAsync(response);
        Assert.Equal(s.Id, data.GetProperty("id").GetGuid());
        Assert.Equal(s.Assessment, data.GetProperty("preMissionAssessmentId").GetGuid());
        Assert.Equal("PendingAcceptance", data.GetProperty("status").GetString());
        AssertUtc(data, "plannedStart", start);
        AssertUtc(data, "plannedEnd", s.End);
        AssertUtc(data, "confirmationDeadline", start);

        await AssertRebookedAsync(s, before, start);
        (await TargetIdsAsync(s)).Should().Equal(targets);
        var newNotices = await s.World.Read(db => db.Notifications.AsNoTracking()
            .Where(n => n.ReferenceId == s.Id && !notices.Contains(n.Id)).Select(n => n.UserId).ToListAsync());
        newNotices.Should().BeEquivalentTo(s.Roster.Select(p => p.UserId));
        (await s.World.NotificationsWithoutPushAsync(s.Id)).Should().BeEmpty();
        await RejectWithoutChangesAsync(s, client, pair, HttpStatusCode.Conflict, "INVALID_MISSION_STATE");
    }

    [Fact]
    public async Task FR003_EndBoundaryAndExpiryAfterStartButBeforeEndAreAllowed()
    {
        var s = await SeedAsync();
        var end = s.End.AddHours(2);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = Client(factory, s.World.ManagerId, UserRoles.Manager);
        using var response = await client.PutAsJsonAsync(Route(s.Id), Window(s.Start, end));

        var data = await AssertSuccessAsync(response);
        AssertUtc(data, "plannedEnd", end);
        (await s.World.BookingsAsync(s.Id)).Where(b => b.Status == ResourceBookingStatus.Active)
            .Should().HaveCount(s.Roster.Count + 1).And.OnlyContain(b => b.EndAt == end);
    }

    [Fact]
    public async Task FR003_ConfirmationDeadlineUsesDispatchDefaultWhenItIsEarlier()
    {
        var s = await SeedAsync(hoursAhead: 30);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = Client(factory, s.World.ManagerId, UserRoles.Manager);
        var before = DateTimeOffset.UtcNow;
        using var response = await client.PutAsJsonAsync(Route(s.Id), Window(s.Start, s.End));

        var data = await AssertSuccessAsync(response);
        var deadline = data.GetProperty("confirmationDeadline").GetDateTimeOffset();
        deadline.Offset.Should().Be(TimeSpan.Zero);
        deadline.Should().BeOnOrAfter(before.AddHours(24).AddMilliseconds(-10))
            .And.BeOnOrBefore(DateTimeOffset.UtcNow.AddHours(24));
        (await s.World.LoadMissionAsync(s.Id)).ConfirmationDeadline.Should().BeCloseTo(deadline.UtcDateTime, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task FR003_ConcurrentReschedulesForOneUavOnlyBookOneMission()
    {
        var first = await SeedAsync(oldWindowOffset: -75);
        var second = await SeedAsync(world: first.World, sharedDrone: first.Drone, oldWindowOffset: -45, startAt: first.Start);
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = Client(factory, first.World.ManagerId, UserRoles.Manager);
        var oldFirst = await SnapshotAsync(first);
        var oldSecond = await SnapshotAsync(second);
        var pair = Window(first.Start, first.End);
        var responses = await Task.WhenAll(client.PutAsJsonAsync(Route(first.Id), pair), client.PutAsJsonAsync(Route(second.Id), pair));
        using var a = responses[0];
        using var b = responses[1];
        a.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Conflict);
        b.StatusCode.Should().Be(a.StatusCode == HttpStatusCode.OK ? HttpStatusCode.Conflict : HttpStatusCode.OK);
        var firstWon = a.StatusCode == HttpStatusCode.OK;
        await AssertErrorAsync(firstWon ? b : a, HttpStatusCode.Conflict, "RESOURCE_BOOKING_CONFLICT");
        (await SnapshotAsync(firstWon ? second : first)).Should().Be(firstWon ? oldSecond : oldFirst);
    }

    [Theory]
    [InlineData("anonymous", HttpStatusCode.Unauthorized)]
    [InlineData("wrong-role", HttpStatusCode.Forbidden)]
    [InlineData("outside", HttpStatusCode.Forbidden)]
    [InlineData("missing", HttpStatusCode.NotFound)]
    public async Task FR003_HC01_RejectsUnauthorizedOrMissingMission(string kind, HttpStatusCode expected)
    {
        var s = await SeedAsync();
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = kind switch
        {
            "anonymous" => factory.CreateClient(),
            "wrong-role" => Client(factory, s.Roster[0].UserId, UserRoles.Inspector),
            "outside" => Client(factory, await s.World.AddUserAsync(UserRoles.Manager, inScope: false), UserRoles.Manager),
            _ => Client(factory, s.World.ManagerId, UserRoles.Manager)
        };
        var old = await SnapshotAsync(s);
        using var response = await client.PutAsJsonAsync(Route(kind == "missing" ? Guid.NewGuid() : s.Id), Window(s.Start, s.End));

        (await SnapshotAsync(s)).Should().Be(old);
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task FR003_LegacyInformationEditDoesNotReschedule()
    {
        var s = await SeedAsync();
        using var factory = new ApiFactory(pg.ConnectionString);
        using var client = Client(factory, s.World.ManagerId, UserRoles.Manager);
        var old = await SnapshotAsync(s);
        using var response = await client.PutAsJsonAsync(Route(s.Id), new
        {
            title = "Tên đã chỉnh", routeData = "{}", assignedToUserId = s.Roster[0].UserId,
            droneCode = (await s.World.DroneAsync(s.Drone)).UavCode, status = "Completed", description = "Mô tả mới"
        });

        var data = await AssertSuccessAsync(response);
        Assert.Equal("Tên đã chỉnh", data.GetProperty("title").GetString());
        Assert.Equal("Postponed", data.GetProperty("status").GetString());
        (await SnapshotAsync(s)).Should().Be(old);
    }

    private async Task<Scenario> SeedAsync(
        MissionStatus status = MissionStatus.Postponed, bool started = false, int hoursAhead = 4,
        MissionWorld? world = null, Guid? sharedDrone = null, int oldWindowOffset = 0, DateTime? startAt = null)
    {
        world ??= await MissionWorld.CreateAsync(pg);
        var pilot = await world.AddUserAsync();
        var roster = await world.WithAllRolesAsync([new MissionPersonnelAssignmentRequest(pilot, "INSPECTOR", true)]);
        var drone = sharedDrone ?? await world.AddDroneAsync();
        var now = DateTime.UtcNow;
        var start = startAt ?? now.Date.AddHours(now.Hour + hoursAhead);
        var end = start.AddHours(1);
        var assessmentId = await world.AddAssessmentAsync(start.AddHours(-2), end.AddHours(2), roster.Select(p => p.UserId), [drone]);
        var mission = NewMission(world, start.AddMinutes(15 + oldWindowOffset), start.AddMinutes(30 + oldWindowOffset));
        mission.Status = status;
        mission.PreMissionAssessmentId = assessmentId;
        mission.UavId = drone;
        mission.ConfirmationDeadline = start.AddMinutes(-15);
        mission.StartedAt = started ? start.AddHours(-5) : null;
        var s = new Scenario(world, mission.Id, assessmentId, drone, start, end, roster);
        await SeedRecordsAsync(s, mission);
        return s;
    }

    private static Task SeedRecordsAsync(Scenario s, Mission mission) => s.World.Write(async db =>
    {
        var assessment = await db.PreMissionAssessments.SingleAsync(a => a.Id == s.Assessment);
        // MF01 đã dùng cho Mission này; chỉ xét hiệu lực khi dời lịch, không yêu cầu hồ sơ trở về Ready.
        assessment.Status = PreMissionAssessmentStatus.Completed;
        assessment.ValidUntil = s.Start.AddMinutes(30);
        db.Missions.Add(mission);
        db.MissionTargets.Add(new MissionTarget { MissionId = s.Id, TowerId = s.World.TowerIds[0], Sequence = 1 });
        foreach (var p in s.Roster)
        {
            db.MissionAssignments.Add(new MissionAssignment
            {
                MissionId = s.Id, AssignedById = s.World.ManagerId, UserId = p.UserId, AssignmentRole = p.Role,
                IsRequired = p.IsRequired, ResponseStatus = p == s.Roster[0]
                    ? MissionAssignmentResponse.Postponed : MissionAssignmentResponse.Accepted,
                RespondedAt = s.Start.AddHours(-3), ResponseReason = "Lịch cũ"
            });
            db.ResourceBookings.Add(Booking(mission, p.UserId, null));
        }
        db.ResourceBookings.Add(Booking(mission, null, s.Drone));
    });

    private static Task ChangeAssessmentAsync(Scenario s, string problem) => s.World.Write(async db =>
    {
        if (problem is "early" or "late") return;
        var assessment = await db.PreMissionAssessments.SingleAsync(a => a.Id == s.Assessment);
        if (problem == "unlinked")
        {
            (await db.Missions.SingleAsync(m => m.Id == s.Id)).PreMissionAssessmentId = null;
            return;
        }
        assessment.ValidUntil = problem switch
        {
            "no-expiry" => null,
            "expired" => DateTime.UtcNow.AddMinutes(-5),
            "expires-before-new-start" => s.Start.AddMinutes(-15),
            _ => s.Start
        };
    });

    private static Task AddBookingAsync(Scenario s, bool drone, DateTime start, DateTime end) => s.World.Write(db =>
    {
        var other = NewMission(s.World, start, end);
        other.Status = MissionStatus.PendingAcceptance;
        db.Missions.Add(other);
        db.ResourceBookings.Add(Booking(other, drone ? null : s.Roster[0].UserId, drone ? s.Drone : null));
        return Task.CompletedTask;
    });

    private static Mission NewMission(MissionWorld world, DateTime start, DateTime end) => new()
    {
        MissionCode = $"MS-FR003-{Guid.NewGuid():N}"[..24], Title = "FR-003",
        ManagerId = world.ManagerId, RegionId = world.RegionId, PlannedStart = start, PlannedEnd = end
    };

    private static ResourceBooking Booking(Mission m, Guid? user, Guid? drone) => new()
    {
        MissionId = m.Id, UserId = user, DroneId = drone, StartAt = m.PlannedStart!.Value, EndAt = m.PlannedEnd!.Value
    };

    private static async Task AssertRebookedAsync(Scenario s, Mission before, DateTime start)
    {
        var actual = await s.World.LoadMissionAsync(s.Id);
        actual.Status.Should().Be(MissionStatus.PendingAcceptance);
        actual.PreMissionAssessmentId.Should().Be(before.PreMissionAssessmentId);
        actual.RegionId.Should().Be(before.RegionId);
        actual.ProjectId.Should().Be(before.ProjectId);
        actual.UavId.Should().Be(s.Drone);
        actual.StartedAt.Should().BeNull();
        actual.PlannedStart.Should().Be(start);
        actual.PlannedEnd.Should().Be(s.End);
        actual.ConfirmationDeadline.Should().Be(start);
        actual.ActiveAssignments().Select(a => (a.Id, a.UserId, a.AssignmentRole, a.IsRequired))
            .Should().BeEquivalentTo(before.ActiveAssignments().Select(a => (a.Id, a.UserId, a.AssignmentRole, a.IsRequired)));
        actual.ActiveAssignments().Should().OnlyContain(a => a.ResponseStatus == MissionAssignmentResponse.Pending
            && a.RespondedAt == null && a.ResponseReason == null);
        var active = (await s.World.BookingsAsync(s.Id)).Where(b => b.Status == ResourceBookingStatus.Active).ToArray();
        active.Should().HaveCount(s.Roster.Count + 1).And.OnlyContain(b => b.StartAt == start && b.EndAt == s.End);
        active.Where(b => b.UserId.HasValue).Select(b => b.UserId!.Value).Should().BeEquivalentTo(s.Roster.Select(p => p.UserId));
        active.Where(b => b.DroneId.HasValue).Select(b => b.DroneId!.Value).Should().Equal(s.Drone);
    }

    private static async Task RejectWithoutChangesAsync(
        Scenario s, HttpClient client, object body, HttpStatusCode status, string error)
    {
        var old = await SnapshotAsync(s);
        using var response = await client.PutAsJsonAsync(Route(s.Id), body);
        (await SnapshotAsync(s)).Should().Be(old);
        await AssertErrorAsync(response, status, error);
    }

    private static async Task<string> SnapshotAsync(Scenario s)
    {
        var m = await s.World.LoadMissionAsync(s.Id);
        return JsonSerializer.Serialize(new
        {
            m.Status, m.PlannedStart, m.PlannedEnd, m.ConfirmationDeadline, m.StartedAt, m.AcceptedAt,
            m.PostponedAt, m.PostponeReason, m.UavId, m.PreMissionAssessmentId,
            Assignments = m.Assignments.OrderBy(a => a.Id).Select(a => new
            {
                a.Id, a.UserId, a.Status, a.AssignmentRole, a.ResponseStatus, a.RespondedAt, a.ResponseReason
            }),
            Bookings = (await s.World.BookingsAsync(s.Id)).OrderBy(b => b.Id)
                .Select(b => new { b.Id, b.UserId, b.DroneId, b.StartAt, b.EndAt, b.Status }),
            Notices = await NoticeIdsAsync(s),
            NoticesWithoutOutbox = (await s.World.NotificationsWithoutPushAsync(s.Id)).Order().ToArray()
        });
    }

    private static Task<List<Guid>> NoticeIdsAsync(Scenario s) => s.World.Read(db => db.Notifications.AsNoTracking()
        .Where(n => n.ReferenceId == s.Id).Select(n => n.Id).OrderBy(id => id).ToListAsync());

    private static Task<List<Guid>> TargetIdsAsync(Scenario s) => s.World.Read(db => db.MissionTargets.AsNoTracking()
        .Where(t => t.MissionId == s.Id).Select(t => t.TowerId).OrderBy(id => id).ToListAsync());

    private static Dictionary<string, object?> Window(DateTime start, DateTime end) =>
        new() { ["plannedStart"] = start.ToString("O"), ["plannedEnd"] = end.ToString("O") };

    private static Dictionary<string, object?> InvalidPayload(string shape, Dictionary<string, object?> body, DateTime start)
    {
        switch (shape)
        {
            case "start-only": body.Remove("plannedEnd"); break;
            case "end-only": body.Remove("plannedStart"); break;
            case "null-start": body["plannedStart"] = null; break;
            case "null-end": body["plannedEnd"] = null; break;
            case "mixed": body["title"] = "Không trộn sửa thông tin"; break;
            case "unknown": body["unexpected"] = true; break;
            case "invalid": body["plannedStart"] = "not-a-date"; break;
            case "no-offset": body["plannedStart"] = start.ToString("O").TrimEnd('Z'); break;
            case "nonzero-offset": body["plannedStart"] = new DateTimeOffset(start).ToOffset(TimeSpan.FromHours(7)).ToString("O"); break;
            case "past": body["plannedStart"] = start.AddDays(-1).ToString("O"); break;
            case "equal": body["plannedEnd"] = body["plannedStart"]; break;
            case "reverse": body["plannedEnd"] = start.AddMinutes(-1).ToString("O"); break;
            default: throw new ArgumentOutOfRangeException(nameof(shape));
        }
        return body;
    }

    private static string Route(Guid id) => $"/api/v1/missions/{id}";

    private static async Task<JsonElement> AssertSuccessAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, "body: {0}", json);
        var body = JsonSerializer.Deserialize<JsonElement>(json);
        Assert.True(body.GetProperty("success").GetBoolean());
        return body.GetProperty("data");
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string error)
    {
        var json = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, "body: {0}", json);
        var body = JsonSerializer.Deserialize<JsonElement>(json);
        body.TryGetProperty("errorCode", out var code).Should().BeTrue("API must return ApiResponse.errorCode: {0}", json);
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.Equal(error, code.GetString());
    }

    private static void AssertUtc(JsonElement data, string key, DateTime expected)
    {
        var value = data.GetProperty(key);
        var text = value.GetString()!;
        (text.EndsWith('Z') || text.EndsWith("+00:00", StringComparison.Ordinal)).Should().BeTrue();
        Assert.Equal(new DateTimeOffset(expected), value.GetDateTimeOffset());
    }

    private static HttpClient Client(ApiFactory factory, Guid user, string role)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Be101World.Token(user, role));
        return client;
    }

    private sealed record Scenario(
        MissionWorld World, Guid Id, Guid Assessment, Guid Drone, DateTime Start, DateTime End,
        IReadOnlyList<MissionPersonnelAssignmentRequest> Roster);

    private sealed class ApiFactory(string connection) : WebApplicationFactory<MissionController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connection,
                ["Jwt:SecretKey"] = Be101ApiFactory.JwtSecret,
                ["Jwt:Issuer"] = Be101ApiFactory.JwtIssuer,
                ["Jwt:Audience"] = Be101ApiFactory.JwtAudience,
                ["RunMigrations"] = "false"
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }
}

using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.API.Hubs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-205 Gate 5 Integration Tests (OperationsService HTTP + JWT + PostgreSQL/PostGIS thật):
/// - FR-002 (Q1): Mở rộng GET /api/v1/inspections/mission/{missionId} trả đủ mọi media + trường trạng thái AI/Review V3
/// - FR-006 (FR-008): POST /api/v1/missions/{id}/complete (chặn 0 media, chặn toàn Failed+Pending, cho qua khi >=1 Clean hoặc AI Completed)
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class Be205MissionCompleteAndMediaListGate5Tests : IDisposable
{
    private const string JwtSecret = "be205-gate5-signing-key-0123456789-abcdef";
    private const string JwtIssuer = "UavPms";
    private const string JwtAudience = "UavPmsClient";

    private readonly PostgresFixture _pg;
    private OpsPostgresApiFactory? _factory;

    public Be205MissionCompleteAndMediaListGate5Tests(PostgresFixture pg) => _pg = pg;

    public void Dispose() => _factory?.Dispose();

    private OpsPostgresApiFactory Factory => _factory ??= new OpsPostgresApiFactory(_pg.ConnectionString);

    private HttpClient AnonymousClient() =>
        Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private HttpClient Client(Guid userId, params string[] roles)
    {
        var client = AnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(userId, roles));
        return client;
    }

    private static string CreateToken(Guid userId, params string[] roles)
    {
        var claims = new List<Claim> { new("sub", userId.ToString()) };
        claims.AddRange(roles.Select(r => new Claim("role", r)));
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSecret)), SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(JwtIssuer, JwtAudience, claims, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(30), credentials);
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    private sealed class OpsPostgresApiFactory : WebApplicationFactory<TelemetryHub>
    {
        private readonly string _connectionString;

        public OpsPostgresApiFactory(string connectionString) => _connectionString = connectionString;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _connectionString,
                ["Jwt:SecretKey"] = JwtSecret,
                ["Jwt:Issuer"] = JwtIssuer,
                ["Jwt:Audience"] = JwtAudience,
                ["Mqtt:Enabled"] = "false",
                ["RunMigrations"] = "false"
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }

    private sealed class World
    {
        public Guid RegionId, TowerId, ProjectId;
        public Guid ManagerId, InspectorId, AnalystId, OutsiderAnalystId;
    }

    private async Task<World> SeedBaseAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var w = new World();
        await using var db = _pg.CreateContext();

        var region = new Region { Code = $"R205O-{tag}", Name = "Region Ops 205", Type = "Province" };
        var otherRegion = new Region { Code = $"R205X-{tag}", Name = "Other Region", Type = "Province" };
        db.Regions.AddRange(region, otherRegion);
        await db.SaveChangesAsync();

        foreach (var roleName in new[] { UserRoles.Manager, UserRoles.Inspector, UserRoles.Analyst })
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Roles" ("RoleName", "Description")
                VALUES ({roleName}, {roleName})
                ON CONFLICT ("RoleName") DO NOTHING
                """);
        }

        async Task<Guid> SeedUserAsync(string key, string roleName, Guid scopeRegionId)
        {
            var userId = Guid.NewGuid();
            var email = $"{key}-{tag}@be205ops.test";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Users" ("Id", "FullName", "Email", "Phone", "Status", "IsEmailVerified", "PasswordHash", "CreatedAt", "IsDeleted")
                VALUES ({userId}, {key + " " + tag}, {email}, '', 'Active', true, 'x', now(), false)
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "UserRoles" ("UserId", "RoleId", "AssignedAt")
                SELECT {userId}, r."Id", now() FROM "Roles" r WHERE r."RoleName" = {roleName}
                ON CONFLICT DO NOTHING
                """);
            db.UserGeographicScopes.Add(new UserGeographicScope { UserId = userId, RegionId = scopeRegionId });
            return userId;
        }

        w.RegionId = region.Id;
        w.ManagerId = await SeedUserAsync("mgr", UserRoles.Manager, region.Id);
        w.InspectorId = await SeedUserAsync("insp", UserRoles.Inspector, region.Id);
        w.AnalystId = await SeedUserAsync("ana", UserRoles.Analyst, region.Id);
        w.OutsiderAnalystId = await SeedUserAsync("out", UserRoles.Analyst, otherRegion.Id);

        var project = new InspectionProject
        {
            ProjectCode = $"PO205-{tag}",
            Name = $"Project {tag}",
            RegionId = region.Id,
            ManagerId = w.ManagerId,
            Status = InspectionProjectStatus.Active,
            StartDate = DateTime.UtcNow.AddDays(-2),
            EndDate = DateTime.UtcNow.AddDays(30)
        };
        var tower = new Tower { RegionId = region.Id, TowerCode = $"TO205-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.7, 10.77) { SRID = 4326 } };
        db.AddRange(project, tower);
        await db.SaveChangesAsync();

        w.ProjectId = project.Id;
        w.TowerId = tower.Id;
        return w;
    }

    private async Task<Guid> SeedInProgressMissionAsync(World w, string suffix)
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        await using var db = _pg.CreateContext();
        var mission = new Mission
        {
            MissionCode = $"MS-{suffix}-{tag}",
            Title = $"Mission {suffix}",
            ProjectId = w.ProjectId,
            RegionId = w.RegionId,
            ManagerId = w.ManagerId,
            Status = MissionStatus.InProgress,
            StartedAt = DateTime.UtcNow.AddHours(-1)
        };
        db.Missions.Add(mission);
        await db.SaveChangesAsync();
        db.MissionAssignments.AddRange(
            new MissionAssignment { MissionId = mission.Id, UserId = w.InspectorId, AssignmentRole = MissionAssignment.InspectorRole, Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted, AssignedById = w.ManagerId },
            new MissionAssignment { MissionId = mission.Id, UserId = w.AnalystId, AssignmentRole = MissionAssignment.AnalystRole, Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted, AssignedById = w.ManagerId });
        db.MissionTargets.Add(new MissionTarget { MissionId = mission.Id, TowerId = w.TowerId, Sequence = 1, InspectionStatus = MissionTargetInspectionStatus.Inspected });
        await db.SaveChangesAsync();
        return mission.Id;
    }

    [Fact]
    public async Task FR002_GetInspectionsByMission_ReturnsZeroDefectAndChildFrameWithV3StateFields()
    {
        if (!_pg.Available) return;
        var w = await SeedBaseAsync();
        var missionId = await SeedInProgressMissionAsync(w, "MEDIA");
        Guid videoId, frameId;

        await using (var db = _pg.CreateContext())
        {
            var video = new InspectionMedia
            {
                MissionId = missionId,
                TowerId = w.TowerId,
                MediaType = "Video",
                Source = InspectionMedia.SourceUavFlight,
                FileUrl = "uav-media/vid205.mp4",
                ValidationStatus = "Failed",
                DurationSeconds = 45,
                CapturedAt = DateTime.UtcNow.AddMinutes(-10)
            };
            db.InspectionMedia.Add(video);
            await db.SaveChangesAsync();
            videoId = video.Id;

            var frame = new InspectionMedia
            {
                MissionId = missionId,
                TowerId = w.TowerId,
                MediaType = "Image",
                Source = InspectionMedia.SourceManualFrame,
                FileUrl = "uav-media/frame205.jpg",
                ValidationStatus = "Skipped",
                CapturedAt = DateTime.UtcNow.AddMinutes(-5)
            };
            db.InspectionMedia.Add(frame);
            await db.SaveChangesAsync();
            frameId = frame.Id;

            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "InspectionMedia"
                SET "AiProcessingStatus" = 'Failed', "ReviewStatus" = 'Clean', "ReviewedById" = {w.AnalystId}, "ReviewedAt" = now()
                WHERE "Id" = {videoId}
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "InspectionMedia"
                SET "AiProcessingStatus" = 'Skipped', "ReviewStatus" = 'Pending', "ParentMediaId" = {videoId}, "TimestampSeconds" = 18.5
                WHERE "Id" = {frameId}
                """);
        }

        // 401 & 403
        (await AnonymousClient().GetAsync($"/api/v1/inspections/mission/{missionId}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await Client(w.OutsiderAnalystId, UserRoles.Analyst).GetAsync($"/api/v1/inspections/mission/{missionId}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var resp = await Client(w.AnalystId, UserRoles.Analyst).GetAsync($"/api/v1/inspections/mission/{missionId}");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var items = (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").EnumerateArray().ToList();
        items.Should().HaveCount(2);

        var frameItem = items.Single(x => x.GetProperty("id").GetGuid() == frameId);
        frameItem.GetProperty("source").GetString().Should().Be("ManualFrame");
        frameItem.GetProperty("aiProcessingStatus").GetString().Should().Be("Skipped");
        frameItem.GetProperty("reviewStatus").GetString().Should().Be("Pending");
        frameItem.GetProperty("parentMediaId").GetGuid().Should().Be(videoId);
        frameItem.GetProperty("timestampSeconds").GetDouble().Should().BeApproximately(18.5, 0.001);

        var videoItem = items.Single(x => x.GetProperty("id").GetGuid() == videoId);
        videoItem.GetProperty("aiProcessingStatus").GetString().Should().Be("Failed");
        videoItem.GetProperty("reviewStatus").GetString().Should().Be("Clean");
        videoItem.GetProperty("reviewedById").GetGuid().Should().Be(w.AnalystId);
        videoItem.GetProperty("reviewedAt").ValueKind.Should().NotBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task FR006_CompleteMission_EnforcesFr008MediaAndReviewRules()
    {
        if (!_pg.Available) return;
        var w = await SeedBaseAsync();
        var inspectorClient = Client(w.InspectorId, UserRoles.Inspector);
        var managerClient = Client(w.ManagerId, UserRoles.Manager);

        // Case 1: Mission 0 media -> chặn Complete (409 MISSION_COMPLETE_REQUIRES_MEDIA_OR_REVIEW), Cancel kèm lý do thành công
        var missionZeroMedia = await SeedInProgressMissionAsync(w, "ZERO");
        var zeroResp = await inspectorClient.PostAsync($"/api/v1/missions/{missionZeroMedia}/complete", null);
        zeroResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await zeroResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be("MISSION_COMPLETE_REQUIRES_MEDIA_OR_REVIEW");

        var cancelZero = await managerClient.PostAsJsonAsync($"/api/v1/missions/{missionZeroMedia}/cancel", new { reason = "UAV sự cố không thu được dữ liệu" });
        cancelZero.StatusCode.Should().Be(HttpStatusCode.OK);

        // Case 2: Mọi media đều AI Failed và chưa thẩm định (ReviewStatus = Pending) -> chặn Complete (409)
        var missionAllFailed = await SeedInProgressMissionAsync(w, "FAIL");
        Guid failedMediaId;
        await using (var db = _pg.CreateContext())
        {
            var m = new InspectionMedia
            {
                MissionId = missionAllFailed,
                TowerId = w.TowerId,
                MediaType = "Image",
                Source = InspectionMedia.SourceUavFlight,
                FileUrl = "uav-media/failed.jpg",
                ValidationStatus = "Failed"
            };
            db.InspectionMedia.Add(m);
            await db.SaveChangesAsync();
            failedMediaId = m.Id;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "InspectionMedia" SET "AiProcessingStatus" = 'Failed', "ReviewStatus" = 'Pending' WHERE "Id" = {failedMediaId}
                """);
        }

        var failedResp = await inspectorClient.PostAsync($"/api/v1/missions/{missionAllFailed}/complete", null);
        failedResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await failedResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be("MISSION_COMPLETE_REQUIRES_MEDIA_OR_REVIEW");

        // Case 3: Có 1 media được Analyst thẩm định Clean (ReviewStatus = Clean dù AI Failed) -> cho Complete (200 OK)
        await using (var db = _pg.CreateContext())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "InspectionMedia" SET "ReviewStatus" = 'Clean', "ReviewedById" = {w.AnalystId}, "ReviewedAt" = now() WHERE "Id" = {failedMediaId}
                """);
        }
        (await inspectorClient.PostAsync($"/api/v1/missions/{missionAllFailed}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Case 4: Có 1 media AI Completed (ReviewStatus vẫn Pending) -> cho Complete (200 OK)
        var missionAiCompleted = await SeedInProgressMissionAsync(w, "AICOMP");
        await using (var db = _pg.CreateContext())
        {
            var m = new InspectionMedia
            {
                MissionId = missionAiCompleted,
                TowerId = w.TowerId,
                MediaType = "Image",
                Source = InspectionMedia.SourceUavFlight,
                FileUrl = "uav-media/completed.jpg",
                ValidationStatus = "Completed"
            };
            db.InspectionMedia.Add(m);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "InspectionMedia" SET "AiProcessingStatus" = 'Completed', "ReviewStatus" = 'Pending' WHERE "Id" = {m.Id}
                """);
        }
        (await inspectorClient.PostAsync($"/api/v1/missions/{missionAiCompleted}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }
}

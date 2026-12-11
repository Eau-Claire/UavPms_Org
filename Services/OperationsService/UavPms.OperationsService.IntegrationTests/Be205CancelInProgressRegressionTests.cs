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
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-205 FIX (L9): Kiểm chứng luồng hủy nhiệm vụ đang thực hiện (InProgress -> Cancelled):
/// - Thiếu / rỗng lý do -> 400 CANCEL_REASON_REQUIRED
/// - RBAC &amp; scope: Inspector / Analyst / Technician / Manager ngoài vùng -> 403
/// - Hủy thành công trả UAV về Idle, hủy ResourceBookings, và nhả cột dự án (hết TOWER_LOCKED_IN_PROJECT, dispatch được mission mới).
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class Be205CancelInProgressRegressionTests : IDisposable
{
    private const string JwtSecret = "be205-fix-l9-signing-key-0123456789-abcdef";
    private const string JwtIssuer = "UavPms";
    private const string JwtAudience = "UavPmsClient";

    private readonly PostgresFixture _pg;
    private OpsPostgresApiFactory? _factory;

    public Be205CancelInProgressRegressionTests(PostgresFixture pg) => _pg = pg;

    public void Dispose() => _factory?.Dispose();

    private OpsPostgresApiFactory Factory => _factory ??= new OpsPostgresApiFactory(_pg.ConnectionString);

    private HttpClient Client(Guid userId, string role)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var claims = new List<Claim> { new("sub", userId.ToString()), new("role", role) };
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSecret)), SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(JwtIssuer, JwtAudience, claims, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(30), credentials);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
        return client;
    }

    private sealed class OpsPostgresApiFactory : WebApplicationFactory<DronesController>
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
                ["RunMigrations"] = "false"
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }

    [Fact]
    public async Task InProgressCancel_EnforcesReasonAndRbac_AndReleasesUavBookingsAndProjectTower()
    {
        if (!_pg.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        Guid regionAId, regionBId, managerAId, managerBId, inspectorId, analystId, technicianId, uavId, towerId, projectId;
        Guid assessment1Id, assessment2Id;

        await using (var db = _pg.CreateContext())
        {
            var regionA = new Region { Code = $"RL9A-{tag}", Name = "Region L9 A", Type = "Province" };
            var regionB = new Region { Code = $"RL9B-{tag}", Name = "Region L9 B", Type = "Province" };
            db.Regions.AddRange(regionA, regionB);
            await db.SaveChangesAsync();
            regionAId = regionA.Id;
            regionBId = regionB.Id;

            foreach (var roleName in new[] { UserRoles.Manager, UserRoles.Inspector, UserRoles.Analyst, UserRoles.Technician })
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
                var email = $"{key}-{tag}@be205l9.test";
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

            managerAId = await SeedUserAsync("mgrA", UserRoles.Manager, regionAId);
            managerBId = await SeedUserAsync("mgrB", UserRoles.Manager, regionBId);
            inspectorId = await SeedUserAsync("insp", UserRoles.Inspector, regionAId);
            analystId = await SeedUserAsync("ana", UserRoles.Analyst, regionAId);
            technicianId = await SeedUserAsync("tech", UserRoles.Technician, regionAId);

            var line = new TransmissionLine { RegionId = regionAId, LineCode = $"LNL9-{tag}", Name = $"Line {tag}", VoltageKv = 110, IsActive = true };
            db.TransmissionLines.Add(line);
            await db.SaveChangesAsync();

            var tower = new Tower
            {
                RegionId = regionAId,
                TransmissionLineId = line.Id,
                TowerCode = $"TL9-{tag}",
                TowerType = "Cột thép",
                SequenceOrder = 1,
                IsActive = true,
                Geom = new Point(106.7, 10.77) { SRID = 4326 }
            };
            var uav = new Uav
            {
                UavCode = $"UAVL9-{tag}",
                Name = "Drone L9",
                Model = "M300",
                SerialNumber = $"SNL9-{tag}",
                AssignedRegionId = regionAId,
                TechnicalHealth = TechnicalHealth.Healthy,
                OperationalStatus = DroneOperationalStatus.Available,
                FlightStatus = DroneStatus.Idle
            };
            var project = new InspectionProject
            {
                ProjectCode = $"PRJL9-{tag}",
                Name = $"Project L9 {tag}",
                RegionId = regionAId,
                ManagerId = managerAId,
                Status = InspectionProjectStatus.Active,
                StartDate = DateTime.UtcNow.AddHours(-2),
                EndDate = DateTime.UtcNow.AddDays(10)
            };
            db.AddRange(tower, uav, project);
            await db.SaveChangesAsync();

            towerId = tower.Id;
            uavId = uav.Id;
            projectId = project.Id;

            db.InspectionProjectTowers.Add(new InspectionProjectTower
            {
                ProjectId = projectId,
                TowerId = towerId
            });

            PreMissionAssessment BuildReadyAssessment(DateTime start, DateTime end)
            {
                var assessment = new PreMissionAssessment
                {
                    Id = Guid.NewGuid(),
                    ManagerId = managerAId,
                    RegionId = regionAId,
                    ProjectId = projectId,
                    PlannedStart = start,
                    PlannedEnd = end,
                    ProposedBoundary = new Polygon(new LinearRing(new[]
                    {
                        new Coordinate(106.69, 10.76), new Coordinate(106.71, 10.76),
                        new Coordinate(106.71, 10.78), new Coordinate(106.69, 10.76)
                    })) { SRID = 4326 },
                    Status = PreMissionAssessmentStatus.Ready,
                    SiteFeasibilityStatus = ReadinessCheckStatus.Passed,
                    OverallTechnicalHealth = TechnicalHealth.Healthy,
                    EvaluationPolicyVersion = "v2.2",
                    ValidUntil = DateTime.UtcNow.AddHours(6)
                };
                assessment.Towers.Add(new PreMissionAssessmentTower { AssessmentId = assessment.Id, TowerId = towerId, Sequence = 1 });
                foreach (var uid in new[] { inspectorId, analystId, technicianId })
                {
                    assessment.PersonnelCandidates.Add(new PreMissionAssessmentPersonnel
                    {
                        AssessmentId = assessment.Id,
                        UserId = uid,
                        SnapshotAt = DateTime.UtcNow,
                        EligibilityStatus = ResourceEligibilityStatus.Eligible,
                        AvailabilityStatus = ResourceAvailabilityStatus.Available
                    });
                }
                assessment.DroneCandidates.Add(new PreMissionAssessmentDrone
                {
                    AssessmentId = assessment.Id,
                    DroneId = uavId,
                    SnapshotAt = DateTime.UtcNow,
                    TechnicalHealth = TechnicalHealth.Healthy,
                    OperationalAvailabilityStatus = ResourceAvailabilityStatus.Available,
                    TechnicalEligibilityStatus = ResourceEligibilityStatus.Eligible
                });
                return assessment;
            }

            var a1 = BuildReadyAssessment(DateTime.UtcNow.AddMinutes(5), DateTime.UtcNow.AddHours(3));
            var a2 = BuildReadyAssessment(DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(3));
            db.PreMissionAssessments.AddRange(a1, a2);
            await db.SaveChangesAsync();
            assessment1Id = a1.Id;
            assessment2Id = a2.Id;
        }

        var managerAClient = Client(managerAId, UserRoles.Manager);
        var managerBClient = Client(managerBId, UserRoles.Manager);
        var inspectorClient = Client(inspectorId, UserRoles.Inspector);
        var analystClient = Client(analystId, UserRoles.Analyst);
        var technicianClient = Client(technicianId, UserRoles.Technician);

        async Task<Guid> CreateMissionAsync(Guid assessmentId, string title, bool saveAsDraft)
        {
            var resp = await managerAClient.PostAsJsonAsync($"/api/v1/pre-mission-assessments/{assessmentId}/create-mission", new
            {
                assessmentId,
                title,
                description = "L9 cancel in-progress verification",
                personnel = new[]
                {
                    new { userId = inspectorId, role = "INSPECTOR", isRequired = true },
                    new { userId = analystId, role = "ANALYST", isRequired = true },
                    new { userId = technicianId, role = "TECHNICIAN", isRequired = true }
                },
                droneIds = new[] { uavId },
                saveAsDraft
            });
            resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
            return (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }

        var m1Id = await CreateMissionAsync(assessment1Id, "M1 InProgress Cancel", saveAsDraft: false);
        (await Be101World.PostJsonAsync(managerAClient, $"/api/v1/missions/{m1Id}/dispatch", null)).EnsureSuccessStatusCode();
        var m2DraftId = await CreateMissionAsync(assessment2Id, "M2 Waiting Tower", saveAsDraft: true);

        // Chấp nhận đủ 3 vai trò, check-in tại cột T1 và bắt đầu bay -> InProgress (UAV Flying, T1 đang bị M1 giữ)
        (await inspectorClient.PostAsync($"/api/v1/missions/{m1Id}/assignments/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await analystClient.PostAsync($"/api/v1/missions/{m1Id}/assignments/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await technicianClient.PostAsync($"/api/v1/missions/{m1Id}/assignments/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await inspectorClient.PostAsJsonAsync($"/api/v1/missions/{m1Id}/check-in", new { latitude = 10.77, longitude = 106.70 })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await inspectorClient.PostAsync($"/api/v1/missions/{m1Id}/start", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Trước khi hủy M1, dispatch M2 cùng Project trên T1 phải bị chặn TOWER_LOCKED_IN_PROJECT
        var blockedDispatch = await managerAClient.PostAsync($"/api/v1/missions/{m2DraftId}/dispatch", null);
        blockedDispatch.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await blockedDispatch.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be(ConflictErrorCodes.TowerLockedInProject);

        // 1. InProgress thiếu / rỗng reason -> 400 CANCEL_REASON_REQUIRED
        var nullReasonResp = await managerAClient.PostAsync($"/api/v1/missions/{m1Id}/cancel", null);
        nullReasonResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await nullReasonResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be(MissionCodes.CancelReasonRequired);

        var blankReasonResp = await managerAClient.PostAsJsonAsync($"/api/v1/missions/{m1Id}/cancel", new { reason = "   " });
        blankReasonResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await blankReasonResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be(MissionCodes.CancelReasonRequired);

        // 2. Sai role (Inspector / Analyst / Technician) hoặc Manager ngoài vùng -> 403 Forbidden
        var validBody = new { reason = "UAV mat tin hieu GPS, khong thu duoc du lieu an toan" };
        (await inspectorClient.PostAsJsonAsync($"/api/v1/missions/{m1Id}/cancel", validBody)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await analystClient.PostAsJsonAsync($"/api/v1/missions/{m1Id}/cancel", validBody)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await technicianClient.PostAsJsonAsync($"/api/v1/missions/{m1Id}/cancel", validBody)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await managerBClient.PostAsJsonAsync($"/api/v1/missions/{m1Id}/cancel", validBody)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Manager đúng vùng hủy InProgress kèm lý do -> 200 OK, trả UAV Idle, hủy booking, nhả cột dự án
        var okCancel = await managerAClient.PostAsJsonAsync($"/api/v1/missions/{m1Id}/cancel", validBody);
        okCancel.StatusCode.Should().Be(HttpStatusCode.OK, await okCancel.Content.ReadAsStringAsync());

        await using (var db = _pg.CreateContext())
        {
            var m1 = await db.Missions.AsNoTracking().SingleAsync(m => m.Id == m1Id);
            m1.Status.Should().Be(MissionStatus.Cancelled);
            m1.EndedAt.Should().NotBeNull();

            var uav = await db.Uavs.AsNoTracking().SingleAsync(u => u.Id == uavId);
            uav.FlightStatus.Should().Be(DroneStatus.Idle);

            var bookings = await db.ResourceBookings.AsNoTracking().Where(b => b.MissionId == m1Id).ToListAsync();
            bookings.Should().NotBeEmpty();
            bookings.Should().OnlyContain(b => b.Status == ResourceBookingStatus.Cancelled);
        }

        // Cột T1 đã được nhả khỏi dự án: makeup-towers hiển thị T1 và dispatch M2 thành công
        var makeupResp = await managerAClient.GetAsync($"/api/v1/projects/{projectId}/makeup-towers?page=1&pageSize=10");
        makeupResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var makeupItems = (await makeupResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("items");
        makeupItems.EnumerateArray().Select(x => x.GetProperty("towerId").GetGuid()).Should().Contain(towerId);

        var releasedDispatch = await managerAClient.PostAsync($"/api/v1/missions/{m2DraftId}/dispatch", null);
        releasedDispatch.StatusCode.Should().Be(HttpStatusCode.OK, await releasedDispatch.Content.ReadAsStringAsync());
    }
}

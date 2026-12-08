using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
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
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-210 Gate 5 Integration Tests (OperationsService HTTP + JWT + PostgreSQL/PostGIS thật):
/// - FR-004: GET /api/v1/gis/infrastructure trả additive isEmergency trên GisAnomalyDto và GisAlertDto theo
///   AnomalySeverityRules.IsEmergency; alerts[] theo Q1 Option A (chỉ lỗi mở isEmergency=true, bỏ SeverityWeight >= 4 và HasEmergencyTicket);
///   giữ nguyên toàn bộ field cũ.
/// - FR-005 / HC-01: 401/403/404 chuẩn ApiResponse camelCase; SystemAdmin bỏ qua UserGeographicScopes.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Spec", "BE-REQ-210")]
public sealed class Be210EmergencyByCategoryGate5Tests : IDisposable
{
    private const string JwtSecret = "be210-gate5-signing-key-0123456789-abcdef";
    private const string JwtIssuer = "UavPms";
    private const string JwtAudience = "UavPmsClient";

    private readonly PostgresFixture _pg;
    private OpsPostgresApiFactory? _factory;

    public Be210EmergencyByCategoryGate5Tests(PostgresFixture pg) => _pg = pg;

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
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSecret)),
            SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(
            JwtIssuer, JwtAudience, claims,
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(30), credentials);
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
        public Guid WardAId, WardBId;
        public Guid ManagerId, AdminId;
        public Guid TowerAId, TowerBId;
        public Guid SpanAId;
        public int NormalHighWeightCatId, EmergencyLowWeightCatId, OtherNormalCatId;
    }

    private async Task<World> SeedWorldAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var w = new World();
        await using var db = _pg.CreateContext();

        var cityA = new Region { Id = Guid.NewGuid(), Code = $"C210A-{tag}", Name = $"City A {tag}", Type = RegionTypes.City, ParentId = null, IsActive = true };
        var cityB = new Region { Id = Guid.NewGuid(), Code = $"C210B-{tag}", Name = $"City B {tag}", Type = RegionTypes.City, ParentId = null, IsActive = true };
        db.Regions.AddRange(cityA, cityB);
        await db.SaveChangesAsync();

        var wardA = new Region { Id = Guid.NewGuid(), Code = $"W210A-{tag}", Name = $"Ward A {tag}", Type = RegionTypes.Ward, ParentId = cityA.Id, IsActive = true };
        var wardB = new Region { Id = Guid.NewGuid(), Code = $"W210B-{tag}", Name = $"Ward B {tag}", Type = RegionTypes.Ward, ParentId = cityB.Id, IsActive = true };
        db.Regions.AddRange(wardA, wardB);
        await db.SaveChangesAsync();

        foreach (var roleName in new[] { UserRoles.Manager, UserRoles.SystemAdmin })
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Roles" ("RoleName", "Description")
                VALUES ({roleName}, {roleName})
                ON CONFLICT ("RoleName") DO NOTHING
                """);
        }

        async Task<Guid> SeedUserAsync(string key, string roleName, Guid? scopeRegionId)
        {
            var userId = Guid.NewGuid();
            var email = $"{key}-{tag}@be210.test";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Users" ("Id", "FullName", "Email", "Phone", "Status", "IsEmailVerified", "PasswordHash", "CreatedAt", "IsDeleted")
                VALUES ({userId}, {key + " " + tag}, {email}, '', 'Active', true, 'x', now(), false)
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "UserRoles" ("UserId", "RoleId", "AssignedAt")
                SELECT {userId}, r."Id", now() FROM "Roles" r WHERE r."RoleName" = {roleName}
                ON CONFLICT DO NOTHING
                """);
            if (scopeRegionId.HasValue)
            {
                db.UserGeographicScopes.Add(new UserGeographicScope { UserId = userId, RegionId = scopeRegionId.Value });
            }
            return userId;
        }

        w.WardAId = wardA.Id;
        w.WardBId = wardB.Id;
        w.ManagerId = await SeedUserAsync("mgr", UserRoles.Manager, wardA.Id);
        w.AdminId = await SeedUserAsync("adm", UserRoles.SystemAdmin, null);

        var lineA = new TransmissionLine { Id = Guid.NewGuid(), RegionId = wardA.Id, LineCode = $"LA210-{tag}", Name = "Line A 210", VoltageKv = 110, IsActive = true };
        var lineB = new TransmissionLine { Id = Guid.NewGuid(), RegionId = wardB.Id, LineCode = $"LB210-{tag}", Name = "Line B 210", VoltageKv = 110, IsActive = true };
        db.TransmissionLines.AddRange(lineA, lineB);
        await db.SaveChangesAsync();

        var tA1 = new Tower { Id = Guid.NewGuid(), RegionId = wardA.Id, TransmissionLineId = lineA.Id, SequenceOrder = 1, TowerCode = $"TA1-{tag}", Geom = new Point(106.7000, 10.8000) { SRID = 4326 }, IsActive = true };
        var tA2 = new Tower { Id = Guid.NewGuid(), RegionId = wardA.Id, TransmissionLineId = lineA.Id, SequenceOrder = 2, TowerCode = $"TA2-{tag}", Geom = new Point(106.7200, 10.8200) { SRID = 4326 }, IsActive = true };
        var tB1 = new Tower { Id = Guid.NewGuid(), RegionId = wardB.Id, TransmissionLineId = lineB.Id, SequenceOrder = 1, TowerCode = $"TB1-{tag}", Geom = new Point(106.8000, 10.9000) { SRID = 4326 }, IsActive = true };
        db.Towers.AddRange(tA1, tA2, tB1);
        await db.SaveChangesAsync();

        var sA1 = new Span
        {
            Id = Guid.NewGuid(),
            TransmissionLineId = lineA.Id,
            FromTowerId = tA1.Id,
            ToTowerId = tA2.Id,
            SpanCode = $"{lineA.LineCode}:{tA1.TowerCode}-{tA2.TowerCode}",
            SequenceOrder = 1,
            Geom = new LineString(new[] { new Coordinate(106.7000, 10.8000), new Coordinate(106.7200, 10.8200) }) { SRID = 4326 },
            LengthMeters = 3100,
            IsActive = true
        };
        db.Spans.Add(sA1);

        var normalHighWeightCat = new DefectCategory { CategoryCode = $"N210-{tag}", CategoryName = "Tổ chim", SeverityWeight = 5.0, IsEmergencyClass = false };
        var emergLowWeightCat = new DefectCategory { CategoryCode = $"E210-{tag}", CategoryName = "Đứt sợi dây dẫn", SeverityWeight = 0.2, IsEmergencyClass = true };
        var otherCat = new DefectCategory { CategoryCode = $"O210-{tag}", CategoryName = "Khác", SeverityWeight = 0.6, IsEmergencyClass = false };
        db.DefectCategories.AddRange(normalHighWeightCat, emergLowWeightCat, otherCat);
        await db.SaveChangesAsync();

        w.TowerAId = tA1.Id;
        w.TowerBId = tB1.Id;
        w.SpanAId = sA1.Id;
        w.NormalHighWeightCatId = normalHighWeightCat.Id;
        w.EmergencyLowWeightCatId = emergLowWeightCat.Id;
        w.OtherNormalCatId = otherCat.Id;
        return w;
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue($"status {(int)response.StatusCode}: {content}");
        return JsonDocument.Parse(content);
    }

    [Fact]
    public async Task FR004_GisInfrastructure_ReturnsAdditiveIsEmergency_AndAlertsMatchOptionA()
    {
        if (!_pg.Available) return;
        var w = await SeedWorldAsync();
        Guid aiFalseHighWeightId, aiTrueLowWeightId, otherEmergId, normalWithEmergTicketId, resolvedEmergId;

        await using (var db = _pg.CreateContext())
        {
            var a1 = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeTower,
                TowerId = w.TowerAId,
                CategoryId = w.NormalHighWeightCatId,
                BoundingBox = "{}",
                ConfidenceScore = 0.85,
                ValidationStatus = DetectedAnomaly.StatusInReview
            };
            var a2 = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeSpan,
                SpanId = w.SpanAId,
                CategoryId = w.EmergencyLowWeightCatId,
                BoundingBox = "{}",
                ConfidenceScore = 0.90,
                ValidationStatus = DetectedAnomaly.StatusInReview
            };
            var a3 = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeTower,
                TowerId = w.TowerAId,
                CategoryId = w.OtherNormalCatId,
                Severity = DetectedAnomaly.SeverityEmergency,
                BoundingBox = "{}",
                ConfidenceScore = 1.0,
                ValidationStatus = DetectedAnomaly.StatusConfirmed
            };
            var a4 = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeTower,
                TowerId = w.TowerAId,
                CategoryId = w.OtherNormalCatId,
                BoundingBox = "{}",
                ConfidenceScore = 0.70,
                ValidationStatus = DetectedAnomaly.StatusConfirmed
            };
            var a5Resolved = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeTower,
                TowerId = w.TowerAId,
                CategoryId = w.EmergencyLowWeightCatId,
                BoundingBox = "{}",
                ConfidenceScore = 0.95,
                ValidationStatus = DetectedAnomaly.StatusResolved
            };
            db.DetectedAnomalies.AddRange(a1, a2, a3, a4, a5Resolved);
            db.MaintenanceTickets.Add(new MaintenanceTicket
            {
                Id = Guid.NewGuid(),
                TicketCode = $"MT210-{Guid.NewGuid():N}"[..12],
                AnomalyId = a4.Id,
                ManagerId = w.ManagerId,
                Status = TicketStatus.Open,
                Priority = TicketPriority.Emergency,
                Description = "Ticket khẩn cho lỗi thường"
            });
            await db.SaveChangesAsync();

            aiFalseHighWeightId = a1.Id;
            aiTrueLowWeightId = a2.Id;
            otherEmergId = a3.Id;
            normalWithEmergTicketId = a4.Id;
            resolvedEmergId = a5Resolved.Id;
        }

        using var client = Client(w.ManagerId, UserRoles.Manager);
        using var doc = await ReadJsonAsync(await client.GetAsync("/api/v1/gis/infrastructure"));
        var data = doc.RootElement.GetProperty("data");

        var anomalies = data.GetProperty("anomalies").EnumerateArray().ToList();
        var item1 = anomalies.Single(a => a.GetProperty("anomalyId").GetGuid() == aiFalseHighWeightId);
        item1.GetProperty("isEmergency").GetBoolean().Should().BeFalse();
        item1.GetProperty("targetAssetType").GetString().Should().Be("Tower");
        item1.GetProperty("anchorLatitude").GetDouble().Should().BeApproximately(10.8000, 1e-5);
        item1.GetProperty("anchorLongitude").GetDouble().Should().BeApproximately(106.7000, 1e-5);
        item1.TryGetProperty("severity", out _).Should().BeTrue();
        item1.TryGetProperty("towerCode", out _).Should().BeTrue();

        var item2 = anomalies.Single(a => a.GetProperty("anomalyId").GetGuid() == aiTrueLowWeightId);
        item2.GetProperty("isEmergency").GetBoolean().Should().BeTrue();
        item2.GetProperty("targetAssetType").GetString().Should().Be("Span");
        item2.GetProperty("spanId").GetGuid().Should().Be(w.SpanAId);

        var item3 = anomalies.Single(a => a.GetProperty("anomalyId").GetGuid() == otherEmergId);
        item3.GetProperty("isEmergency").GetBoolean().Should().BeTrue();

        var item4 = anomalies.Single(a => a.GetProperty("anomalyId").GetGuid() == normalWithEmergTicketId);
        item4.GetProperty("isEmergency").GetBoolean().Should().BeFalse();

        // Q1 Option A: alerts[] chỉ gồm lỗi mở có isEmergency == true (không chứa a1 SeverityWeight=5, a4 HasEmergencyTicket, hay a5 Resolved)
        var alerts = data.GetProperty("alerts").EnumerateArray().ToList();
        var alertIds = alerts.Select(a => a.GetProperty("anomalyId").GetGuid()).ToList();
        alertIds.Should().BeEquivalentTo(new[] { aiTrueLowWeightId, otherEmergId });
        alertIds.Should().NotContain(aiFalseHighWeightId);
        alertIds.Should().NotContain(normalWithEmergTicketId);
        alertIds.Should().NotContain(resolvedEmergId);

        foreach (var alert in alerts)
        {
            alert.GetProperty("isEmergency").GetBoolean().Should().BeTrue();
            alert.GetProperty("priority").GetString().Should().Be("Emergency");
            alert.TryGetProperty("anchorLatitude", out _).Should().BeTrue();
            alert.TryGetProperty("anchorLongitude", out _).Should().BeTrue();
            alert.TryGetProperty("title", out _).Should().BeTrue();
        }
    }

    [Fact]
    public async Task FR005_HC01_GisInfrastructure_AuthRbacScopeAndSystemAdmin()
    {
        if (!_pg.Available) return;
        var w = await SeedWorldAsync();
        Guid wardBAnomalyId;

        await using (var db = _pg.CreateContext())
        {
            var bAnomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeTower,
                TowerId = w.TowerBId,
                CategoryId = w.EmergencyLowWeightCatId,
                BoundingBox = "{}",
                ConfidenceScore = 0.9,
                ValidationStatus = DetectedAnomaly.StatusInReview
            };
            db.DetectedAnomalies.Add(bAnomaly);
            await db.SaveChangesAsync();
            wardBAnomalyId = bAnomaly.Id;
        }

        // 1. Thiếu JWT -> 401
        using var anon = AnonymousClient();
        var unauth = await anon.GetAsync("/api/v1/gis/infrastructure");
        unauth.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Manager vùng Ward A truy vấn Ward B -> 404 ApiResponse camelCase
        using var mgr = Client(w.ManagerId, UserRoles.Manager);
        var outOfScope = await mgr.GetAsync($"/api/v1/gis/infrastructure?administrativeAreaId={w.WardBId}");
        outOfScope.StatusCode.Should().Be(HttpStatusCode.NotFound);
        using (var errDoc = JsonDocument.Parse(await outOfScope.Content.ReadAsStringAsync()))
        {
            errDoc.RootElement.GetProperty("success").GetBoolean().Should().BeFalse();
        }

        // 3. SystemAdmin không cần UserGeographicScopes -> 200 OK đọc đủ vùng B
        using var admin = Client(w.AdminId, UserRoles.SystemAdmin);
        using var adminDoc = await ReadJsonAsync(await admin.GetAsync($"/api/v1/gis/infrastructure?administrativeAreaId={w.WardBId}"));
        var adminAnomalyIds = adminDoc.RootElement
            .GetProperty("data")
            .GetProperty("anomalies")
            .EnumerateArray()
            .Select(a => a.GetProperty("anomalyId").GetGuid())
            .ToList();
        adminAnomalyIds.Should().Contain(wardBAnomalyId);
    }
}

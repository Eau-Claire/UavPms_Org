using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.API.Hubs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-207 Gate 5 Integration Tests (OperationsService HTTP + JWT + PostgreSQL/PostGIS thật):
/// - FR-001: GisAnomalyDto &amp; GisAlertDto neo theo Tower XOR Span (giữ latitude/longitude = anchor)
/// - FR-002: GisSpanDto bổ sung openAnomalyCount &amp; maxSeverity (double?, null khi 0)
/// - FR-003: Lọc vùng giữ nguyên GeographicAccessFilter
/// - FR-004: 401/404 &amp; ProducesResponseType 200/400/401/403/404
/// - FR-005: RegionDto (GET /regions, GET /regions/{id}) bổ sung parentId &amp; type
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class Be207GisAssetAnchorGate5Tests : IDisposable
{
    private const string JwtSecret = "be207-gate5-signing-key-0123456789-abcdef";
    private const string JwtIssuer = "UavPms";
    private const string JwtAudience = "UavPmsClient";

    private readonly PostgresFixture _pg;
    private OpsPostgresApiFactory? _factory;

    public Be207GisAssetAnchorGate5Tests(PostgresFixture pg) => _pg = pg;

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
        public Guid RegionAId, ChildRegionAId, RegionBId;
        public string ChildRegionACode = string.Empty;
        public Guid ManagerId, AdminId;
        public Guid LineAId, LineBId;
        public Guid Tower1Id, Tower2Id, Tower3Id, TowerB1Id, TowerB2Id;
        public string Tower1Code = string.Empty;
        public Guid Span1Id, Span2Id, SpanB1Id;
        public string Span1Code = string.Empty;
        public int NormalCategoryId, EmergencyCategoryId, MaxCategoryId;
    }

    private async Task<World> SeedWorldAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var w = new World();
        await using var db = _pg.CreateContext();

        var regionA = new Region { Id = Guid.NewGuid(), Code = $"RA207-{tag}", Name = "Region A 207", Type = "Province", ParentId = null };
        var regionB = new Region { Id = Guid.NewGuid(), Code = $"RB207-{tag}", Name = "Region B 207", Type = "Province", ParentId = null };
        db.Regions.AddRange(regionA, regionB);
        await db.SaveChangesAsync();

        var childA = new Region { Id = Guid.NewGuid(), Code = $"WA207-{tag}", Name = $"Ward A 207 {tag}", Type = "Ward", ParentId = regionA.Id };
        db.Regions.Add(childA);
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
            var email = $"{key}-{tag}@be207.test";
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

        w.RegionAId = regionA.Id;
        w.ChildRegionAId = childA.Id;
        w.ChildRegionACode = childA.Name;
        w.RegionBId = regionB.Id;
        w.ManagerId = await SeedUserAsync("mgr", UserRoles.Manager, regionA.Id);
        w.AdminId = await SeedUserAsync("adm", UserRoles.SystemAdmin, null);

        var lineA = new TransmissionLine { Id = Guid.NewGuid(), RegionId = regionA.Id, LineCode = $"LA207-{tag}", Name = "Line A", VoltageKv = 110, IsActive = true };
        var lineB = new TransmissionLine { Id = Guid.NewGuid(), RegionId = regionB.Id, LineCode = $"LB207-{tag}", Name = "Line B", VoltageKv = 110, IsActive = true };
        db.TransmissionLines.AddRange(lineA, lineB);
        await db.SaveChangesAsync();

        var t1 = new Tower { Id = Guid.NewGuid(), RegionId = regionA.Id, TransmissionLineId = lineA.Id, SequenceOrder = 1, TowerCode = $"T1-{tag}", Geom = new Point(106.7000, 10.8000) { SRID = 4326 }, IsActive = true };
        var t2 = new Tower { Id = Guid.NewGuid(), RegionId = regionA.Id, TransmissionLineId = lineA.Id, SequenceOrder = 2, TowerCode = $"T2-{tag}", Geom = new Point(106.7200, 10.8400) { SRID = 4326 }, IsActive = true };
        var t3 = new Tower { Id = Guid.NewGuid(), RegionId = regionA.Id, TransmissionLineId = lineA.Id, SequenceOrder = 3, TowerCode = $"T3-{tag}", Geom = new Point(106.7400, 10.8600) { SRID = 4326 }, IsActive = true };
        var tb1 = new Tower { Id = Guid.NewGuid(), RegionId = regionB.Id, TransmissionLineId = lineB.Id, SequenceOrder = 1, TowerCode = $"TB1-{tag}", Geom = new Point(105.8000, 21.0000) { SRID = 4326 }, IsActive = true };
        var tb2 = new Tower { Id = Guid.NewGuid(), RegionId = regionB.Id, TransmissionLineId = lineB.Id, SequenceOrder = 2, TowerCode = $"TB2-{tag}", Geom = new Point(105.8200, 21.0200) { SRID = 4326 }, IsActive = true };
        db.Towers.AddRange(t1, t2, t3, tb1, tb2);
        await db.SaveChangesAsync();

        var s1 = new Span
        {
            Id = Guid.NewGuid(),
            TransmissionLineId = lineA.Id,
            FromTowerId = t1.Id,
            ToTowerId = t2.Id,
            SpanCode = $"{lineA.LineCode}:{t1.TowerCode}-{t2.TowerCode}",
            SequenceOrder = 1,
            Geom = new LineString(new[] { new Coordinate(106.7000, 10.8000), new Coordinate(106.7200, 10.8400) }) { SRID = 4326 },
            LengthMeters = 4900,
            IsActive = true
        };
        var s2 = new Span
        {
            Id = Guid.NewGuid(),
            TransmissionLineId = lineA.Id,
            FromTowerId = t2.Id,
            ToTowerId = t3.Id,
            SpanCode = $"{lineA.LineCode}:{t2.TowerCode}-{t3.TowerCode}",
            SequenceOrder = 2,
            Geom = new LineString(new[] { new Coordinate(106.7200, 10.8400), new Coordinate(106.7400, 10.8600) }) { SRID = 4326 },
            LengthMeters = 3100,
            IsActive = true
        };
        var sb1 = new Span
        {
            Id = Guid.NewGuid(),
            TransmissionLineId = lineB.Id,
            FromTowerId = tb1.Id,
            ToTowerId = tb2.Id,
            SpanCode = $"{lineB.LineCode}:{tb1.TowerCode}-{tb2.TowerCode}",
            SequenceOrder = 1,
            Geom = new LineString(new[] { new Coordinate(105.8000, 21.0000), new Coordinate(105.8200, 21.0200) }) { SRID = 4326 },
            LengthMeters = 3000,
            IsActive = true
        };
        db.Spans.AddRange(s1, s2, sb1);

        var normalCat = new DefectCategory { CategoryCode = $"N207-{tag}", CategoryName = "Tổ chim", SeverityWeight = 0.6, IsEmergencyClass = false };
        var emergencyCat = new DefectCategory { CategoryCode = $"E207-{tag}", CategoryName = "Đứt sợi dây dẫn", SeverityWeight = 0.9, IsEmergencyClass = true };
        var maxCat = new DefectCategory { CategoryCode = $"M207-{tag}", CategoryName = "Phóng điện bề mặt", SeverityWeight = 1.0, IsEmergencyClass = true };
        db.DefectCategories.AddRange(normalCat, emergencyCat, maxCat);
        await db.SaveChangesAsync();

        w.LineAId = lineA.Id;
        w.LineBId = lineB.Id;
        w.Tower1Id = t1.Id;
        w.Tower2Id = t2.Id;
        w.Tower3Id = t3.Id;
        w.TowerB1Id = tb1.Id;
        w.TowerB2Id = tb2.Id;
        w.Tower1Code = t1.TowerCode;
        w.Span1Id = s1.Id;
        w.Span2Id = s2.Id;
        w.SpanB1Id = sb1.Id;
        w.Span1Code = s1.SpanCode;
        w.NormalCategoryId = normalCat.Id;
        w.EmergencyCategoryId = emergencyCat.Id;
        w.MaxCategoryId = maxCat.Id;
        return w;
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue($"status {(int)response.StatusCode}: {content}");
        return JsonDocument.Parse(content);
    }

    [Fact]
    public async Task FR001_TowerAndSpanAnomalies_ReturnAssetAnchors_AndAlertsIncludeSpan()
    {
        if (!_pg.Available) return;
        var w = await SeedWorldAsync();
        Guid towerAnomalyId, spanAnomalyId;

        await using (var db = _pg.CreateContext())
        {
            var towerAnomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeTower,
                TowerId = w.Tower1Id,
                SpanId = null,
                CategoryId = w.NormalCategoryId,
                BoundingBox = "{}",
                Location = new Point(106.9999, 10.9999) { SRID = 4326 },
                ConfidenceScore = 0.85,
                ValidationStatus = DetectedAnomaly.StatusInReview
            };
            var spanAnomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeSpan,
                TowerId = null,
                SpanId = w.Span1Id,
                CategoryId = w.EmergencyCategoryId,
                Severity = DetectedAnomaly.SeverityEmergency,
                BoundingBox = "{}",
                Location = new Point(106.8888, 10.8888) { SRID = 4326 },
                ConfidenceScore = 0.92,
                ValidationStatus = DetectedAnomaly.StatusConfirmed
            };
            db.DetectedAnomalies.AddRange(towerAnomaly, spanAnomaly);
            await db.SaveChangesAsync();
            towerAnomalyId = towerAnomaly.Id;
            spanAnomalyId = spanAnomaly.Id;
        }

        using var client = Client(w.ManagerId, UserRoles.Manager);
        using var doc = await ReadJsonAsync(await client.GetAsync("/api/v1/gis/infrastructure"));
        var root = doc.RootElement;
        root.GetProperty("success").GetBoolean().Should().BeTrue();
        var data = root.GetProperty("data");

        var anomalies = data.GetProperty("anomalies").EnumerateArray().ToList();
        var tItem = anomalies.Single(a => a.GetProperty("anomalyId").GetGuid() == towerAnomalyId);
        tItem.GetProperty("targetAssetType").GetString().Should().Be("Tower");
        tItem.GetProperty("towerId").GetGuid().Should().Be(w.Tower1Id);
        tItem.GetProperty("towerCode").GetString().Should().Be(w.Tower1Code);
        tItem.GetProperty("spanId").ValueKind.Should().Be(JsonValueKind.Null);
        tItem.GetProperty("spanCode").ValueKind.Should().Be(JsonValueKind.Null);
        tItem.GetProperty("transmissionLineId").GetGuid().Should().Be(w.LineAId);
        tItem.GetProperty("anchorLatitude").GetDouble().Should().BeApproximately(10.8000, 1e-5);
        tItem.GetProperty("anchorLongitude").GetDouble().Should().BeApproximately(106.7000, 1e-5);
        tItem.GetProperty("latitude").GetDouble().Should().BeApproximately(10.8000, 1e-5);
        tItem.GetProperty("longitude").GetDouble().Should().BeApproximately(106.7000, 1e-5);

        var sItem = anomalies.Single(a => a.GetProperty("anomalyId").GetGuid() == spanAnomalyId);
        sItem.GetProperty("targetAssetType").GetString().Should().Be("Span");
        sItem.GetProperty("towerId").ValueKind.Should().Be(JsonValueKind.Null);
        sItem.GetProperty("towerCode").ValueKind.Should().Be(JsonValueKind.Null);
        sItem.GetProperty("spanId").GetGuid().Should().Be(w.Span1Id);
        sItem.GetProperty("spanCode").GetString().Should().Be(w.Span1Code);
        sItem.GetProperty("transmissionLineId").GetGuid().Should().Be(w.LineAId);
        sItem.GetProperty("anchorLatitude").GetDouble().Should().BeApproximately(10.8200, 1e-5);
        sItem.GetProperty("anchorLongitude").GetDouble().Should().BeApproximately(106.7100, 1e-5);
        sItem.GetProperty("latitude").GetDouble().Should().BeApproximately(10.8200, 1e-5);
        sItem.GetProperty("longitude").GetDouble().Should().BeApproximately(106.7100, 1e-5);

        var alerts = data.GetProperty("alerts").EnumerateArray().ToList();
        var sAlert = alerts.Single(a => a.GetProperty("anomalyId").GetGuid() == spanAnomalyId);
        sAlert.GetProperty("targetAssetType").GetString().Should().Be("Span");
        sAlert.GetProperty("towerId").ValueKind.Should().Be(JsonValueKind.Null);
        sAlert.GetProperty("towerCode").ValueKind.Should().Be(JsonValueKind.Null);
        sAlert.GetProperty("spanId").GetGuid().Should().Be(w.Span1Id);
        sAlert.GetProperty("spanCode").GetString().Should().Be(w.Span1Code);
        sAlert.GetProperty("transmissionLineId").GetGuid().Should().Be(w.LineAId);
        sAlert.GetProperty("anchorLatitude").GetDouble().Should().BeApproximately(10.8200, 1e-5);
        sAlert.GetProperty("anchorLongitude").GetDouble().Should().BeApproximately(106.7100, 1e-5);
        sAlert.GetProperty("latitude").GetDouble().Should().BeApproximately(10.8200, 1e-5);
        sAlert.GetProperty("longitude").GetDouble().Should().BeApproximately(106.7100, 1e-5);
    }

    [Fact]
    public async Task FR002_Spans_ReturnOpenAnomalyCountAndMaxSeverity()
    {
        if (!_pg.Available) return;
        var w = await SeedWorldAsync();

        await using (var db = _pg.CreateContext())
        {
            var open1 = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeSpan,
                SpanId = w.Span1Id,
                CategoryId = w.NormalCategoryId,
                BoundingBox = "{}",
                ConfidenceScore = 0.7,
                ValidationStatus = DetectedAnomaly.StatusInReview
            };
            var open2 = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeSpan,
                SpanId = w.Span1Id,
                CategoryId = w.EmergencyCategoryId,
                Severity = DetectedAnomaly.SeverityEmergency,
                BoundingBox = "{}",
                ConfidenceScore = 0.9,
                ValidationStatus = DetectedAnomaly.StatusConfirmed
            };
            var rejected = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeSpan,
                SpanId = w.Span1Id,
                CategoryId = w.MaxCategoryId,
                BoundingBox = "{}",
                ConfidenceScore = 0.95,
                ValidationStatus = DetectedAnomaly.StatusRejected
            };
            var resolved = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeSpan,
                SpanId = w.Span1Id,
                CategoryId = w.MaxCategoryId,
                BoundingBox = "{}",
                ConfidenceScore = 0.95,
                ValidationStatus = DetectedAnomaly.StatusResolved
            };
            var span2Resolved = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeSpan,
                SpanId = w.Span2Id,
                CategoryId = w.MaxCategoryId,
                BoundingBox = "{}",
                ConfidenceScore = 0.95,
                ValidationStatus = DetectedAnomaly.StatusResolved
            };
            db.DetectedAnomalies.AddRange(open1, open2, rejected, resolved, span2Resolved);
            await db.SaveChangesAsync();

            var superseded = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeSpan,
                SpanId = w.Span1Id,
                CategoryId = w.MaxCategoryId,
                SupersededById = open2.Id,
                BoundingBox = "{}",
                ConfidenceScore = 0.95,
                ValidationStatus = DetectedAnomaly.StatusInReview
            };
            db.DetectedAnomalies.Add(superseded);
            await db.SaveChangesAsync();
        }

        using var client = Client(w.ManagerId, UserRoles.Manager);
        using var doc = await ReadJsonAsync(await client.GetAsync("/api/v1/gis/infrastructure"));
        var spans = doc.RootElement.GetProperty("data").GetProperty("spans").EnumerateArray().ToList();

        var span1Dto = spans.Single(s => s.GetProperty("id").GetGuid() == w.Span1Id);
        span1Dto.GetProperty("openAnomalyCount").GetInt32().Should().Be(2);
        span1Dto.GetProperty("maxSeverity").GetDouble().Should().BeApproximately(4.5, 1e-5);

        var span2Dto = spans.Single(s => s.GetProperty("id").GetGuid() == w.Span2Id);
        span2Dto.GetProperty("openAnomalyCount").GetInt32().Should().Be(0);
        span2Dto.GetProperty("maxSeverity").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task FR003_OutOfScopeAnomaliesAndSpans_AreExcluded()
    {
        if (!_pg.Available) return;
        var w = await SeedWorldAsync();
        Guid inScopeSpanAnomalyId, outTowerAnomalyId, outSpanAnomalyId;

        await using (var db = _pg.CreateContext())
        {
            var inSpan = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeSpan,
                SpanId = w.Span1Id,
                CategoryId = w.NormalCategoryId,
                BoundingBox = "{}",
                ConfidenceScore = 0.8,
                ValidationStatus = DetectedAnomaly.StatusInReview
            };
            var outTower = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeTower,
                TowerId = w.TowerB1Id,
                CategoryId = w.EmergencyCategoryId,
                BoundingBox = "{}",
                ConfidenceScore = 0.9,
                ValidationStatus = DetectedAnomaly.StatusInReview
            };
            var outSpan = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                TargetAssetType = DetectedAnomaly.AssetTypeSpan,
                SpanId = w.SpanB1Id,
                CategoryId = w.EmergencyCategoryId,
                BoundingBox = "{}",
                ConfidenceScore = 0.9,
                ValidationStatus = DetectedAnomaly.StatusInReview
            };
            db.DetectedAnomalies.AddRange(inSpan, outTower, outSpan);
            await db.SaveChangesAsync();
            inScopeSpanAnomalyId = inSpan.Id;
            outTowerAnomalyId = outTower.Id;
            outSpanAnomalyId = outSpan.Id;
        }

        using var client = Client(w.ManagerId, UserRoles.Manager);
        using var doc = await ReadJsonAsync(await client.GetAsync("/api/v1/gis/infrastructure"));
        var data = doc.RootElement.GetProperty("data");

        var anomalyIds = data.GetProperty("anomalies").EnumerateArray().Select(a => a.GetProperty("anomalyId").GetGuid()).ToList();
        anomalyIds.Should().Contain(inScopeSpanAnomalyId);
        anomalyIds.Should().NotContain(outTowerAnomalyId);
        anomalyIds.Should().NotContain(outSpanAnomalyId);

        var alertIds = data.GetProperty("alerts").EnumerateArray().Select(a => a.GetProperty("anomalyId").GetGuid()).ToList();
        alertIds.Should().NotContain(outTowerAnomalyId);
        alertIds.Should().NotContain(outSpanAnomalyId);

        var spanIds = data.GetProperty("spans").EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).ToList();
        spanIds.Should().NotContain(w.SpanB1Id);
    }

    [Fact]
    public async Task FR004_Unauthenticated_Returns401_OutOfScopeAreaReturns404_AndProducesResponseTypesDeclared()
    {
        if (!_pg.Available) return;
        var w = await SeedWorldAsync();

        using var anon = AnonymousClient();
        var unauthResponse = await anon.GetAsync("/api/v1/gis/infrastructure");
        unauthResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var mgr = Client(w.ManagerId, UserRoles.Manager);
        var outOfScopeArea = await mgr.GetAsync($"/api/v1/gis/infrastructure?administrativeAreaId={w.RegionBId}");
        outOfScopeArea.StatusCode.Should().Be(HttpStatusCode.NotFound);

        static void AssertProducesCodes(Type controllerType, string methodName)
        {
            var method = controllerType.GetMethod(methodName);
            method.Should().NotBeNull();
            var codes = method!.GetCustomAttributes<ProducesResponseTypeAttribute>().Select(a => a.StatusCode).ToHashSet();
            codes.Should().Contain(new[]
            {
                StatusCodes.Status200OK,
                StatusCodes.Status400BadRequest,
                StatusCodes.Status401Unauthorized,
                StatusCodes.Status403Forbidden,
                StatusCodes.Status404NotFound
            });
        }

        AssertProducesCodes(typeof(GisController), nameof(GisController.Infrastructure));
        AssertProducesCodes(typeof(RegionController), nameof(RegionController.GetPaged));
        AssertProducesCodes(typeof(RegionController), nameof(RegionController.GetById));
    }

    [Fact]
    public async Task FR005_RegionsEndpoint_ReturnsParentIdAndType()
    {
        if (!_pg.Available) return;
        var w = await SeedWorldAsync();

        using var admin = Client(w.AdminId, UserRoles.SystemAdmin);
        using var listDoc = await ReadJsonAsync(await admin.GetAsync($"/api/v1/regions?page=1&pageSize=20&search={Uri.EscapeDataString(w.ChildRegionACode)}"));
        var items = listDoc.RootElement.GetProperty("data").GetProperty("items").EnumerateArray().ToList();
        var childListItem = items.Single(x => x.GetProperty("id").GetGuid() == w.ChildRegionAId);
        childListItem.GetProperty("parentId").GetGuid().Should().Be(w.RegionAId);
        childListItem.GetProperty("type").GetString().Should().Be("Ward");

        using var childDetailDoc = await ReadJsonAsync(await admin.GetAsync($"/api/v1/regions/{w.ChildRegionAId}"));
        var childDetail = childDetailDoc.RootElement.GetProperty("data");
        childDetail.GetProperty("parentId").GetGuid().Should().Be(w.RegionAId);
        childDetail.GetProperty("type").GetString().Should().Be("Ward");

        using var parentDetailDoc = await ReadJsonAsync(await admin.GetAsync($"/api/v1/regions/{w.RegionAId}"));
        var parentDetail = parentDetailDoc.RootElement.GetProperty("data");
        parentDetail.GetProperty("parentId").ValueKind.Should().Be(JsonValueKind.Null);
        parentDetail.GetProperty("type").GetString().Should().Be("Province");
    }
}

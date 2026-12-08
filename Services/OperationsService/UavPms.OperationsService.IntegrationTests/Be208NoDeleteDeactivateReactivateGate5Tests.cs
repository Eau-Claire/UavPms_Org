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
using Microsoft.Extensions.DependencyInjection;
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
/// BE-REQ-208 Gate 5 Integration Tests (OperationsService HTTP + JWT + PostgreSQL/PostGIS thật):
/// - FR-001 (B1/B3): Region.IsActive, PATCH /regions/{id}/status chỉ SystemAdmin, 409 REGION_HAS_ACTIVE_ASSETS, GET ?includeInactive
/// - FR-002 (B2): Tower/Line ngừng & kích hoạt lại qua PUT; bật cột khôi phục Span cũ giữ nguyên Id (không nối vượt cột ngừng); bật tuyến giữ nguyên cột
/// - FR-003 (Q1=A): DELETE cũ chuyển sang ngừng hoạt động không đặt IsDeleted, trả 200 kèm cảnh báo deprecated
/// - FR-004 (Q2=A): UAV ngừng hoạt động = Unavailable, kích hoạt lại qua PUT /drones/{id}
/// - FR-005 & FR-006: Lọc danh sách mặc định, chi tiết 200 khi ngừng, GIS ẩn tài sản ngừng, 409 RESOURCE_IN_ACTIVE_MISSION, 401/403
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Spec", "BE-REQ-208")]
public sealed class Be208NoDeleteDeactivateReactivateGate5Tests : IDisposable
{
    private const string JwtSecret = "be208-gate5-signing-key-0123456789-abcdef";
    private const string JwtIssuer = "UavPms";
    private const string JwtAudience = "UavPmsClient";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly PostgresFixture _pg;
    private OpsPostgresApiFactory? _factory;

    public Be208NoDeleteDeactivateReactivateGate5Tests(PostgresFixture pg) => _pg = pg;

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

    private async Task<T> WithDbAsync<T>(Func<ApplicationDbContext, Task<T>> action)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await action(db);
    }

    private Task WithDbAsync(Func<ApplicationDbContext, Task> action) =>
        WithDbAsync<int>(async db =>
        {
            await action(db);
            return 0;
        });

    private async Task EnsureRolesAsync(ApplicationDbContext db)
    {
        foreach (var roleName in new[] { UserRoles.SystemAdmin, UserRoles.Manager, UserRoles.Inspector, UserRoles.Analyst, UserRoles.Technician })
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Roles" ("RoleName", "Description")
                VALUES ({roleName}, {roleName})
                ON CONFLICT ("RoleName") DO NOTHING
                """);
        }
    }

    private async Task<Guid> SeedUserSqlAsync(ApplicationDbContext db, string tag, string roleName, Guid? scopeRegionId)
    {
        await EnsureRolesAsync(db);
        var userId = Guid.NewGuid();
        var email = $"{roleName.ToLowerInvariant()}-{tag}-{Guid.NewGuid():N}@be208.test";
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users" ("Id", "FullName", "Email", "Phone", "Status", "IsEmailVerified", "PasswordHash", "CreatedAt", "IsDeleted")
            VALUES ({userId}, {roleName + " " + tag}, {email}, '', 'Active', true, 'x', now(), false)
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "UserRoles" ("UserId", "RoleId", "AssignedAt")
            SELECT {userId}, r."Id", now() FROM "Roles" r WHERE r."RoleName" = {roleName}
            ON CONFLICT DO NOTHING
            """);
        if (scopeRegionId.HasValue)
        {
            db.UserGeographicScopes.Add(new UserGeographicScope { UserId = userId, RegionId = scopeRegionId.Value });
            await db.SaveChangesAsync();
        }
        return userId;
    }

    private async Task<(Guid RegionId, Guid AdminId, Guid ManagerId)> SeedRegionWithAdminAndManagerAsync(string suffix, Guid? parentId = null)
    {
        var tag = $"{suffix}-{Guid.NewGuid():N}"[..14];
        return await WithDbAsync(async db =>
        {
            var resolvedParentId = parentId;
            if (!resolvedParentId.HasValue)
            {
                var parent = new Region
                {
                    Id = Guid.NewGuid(),
                    Code = $"P208-{tag}",
                    Name = $"Province 208 {tag}",
                    Type = "Province"
                };
                db.Regions.Add(parent);
                resolvedParentId = parent.Id;
            }

            var region = new Region
            {
                Id = Guid.NewGuid(),
                Code = $"R208-{tag}",
                Name = $"Region 208 {tag}",
                Type = "Ward",
                ParentId = resolvedParentId
            };
            db.Regions.Add(region);
            await db.SaveChangesAsync();

            var adminId = await SeedUserSqlAsync(db, tag, UserRoles.SystemAdmin, null);
            var managerId = await SeedUserSqlAsync(db, tag, UserRoles.Manager, region.Id);
            return (region.Id, adminId, managerId);
        });
    }

    private async Task<(Guid ProvinceId, Guid AdminId)> SeedProvinceWithAdminAsync(string suffix)
    {
        var tag = $"{suffix}-{Guid.NewGuid():N}"[..14];
        return await WithDbAsync(async db =>
        {
            var province = new Region
            {
                Id = Guid.NewGuid(),
                Code = $"P208-{tag}",
                Name = $"Province 208 {tag}",
                Type = "Province"
            };
            db.Regions.Add(province);
            await db.SaveChangesAsync();

            var adminId = await SeedUserSqlAsync(db, tag, UserRoles.SystemAdmin, null);
            return (province.Id, adminId);
        });
    }

    private static Task<HttpResponseMessage> PatchJsonAsync(HttpClient client, string url, object body) =>
        client.PatchAsJsonAsync(url, body, JsonOptions);

    private static Task<HttpResponseMessage> PutJsonAsync(HttpClient client, string url, object body) =>
        client.PutAsJsonAsync(url, body, JsonOptions);

    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string url, object body) =>
        client.PostAsJsonAsync(url, body, JsonOptions);

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue($"status {(int)response.StatusCode}: {content}");
        return JsonDocument.Parse(content);
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        var raw = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, raw);
        using var doc = JsonDocument.Parse(raw);
        doc.RootElement.GetProperty("success").GetBoolean().Should().BeFalse(raw);
        doc.RootElement.GetProperty("errorCode").GetString().Should().Be(errorCode, raw);
    }

    private static async Task<Guid> CreateLineAsync(HttpClient client, Guid regionId, string lineCode)
    {
        var resp = await PostJsonAsync(client, "/api/v1/lines", new
        {
            regionId,
            lineCode,
            name = $"Line {lineCode}",
            voltageKv = 110
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        using var doc = await ReadJsonAsync(resp);
        return doc.RootElement.GetProperty("data").GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateTowerAsync(
        HttpClient client, Guid regionId, Guid lineId, string towerCode, int seq, double lat, double lng, bool isActive = true)
    {
        var resp = await PostJsonAsync(client, "/api/v1/towers", new
        {
            regionId,
            transmissionLineId = lineId,
            towerCode,
            towerType = "Suspension",
            sequenceOrder = seq,
            latitude = lat,
            longitude = lng,
            isActive
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        using var doc = await ReadJsonAsync(resp);
        return doc.RootElement.GetProperty("data").GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task FR001_Region_PatchStatus_ListDefaultVsIncludeInactive_Detail200_And_Reactivate()
    {
        if (!_pg.Available) return;

        var (regionId, adminId, managerId) = await SeedRegionWithAdminAndManagerAsync("REG");
        var adminClient = Client(adminId, UserRoles.SystemAdmin);
        var managerClient = Client(managerId, UserRoles.Manager);

        var deactivateResp = await PatchJsonAsync(adminClient, $"/api/v1/regions/{regionId}/status", new { isActive = false });
        deactivateResp.StatusCode.Should().Be(HttpStatusCode.OK, await deactivateResp.Content.ReadAsStringAsync());
        using (var doc = await ReadJsonAsync(deactivateResp))
        {
            doc.RootElement.GetProperty("data").GetProperty("isActive").GetBoolean().Should().BeFalse();
        }

        // List mặc định ẩn region đã ngừng hoạt động; includeInactive=true hiện lại; detail GET /{id} vẫn 200.
        using (var defaultList = await ReadJsonAsync(await managerClient.GetAsync("/api/v1/regions?page=1&pageSize=100")))
        {
            defaultList.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
                .Any(x => x.GetProperty("id").GetGuid() == regionId).Should().BeFalse();
        }

        using (var allList = await ReadJsonAsync(await managerClient.GetAsync("/api/v1/regions?page=1&pageSize=100&includeInactive=true")))
        {
            var found = allList.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
                .FirstOrDefault(x => x.GetProperty("id").GetGuid() == regionId);
            found.ValueKind.Should().Be(JsonValueKind.Object);
            found.GetProperty("isActive").GetBoolean().Should().BeFalse();
        }

        var detailResp = await managerClient.GetAsync($"/api/v1/regions/{regionId}");
        detailResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var detailDoc = await ReadJsonAsync(detailResp))
        {
            detailDoc.RootElement.GetProperty("data").GetProperty("isActive").GetBoolean().Should().BeFalse();
        }

        // Kích hoạt lại -> hiện lại trên list mặc định.
        var reactivateResp = await PatchJsonAsync(adminClient, $"/api/v1/regions/{regionId}/status", new { isActive = true });
        reactivateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var defaultAfter = await ReadJsonAsync(await managerClient.GetAsync("/api/v1/regions?page=1&pageSize=100")))
        {
            defaultAfter.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
                .Any(x => x.GetProperty("id").GetGuid() == regionId && x.GetProperty("isActive").GetBoolean()).Should().BeTrue();
        }
    }

    [Fact]
    public async Task FR001_B1_Region_PatchStatus_SystemAdminOnly_ManagerAndOthers403_And_NoToken401()
    {
        if (!_pg.Available) return;

        var (regionId, _, managerId) = await SeedRegionWithAdminAndManagerAsync("B1");
        var tag = Guid.NewGuid().ToString("N")[..8];
        var (inspectorId, analystId, techId) = await WithDbAsync(async db => (
            await SeedUserSqlAsync(db, tag, UserRoles.Inspector, regionId),
            await SeedUserSqlAsync(db, tag, UserRoles.Analyst, regionId),
            await SeedUserSqlAsync(db, tag, UserRoles.Technician, regionId)));

        var anonResp = await PatchJsonAsync(AnonymousClient(), $"/api/v1/regions/{regionId}/status", new { isActive = false });
        anonResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // B1: Manager (kể cả trong vùng) và 3 role thực thi đều phải nhận 403.
        foreach (var (uid, role) in new[]
        {
            (managerId, UserRoles.Manager),
            (inspectorId, UserRoles.Inspector),
            (analystId, UserRoles.Analyst),
            (techId, UserRoles.Technician)
        })
        {
            var resp = await PatchJsonAsync(Client(uid, role), $"/api/v1/regions/{regionId}/status", new { isActive = false });
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{role} không được đổi trạng thái vùng");
        }
    }

    [Fact]
    public async Task FR001_B3_Region_Deactivate_BlockedByActiveAssetsOrChildRegion_Returns409_RegionHasActiveAssets()
    {
        if (!_pg.Available) return;

        var (provinceId, adminId) = await SeedProvinceWithAdminAsync("B3P");
        var (childId, _, _) = await SeedRegionWithAdminAndManagerAsync("B3C", provinceId);
        var adminClient = Client(adminId, UserRoles.SystemAdmin);

        // 1) Còn vùng con đang hoạt động -> 409 REGION_HAS_ACTIVE_ASSETS.
        await AssertErrorAsync(
            await PatchJsonAsync(adminClient, $"/api/v1/regions/{provinceId}/status", new { isActive = false }),
            HttpStatusCode.Conflict, "REGION_HAS_ACTIVE_ASSETS");

        // Ngừng vùng con thành công khi không có tài sản.
        (await PatchJsonAsync(adminClient, $"/api/v1/regions/{childId}/status", new { isActive = false }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // 2) Còn tuyến / cột đang hoạt động trên vùng Ward -> 409 REGION_HAS_ACTIVE_ASSETS.
        var (parentId, _, managerId) = await SeedRegionWithAdminAndManagerAsync("B3W");
        var managerClient = Client(managerId, UserRoles.Manager);
        var lineId = await CreateLineAsync(managerClient, parentId, $"LN-B3-{Guid.NewGuid():N}"[..14]);
        await AssertErrorAsync(
            await PatchJsonAsync(adminClient, $"/api/v1/regions/{parentId}/status", new { isActive = false }),
            HttpStatusCode.Conflict, "REGION_HAS_ACTIVE_ASSETS");

        var towerId = await CreateTowerAsync(managerClient, parentId, lineId, "T-B3-1", 1, 10.77, 106.70);
        await PutJsonAsync(managerClient, $"/api/v1/lines/{lineId}", new
        {
            regionId = parentId,
            lineCode = $"LN-B3-{Guid.NewGuid():N}"[..14],
            name = "Line B3",
            voltageKv = 110,
            isActive = false
        });
        await AssertErrorAsync(
            await PatchJsonAsync(adminClient, $"/api/v1/regions/{parentId}/status", new { isActive = false }),
            HttpStatusCode.Conflict, "REGION_HAS_ACTIVE_ASSETS");

        // Tắt cột xong, kiểm tra UAV còn hoạt động -> vẫn 409 REGION_HAS_ACTIVE_ASSETS.
        await PutJsonAsync(managerClient, $"/api/v1/towers/{towerId}", new
        {
            regionId = parentId,
            transmissionLineId = lineId,
            towerCode = "T-B3-1",
            towerType = "Suspension",
            sequenceOrder = 1,
            latitude = 10.77,
            longitude = 106.70,
            isActive = false
        });

        var droneId = await WithDbAsync(async db =>
        {
            var drone = new Uav
            {
                Id = Guid.NewGuid(),
                UavCode = $"UAV-B3-{Guid.NewGuid():N}"[..14],
                Name = "Drone B3",
                Model = "M300",
                AssignedRegionId = parentId,
                OperationalStatus = DroneOperationalStatus.Available
            };
            db.Uavs.Add(drone);
            await db.SaveChangesAsync();
            return drone.Id;
        });

        await AssertErrorAsync(
            await PatchJsonAsync(adminClient, $"/api/v1/regions/{parentId}/status", new { isActive = false }),
            HttpStatusCode.Conflict, "REGION_HAS_ACTIVE_ASSETS");

        // Chuyển UAV sang Unavailable, kiểm tra InspectionProject Active -> vẫn 409 REGION_HAS_ACTIVE_ASSETS.
        (await PutJsonAsync(managerClient, $"/api/v1/drones/{droneId}", new { operationalStatus = "Unavailable" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var projectId = await WithDbAsync(async db =>
        {
            var project = new InspectionProject
            {
                Id = Guid.NewGuid(),
                ProjectCode = $"PRJ-B3-{Guid.NewGuid():N}"[..14],
                Name = "Active Project B3",
                RegionId = parentId,
                ManagerId = managerId,
                Status = InspectionProjectStatus.Active,
                StartDate = DateTime.UtcNow.AddDays(-1),
                EndDate = DateTime.UtcNow.AddDays(5)
            };
            db.InspectionProjects.Add(project);
            await db.SaveChangesAsync();
            return project.Id;
        });

        await AssertErrorAsync(
            await PatchJsonAsync(adminClient, $"/api/v1/regions/{parentId}/status", new { isActive = false }),
            HttpStatusCode.Conflict, "REGION_HAS_ACTIVE_ASSETS");

        // Đóng dự án xong -> vùng không còn tài sản/vùng con active -> ngừng hoạt động thành công 200.
        await WithDbAsync(async db =>
        {
            var prj = await db.InspectionProjects.SingleAsync(x => x.Id == projectId);
            prj.Status = InspectionProjectStatus.Cancelled;
            await db.SaveChangesAsync();
        });

        (await PatchJsonAsync(adminClient, $"/api/v1/regions/{parentId}/status", new { isActive = false }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task FR002_B2_Tower_DeactivateAndReactivate_RestoresSameSpanIds_NeverBridgesOverInactive_And_CreatesNewIfNeverExisted()
    {
        if (!_pg.Available) return;

        var (regionId, _, managerId) = await SeedRegionWithAdminAndManagerAsync("B2");
        var client = Client(managerId, UserRoles.Manager);
        var lineId = await CreateLineAsync(client, regionId, $"LN-B2-{Guid.NewGuid():N}"[..14]);

        var t1 = await CreateTowerAsync(client, regionId, lineId, "T1", 1, 10.770, 106.700);
        var t2 = await CreateTowerAsync(client, regionId, lineId, "T2", 2, 10.772, 106.700);
        var t3 = await CreateTowerAsync(client, regionId, lineId, "T3", 3, 10.774, 106.700);
        var t4 = await CreateTowerAsync(client, regionId, lineId, "T4", 4, 10.776, 106.700);

        // Tạo cột T5 ở trạng thái ngừng hoạt động ngay từ đầu (chưa từng có span T4-T5).
        var t5 = await CreateTowerAsync(client, regionId, lineId, "T5", 5, 10.778, 106.700, isActive: false);

        var initialSpans = await WithDbAsync(async db =>
            await db.Spans.AsNoTracking().Where(s => s.TransmissionLineId == lineId && s.IsActive)
                .OrderBy(s => s.SequenceOrder)
                .ToListAsync());
        initialSpans.Should().HaveCount(3);
        var s12Id = initialSpans.Single(s => s.FromTowerId == t1 && s.ToTowerId == t2).Id;
        var s23Id = initialSpans.Single(s => s.FromTowerId == t2 && s.ToTowerId == t3).Id;
        var s34Id = initialSpans.Single(s => s.FromTowerId == t3 && s.ToTowerId == t4).Id;

        // Tắt T2 và tắt T3 -> list mặc định ẩn, includeInactive=true hiện, detail GET /{id} vẫn 200, cả 3 span đều inactive.
        (await PutJsonAsync(client, $"/api/v1/towers/{t2}", new
        {
            regionId, transmissionLineId = lineId, towerCode = "T2", towerType = "Suspension",
            sequenceOrder = 2, latitude = 10.772, longitude = 106.700, isActive = false
        })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PutJsonAsync(client, $"/api/v1/towers/{t3}", new
        {
            regionId, transmissionLineId = lineId, towerCode = "T3", towerType = "Suspension",
            sequenceOrder = 3, latitude = 10.774, longitude = 106.700, isActive = false
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var defaultTowers = await ReadJsonAsync(await client.GetAsync($"/api/v1/towers?transmissionLineId={lineId}&page=1&pageSize=20")))
        {
            var ids = defaultTowers.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
                .Select(x => x.GetProperty("id").GetGuid()).ToList();
            ids.Should().Contain(new[] { t1, t4 }).And.NotContain(new[] { t2, t3, t5 });
        }

        using (var allTowers = await ReadJsonAsync(await client.GetAsync($"/api/v1/towers?transmissionLineId={lineId}&page=1&pageSize=20&includeInactive=true")))
        {
            var ids = allTowers.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
                .Select(x => x.GetProperty("id").GetGuid()).ToList();
            ids.Should().Contain(new[] { t1, t2, t3, t4, t5 });
        }

        (await client.GetAsync($"/api/v1/towers/{t2}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Bật lại T2 khi T3 vẫn đang ngừng: chỉ khôi phục span T1-T2 với ĐÚNG Id cũ; KHÔNG nối T2-T3, KHÔNG nối vượt T2-T4.
        (await PutJsonAsync(client, $"/api/v1/towers/{t2}", new
        {
            regionId, transmissionLineId = lineId, towerCode = "T2", towerType = "Suspension",
            sequenceOrder = 2, latitude = 10.772, longitude = 106.700, isActive = true
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var spansAfterT2On = await WithDbAsync(async db =>
            await db.Spans.AsNoTracking().Where(s => s.TransmissionLineId == lineId && s.IsActive).ToListAsync());
        spansAfterT2On.Select(s => s.Id).Should().BeEquivalentTo(new[] { s12Id });

        // Bật lại T3: khôi phục T2-T3 (đúng s23Id) và T3-T4 (đúng s34Id).
        (await PutJsonAsync(client, $"/api/v1/towers/{t3}", new
        {
            regionId, transmissionLineId = lineId, towerCode = "T3", towerType = "Suspension",
            sequenceOrder = 3, latitude = 10.774, longitude = 106.700, isActive = true
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var spansAfterT3On = await WithDbAsync(async db =>
            await db.Spans.AsNoTracking().Where(s => s.TransmissionLineId == lineId && s.IsActive).ToListAsync());
        spansAfterT3On.Select(s => s.Id).Should().BeEquivalentTo(new[] { s12Id, s23Id, s34Id });

        // Bật lại T5 (chưa từng có span trước đó): tạo mới span T4-T5.
        (await PutJsonAsync(client, $"/api/v1/towers/{t5}", new
        {
            regionId, transmissionLineId = lineId, towerCode = "T5", towerType = "Suspension",
            sequenceOrder = 5, latitude = 10.778, longitude = 106.700, isActive = true
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var spansAfterT5On = await WithDbAsync(async db =>
            await db.Spans.AsNoTracking().Where(s => s.TransmissionLineId == lineId && s.IsActive).ToListAsync());
        spansAfterT5On.Should().ContainSingle(s => s.FromTowerId == t4 && s.ToTowerId == t5);
        spansAfterT5On.Should().HaveCount(4);
    }

    [Fact]
    public async Task FR002_Line_DeactivateAndReactivate_PreservesTowerStates_And_ListFiltering()
    {
        if (!_pg.Available) return;

        var (regionId, _, managerId) = await SeedRegionWithAdminAndManagerAsync("LN");
        var client = Client(managerId, UserRoles.Manager);
        var lineCode = $"LN-PR-{Guid.NewGuid():N}"[..14];
        var lineId = await CreateLineAsync(client, regionId, lineCode);
        var t1 = await CreateTowerAsync(client, regionId, lineId, "TL1", 1, 10.770, 106.700, isActive: true);
        var t2 = await CreateTowerAsync(client, regionId, lineId, "TL2", 2, 10.772, 106.700, isActive: false);

        (await PutJsonAsync(client, $"/api/v1/lines/{lineId}", new
        {
            regionId, lineCode, name = "Line Preserve", voltageKv = 110, isActive = false
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var defaultLines = await ReadJsonAsync(await client.GetAsync($"/api/v1/lines?regionId={regionId}&page=1&pageSize=20")))
        {
            defaultLines.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
                .Any(x => x.GetProperty("id").GetGuid() == lineId).Should().BeFalse();
        }

        using (var allLines = await ReadJsonAsync(await client.GetAsync($"/api/v1/lines?regionId={regionId}&page=1&pageSize=20&includeInactive=true")))
        {
            allLines.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
                .Any(x => x.GetProperty("id").GetGuid() == lineId && !x.GetProperty("isActive").GetBoolean()).Should().BeTrue();
        }

        (await client.GetAsync($"/api/v1/lines/{lineId}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Bật lại tuyến -> cột giữ nguyên trạng thái riêng của từng cột (T1 active, T2 inactive).
        (await PutJsonAsync(client, $"/api/v1/lines/{lineId}", new
        {
            regionId, lineCode, name = "Line Preserve", voltageKv = 110, isActive = true
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var (t1Active, t2Active) = await WithDbAsync(async db =>
        {
            var a = await db.Towers.AsNoTracking().SingleAsync(x => x.Id == t1);
            var b = await db.Towers.AsNoTracking().SingleAsync(x => x.Id == t2);
            return (a.IsActive, b.IsActive);
        });
        t1Active.Should().BeTrue();
        t2Active.Should().BeFalse();
    }

    [Fact]
    public async Task FR004_Drone_DeactivateToUnavailable_And_Reactivate_ListFiltering_And_Detail200()
    {
        if (!_pg.Available) return;

        var (regionId, _, managerId) = await SeedRegionWithAdminAndManagerAsync("UAV");
        var client = Client(managerId, UserRoles.Manager);

        var droneId = await WithDbAsync(async db =>
        {
            var d = new Uav
            {
                Id = Guid.NewGuid(),
                UavCode = $"UAV-208-{Guid.NewGuid():N}"[..14],
                Name = "Drone 208",
                Model = "M300",
                AssignedRegionId = regionId,
                OperationalStatus = DroneOperationalStatus.Available
            };
            db.Uavs.Add(d);
            await db.SaveChangesAsync();
            return d.Id;
        });

        (await PutJsonAsync(client, $"/api/v1/drones/{droneId}", new { operationalStatus = "Unavailable" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Cả nhánh thường và detailed=true mặc định đều phải ẩn Unavailable.
        using (var simpleDefault = await ReadJsonAsync(await client.GetAsync("/api/v1/drones")))
        {
            simpleDefault.RootElement.EnumerateArray().Any(x => x.GetProperty("id").GetGuid() == droneId).Should().BeFalse();
        }
        using (var detailedDefault = await ReadJsonAsync(await client.GetAsync($"/api/v1/drones?detailed=true&regionId={regionId}")))
        {
            detailedDefault.RootElement.EnumerateArray().Any(x => x.GetProperty("id").GetGuid() == droneId).Should().BeFalse();
        }

        // includeInactive=true hiện cả Unavailable ở cả 2 nhánh; GET /{id} vẫn 200.
        using (var simpleAll = await ReadJsonAsync(await client.GetAsync("/api/v1/drones?includeInactive=true")))
        {
            simpleAll.RootElement.EnumerateArray().Any(x => x.GetProperty("id").GetGuid() == droneId).Should().BeTrue();
        }
        using (var detailedAll = await ReadJsonAsync(await client.GetAsync($"/api/v1/drones?detailed=true&regionId={regionId}&includeInactive=true")))
        {
            detailedAll.RootElement.EnumerateArray().Any(x => x.GetProperty("id").GetGuid() == droneId).Should().BeTrue();
        }
        (await client.GetAsync($"/api/v1/drones/{droneId}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Kích hoạt lại -> hiện lại trên list mặc định.
        (await PutJsonAsync(client, $"/api/v1/drones/{droneId}", new { operationalStatus = "Available" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        using (var detailedRestored = await ReadJsonAsync(await client.GetAsync($"/api/v1/drones?detailed=true&regionId={regionId}")))
        {
            detailedRestored.RootElement.EnumerateArray().Any(x => x.GetProperty("id").GetGuid() == droneId).Should().BeTrue();
        }
    }

    [Fact]
    public async Task FR002_FR006_DeactivateInActiveMission_Returns409_ResourceInActiveMission()
    {
        if (!_pg.Available) return;

        var (regionId, adminId, managerId) = await SeedRegionWithAdminAndManagerAsync("MIS");
        var adminClient = Client(adminId, UserRoles.SystemAdmin);
        var managerClient = Client(managerId, UserRoles.Manager);
        var lineCode = $"LN-MS-{Guid.NewGuid():N}"[..14];
        var lineId = await CreateLineAsync(managerClient, regionId, lineCode);
        var towerId = await CreateTowerAsync(managerClient, regionId, lineId, "TM1", 1, 10.77, 106.70);

        var droneId = await WithDbAsync(async db =>
        {
            var d = new Uav
            {
                Id = Guid.NewGuid(),
                UavCode = $"UAV-MS-{Guid.NewGuid():N}"[..14],
                Name = "Drone Mission",
                Model = "M300",
                AssignedRegionId = regionId,
                OperationalStatus = DroneOperationalStatus.Available
            };
            var m = new Mission
            {
                Id = Guid.NewGuid(),
                MissionCode = $"MS-208-{Guid.NewGuid():N}"[..14],
                Title = "Active Mission",
                ManagerId = managerId,
                RegionId = regionId,
                UavId = d.Id,
                Status = MissionStatus.InProgress
            };
            m.MissionTargets.Add(new MissionTarget { Id = Guid.NewGuid(), MissionId = m.Id, TowerId = towerId, Sequence = 1 });
            db.Uavs.Add(d);
            db.Missions.Add(m);
            await db.SaveChangesAsync();
            return d.Id;
        });

        await AssertErrorAsync(
            await PatchJsonAsync(adminClient, $"/api/v1/regions/{regionId}/status", new { isActive = false }),
            HttpStatusCode.Conflict, ConflictErrorCodes.ResourceInActiveMission);
        await AssertErrorAsync(
            await PutJsonAsync(managerClient, $"/api/v1/towers/{towerId}", new
            {
                regionId, transmissionLineId = lineId, towerCode = "TM1", towerType = "Suspension",
                sequenceOrder = 1, latitude = 10.77, longitude = 106.70, isActive = false
            }),
            HttpStatusCode.Conflict, ConflictErrorCodes.ResourceInActiveMission);
        await AssertErrorAsync(
            await PutJsonAsync(managerClient, $"/api/v1/lines/{lineId}", new
            {
                regionId, lineCode, name = "Line", voltageKv = 110, isActive = false
            }),
            HttpStatusCode.Conflict, ConflictErrorCodes.ResourceInActiveMission);
        await AssertErrorAsync(
            await PutJsonAsync(managerClient, $"/api/v1/drones/{droneId}", new { operationalStatus = "Unavailable" }),
            HttpStatusCode.Conflict, ConflictErrorCodes.ResourceInActiveMission);
        await AssertErrorAsync(
            await managerClient.DeleteAsync($"/api/v1/drones/{droneId}"),
            HttpStatusCode.Conflict, ConflictErrorCodes.ResourceInActiveMission);
    }

    [Fact]
    public async Task FR003_LegacyDelete_DeactivatesWithoutSettingIsDeleted_Returns200WithDeprecationWarning()
    {
        if (!_pg.Available) return;

        var (regionId, adminId, managerId) = await SeedRegionWithAdminAndManagerAsync("DEL");
        var adminClient = Client(adminId, UserRoles.SystemAdmin);
        var managerClient = Client(managerId, UserRoles.Manager);

        var lineId = await CreateLineAsync(managerClient, regionId, $"LN-DEL-{Guid.NewGuid():N}"[..14]);
        var emptyLineId = await CreateLineAsync(managerClient, regionId, $"LN-DE2-{Guid.NewGuid():N}"[..14]);
        var towerId = await CreateTowerAsync(managerClient, regionId, lineId, "TD1", 1, 10.77, 106.70);
        var droneId = await WithDbAsync(async db =>
        {
            var d = new Uav
            {
                Id = Guid.NewGuid(),
                UavCode = $"UAV-DEL-{Guid.NewGuid():N}"[..14],
                Name = "Drone Del",
                Model = "M300",
                AssignedRegionId = regionId,
                OperationalStatus = DroneOperationalStatus.Available
            };
            db.Uavs.Add(d);
            await db.SaveChangesAsync();
            return d.Id;
        });

        var delTower = await managerClient.DeleteAsync($"/api/v1/towers/{towerId}");
        delTower.StatusCode.Should().Be(HttpStatusCode.OK);
        (await delTower.Content.ReadAsStringAsync()).Should().ContainEquivalentOf("deprecated");

        var delLine = await managerClient.DeleteAsync($"/api/v1/lines/{emptyLineId}");
        delLine.StatusCode.Should().Be(HttpStatusCode.OK);
        (await delLine.Content.ReadAsStringAsync()).Should().ContainEquivalentOf("deprecated");

        var delDrone = await managerClient.DeleteAsync($"/api/v1/drones/{droneId}");
        delDrone.StatusCode.Should().Be(HttpStatusCode.OK);
        (await delDrone.Content.ReadAsStringAsync()).Should().ContainEquivalentOf("deprecated");

        // Còn tuyến `lineId` active -> vẫn giữ 409 REGION_HAS_ACTIVE_ASSETS cho DELETE /regions/{id}, khi tắt hết tuyến thì thành công.
        await PutJsonAsync(managerClient, $"/api/v1/lines/{lineId}", new
        {
            regionId, lineCode = $"LN-DEL-{Guid.NewGuid():N}"[..14], name = "Line Del", voltageKv = 110, isActive = false
        });
        var delRegion = await adminClient.DeleteAsync($"/api/v1/regions/{regionId}");
        delRegion.StatusCode.Should().Be(HttpStatusCode.OK);
        (await delRegion.Content.ReadAsStringAsync()).Should().ContainEquivalentOf("deprecated");

        // Không bản ghi nào bị IsDeleted=true; GET /{id} đều trả 200.
        (await adminClient.GetAsync($"/api/v1/towers/{towerId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await adminClient.GetAsync($"/api/v1/lines/{emptyLineId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await adminClient.GetAsync($"/api/v1/drones/{droneId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await adminClient.GetAsync($"/api/v1/regions/{regionId}")).StatusCode.Should().Be(HttpStatusCode.OK);

        var anyDeleted = await WithDbAsync(async db =>
            await db.Regions.IgnoreQueryFilters().AnyAsync(r => r.Id == regionId && r.IsDeleted)
            || await db.Towers.IgnoreQueryFilters().AnyAsync(t => t.Id == towerId && t.IsDeleted)
            || await db.TransmissionLines.IgnoreQueryFilters().AnyAsync(l => l.Id == emptyLineId && l.IsDeleted)
            || await db.Uavs.IgnoreQueryFilters().AnyAsync(u => u.Id == droneId && u.IsDeleted));
        anyDeleted.Should().BeFalse("BE-REQ-208: DELETE cũ tuyệt đối không được đặt IsDeleted=true");
    }

    [Fact]
    public async Task FR005_GisInfrastructure_ExcludesInactiveAssets()
    {
        if (!_pg.Available) return;

        var (regionId, _, managerId) = await SeedRegionWithAdminAndManagerAsync("GIS");
        var client = Client(managerId, UserRoles.Manager);
        var activeLineCode = $"LN-GA-{Guid.NewGuid():N}"[..14];
        var inactiveLineCode = $"LN-GI-{Guid.NewGuid():N}"[..14];
        var activeLineId = await CreateLineAsync(client, regionId, activeLineCode);
        var inactiveLineId = await CreateLineAsync(client, regionId, inactiveLineCode);

        var tActive = await CreateTowerAsync(client, regionId, activeLineId, "TGA1", 1, 10.770, 106.700);
        var tInactive = await CreateTowerAsync(client, regionId, activeLineId, "TGI1", 2, 10.772, 106.700);

        (await PutJsonAsync(client, $"/api/v1/towers/{tInactive}", new
        {
            regionId, transmissionLineId = activeLineId, towerCode = "TGI1", towerType = "Suspension",
            sequenceOrder = 2, latitude = 10.772, longitude = 106.700, isActive = false
        })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await PutJsonAsync(client, $"/api/v1/lines/{inactiveLineId}", new
        {
            regionId, lineCode = inactiveLineCode, name = "Inactive Line", voltageKv = 110, isActive = false
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        using var gisDoc = await ReadJsonAsync(await client.GetAsync($"/api/v1/gis/infrastructure?administrativeAreaId={regionId}"));
        var data = gisDoc.RootElement.GetProperty("data");
        var towerIds = data.GetProperty("towers").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        var lineIds = data.GetProperty("lines").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();

        towerIds.Should().Contain(tActive).And.NotContain(tInactive);
        lineIds.Should().Contain(activeLineId).And.NotContain(inactiveLineId);
    }

    [Fact]
    public async Task FR006_Rbac_TowerLineDrone_Deactivate_401_And_403_OutsideScope()
    {
        if (!_pg.Available) return;

        var (regionA, _, managerA) = await SeedRegionWithAdminAndManagerAsync("RBA");
        var (regionB, _, managerB) = await SeedRegionWithAdminAndManagerAsync("RBB");
        var clientA = Client(managerA, UserRoles.Manager);
        var clientB = Client(managerB, UserRoles.Manager);

        var lineCode = $"LN-RB-{Guid.NewGuid():N}"[..14];
        var lineId = await CreateLineAsync(clientA, regionA, lineCode);
        var towerId = await CreateTowerAsync(clientA, regionA, lineId, "TRB1", 1, 10.77, 106.70);
        var droneId = await WithDbAsync(async db =>
        {
            var d = new Uav
            {
                Id = Guid.NewGuid(),
                UavCode = $"UAV-RB-{Guid.NewGuid():N}"[..14],
                Name = "Drone RB",
                Model = "M300",
                AssignedRegionId = regionA,
                OperationalStatus = DroneOperationalStatus.Available
            };
            db.Uavs.Add(d);
            await db.SaveChangesAsync();
            return d.Id;
        });

        // Không JWT -> 401.
        (await PutJsonAsync(AnonymousClient(), $"/api/v1/towers/{towerId}", new { })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await PutJsonAsync(AnonymousClient(), $"/api/v1/drones/{droneId}", new { operationalStatus = "Unavailable" })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Manager vùng B thao tác tài sản vùng A -> 403.
        (await PutJsonAsync(clientB, $"/api/v1/towers/{towerId}", new
        {
            regionId = regionA, transmissionLineId = lineId, towerCode = "TRB1", towerType = "Suspension",
            sequenceOrder = 1, latitude = 10.77, longitude = 106.70, isActive = false
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await PutJsonAsync(clientB, $"/api/v1/lines/{lineId}", new
        {
            regionId = regionA, lineCode, name = "Line", voltageKv = 110, isActive = false
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await PutJsonAsync(clientB, $"/api/v1/drones/{droneId}", new { operationalStatus = "Unavailable" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Role thực thi -> 403.
        var tag = Guid.NewGuid().ToString("N")[..8];
        var inspectorId = await WithDbAsync(db => SeedUserSqlAsync(db, tag, UserRoles.Inspector, regionA));
        (await PutJsonAsync(Client(inspectorId, UserRoles.Inspector), $"/api/v1/drones/{droneId}", new { operationalStatus = "Unavailable" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}

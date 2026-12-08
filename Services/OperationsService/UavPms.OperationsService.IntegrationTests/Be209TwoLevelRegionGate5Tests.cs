using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.API.Hubs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-209 Gate 5 Integration Tests (OperationsService HTTP + JWT + PostgreSQL/PostGIS thật):
/// - FR-001 & FR-002: Phân cấp Region 2 cấp (City/Province <-> Ward/Commune), Region.Description (<=500, trim/nullable), 400 validation & 409 REGION_HAS_ACTIVE_ASSETS
/// - FR-003 & HC-02: 6 điểm chỉ nhận Cấp 2 IsActive=true (400 REGION_LEVEL_NOT_OPERATIONAL / 400 REGION_INACTIVE); dữ liệu cũ Cấp 1 vẫn đọc được & PUT /drones không đổi vùng được phép; không kế thừa cha->con
/// - FR-004 & HC-04: GET /regions lọc type/parentId, mặc định CreatedAt DESC, Id DESC, invalid type -> 400 REGION_TYPE_INVALID
/// - FR-005 (a/b): MissionLifecycleService.AssetsForRegion lọc IsActive; ProducesResponseType đầy đủ trên DELETE /drones/{id}, POST/PUT /regions
/// - FR-006 & HC-02: 401/403/404 chuẩn RBAC
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Spec", "BE-REQ-209")]
public sealed class Be209TwoLevelRegionGate5Tests : IDisposable
{
    private const string JwtSecret = "be209-gate5-signing-key-0123456789-abcdef";
    private const string JwtIssuer = "UavPms";
    private const string JwtAudience = "UavPmsClient";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly PostgresFixture _pg;
    private OpsPostgresApiFactory? _factory;

    public Be209TwoLevelRegionGate5Tests(PostgresFixture pg) => _pg = pg;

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

    private static async Task EnsureRolesAsync(ApplicationDbContext db)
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
        var email = $"{roleName.ToLowerInvariant()}-{tag}-{Guid.NewGuid():N}@be209.test";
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

    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string url, object body) =>
        client.PostAsJsonAsync(url, body, JsonOptions);

    private static Task<HttpResponseMessage> PutJsonAsync(HttpClient client, string url, object body) =>
        client.PutAsJsonAsync(url, body, JsonOptions);

    private static async Task<HttpResponseMessage> UploadCsvAsync(HttpClient client, string url, string csv)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
        form.Add(content, "file", "towers.csv");
        return await client.PostAsync(url, form);
    }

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

    // ---------------------------------------------------------------- FR-001 & FR-002

    [Fact]
    [Trait("Req", "FR-001")]
    [Trait("Req", "FR-002")]
    public async Task FR001_FR002_CreateAndUpdateRegion_TwoLevelHierarchy_And_Description_RoundTrip()
    {
        if (!_pg.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        var adminId = await WithDbAsync(db => SeedUserSqlAsync(db, tag, UserRoles.SystemAdmin, null));
        var adminClient = Client(adminId, UserRoles.SystemAdmin);

        // Tạo Cấp 1 với type chữ thường + description có khoảng trắng hai đầu -> chuẩn hóa PascalCase & trim.
        var createProvinceResp = await PostJsonAsync(adminClient, "/api/v1/regions", new
        {
            code = $"HCM-{tag}",
            name = "TP. Ho Chi Minh",
            type = "city",
            parentId = (Guid?)null,
            description = "  Khu vuc thanh pho truc thuoc trung uong  "
        });
        createProvinceResp.StatusCode.Should().Be(HttpStatusCode.Created, await createProvinceResp.Content.ReadAsStringAsync());
        Guid provinceId;
        using (var doc = await ReadJsonAsync(createProvinceResp))
        {
            var data = doc.RootElement.GetProperty("data");
            provinceId = data.GetProperty("id").GetGuid();
            data.GetProperty("type").GetString().Should().Be("City");
            data.GetProperty("parentId").ValueKind.Should().Be(JsonValueKind.Null);
            data.GetProperty("description").GetString().Should().Be("Khu vuc thanh pho truc thuoc trung uong");
        }

        // Tạo Cấp 2 với description toàn khoảng trắng -> lưu null.
        var createWardResp = await PostJsonAsync(adminClient, "/api/v1/regions", new
        {
            code = $"BN-{tag}",
            name = "Phuong Ben Nghe",
            type = "ward",
            parentId = provinceId,
            description = "   "
        });
        createWardResp.StatusCode.Should().Be(HttpStatusCode.Created, await createWardResp.Content.ReadAsStringAsync());
        Guid wardId;
        using (var doc = await ReadJsonAsync(createWardResp))
        {
            var data = doc.RootElement.GetProperty("data");
            wardId = data.GetProperty("id").GetGuid();
            data.GetProperty("type").GetString().Should().Be("Ward");
            data.GetProperty("parentId").GetGuid().Should().Be(provinceId);
            data.GetProperty("description").ValueKind.Should().Be(JsonValueKind.Null);
        }

        // GET /{id} & GET /regions đều trả đủ type, parentId, description.
        using (var detailDoc = await ReadJsonAsync(await adminClient.GetAsync($"/api/v1/regions/{provinceId}")))
        {
            var data = detailDoc.RootElement.GetProperty("data");
            data.GetProperty("type").GetString().Should().Be("City");
            data.GetProperty("description").GetString().Should().Be("Khu vuc thanh pho truc thuoc trung uong");
        }

        using (var listDoc = await ReadJsonAsync(await adminClient.GetAsync("/api/v1/regions?page=1&pageSize=100")))
        {
            var wardItem = listDoc.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
                .Single(x => x.GetProperty("id").GetGuid() == wardId);
            wardItem.GetProperty("type").GetString().Should().Be("Ward");
            wardItem.GetProperty("parentId").GetGuid().Should().Be(provinceId);
            wardItem.GetProperty("description").ValueKind.Should().Be(JsonValueKind.Null);
        }

        // PUT đổi sang Commune + đặt description mới, rồi cập nhật rỗng về null.
        var updateResp1 = await PutJsonAsync(adminClient, $"/api/v1/regions/{wardId}", new
        {
            code = $"XA-{tag}",
            name = "Xa Can Thanh",
            type = "commune",
            parentId = provinceId,
            description = "  Mo ta cap xa  "
        });
        updateResp1.StatusCode.Should().Be(HttpStatusCode.OK, await updateResp1.Content.ReadAsStringAsync());
        using (var doc = await ReadJsonAsync(updateResp1))
        {
            var data = doc.RootElement.GetProperty("data");
            data.GetProperty("type").GetString().Should().Be("Commune");
            data.GetProperty("parentId").GetGuid().Should().Be(provinceId);
            data.GetProperty("description").GetString().Should().Be("Mo ta cap xa");
        }

        var updateResp2 = await PutJsonAsync(adminClient, $"/api/v1/regions/{wardId}", new
        {
            code = $"XA-{tag}",
            name = "Xa Can Thanh",
            type = "Commune",
            parentId = provinceId,
            description = ""
        });
        updateResp2.StatusCode.Should().Be(HttpStatusCode.OK, await updateResp2.Content.ReadAsStringAsync());
        using (var doc = await ReadJsonAsync(updateResp2))
        {
            doc.RootElement.GetProperty("data").GetProperty("description").ValueKind.Should().Be(JsonValueKind.Null);
        }
    }

    [Fact]
    [Trait("Req", "FR-002")]
    public async Task FR002_CreateAndUpdateRegion_ValidationErrors_DescriptionMaxLength_And_TypeChange409()
    {
        if (!_pg.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        var (adminId, provinceId, inactiveProvinceId, wardId, activeLineId) = await WithDbAsync(async db =>
        {
            var aId = await SeedUserSqlAsync(db, tag, UserRoles.SystemAdmin, null);
            var prov = new Region { Id = Guid.NewGuid(), Code = $"P-{tag}", Name = "Tinh 1", Type = "Province", IsActive = true };
            var inactiveProv = new Region { Id = Guid.NewGuid(), Code = $"PI-{tag}", Name = "Tinh Ngung", Type = "Province", IsActive = false };
            var ward = new Region { Id = Guid.NewGuid(), Code = $"W-{tag}", Name = "Phuong 1", Type = "Ward", ParentId = prov.Id, IsActive = true };
            var line = new TransmissionLine { Id = Guid.NewGuid(), RegionId = ward.Id, LineCode = $"LN-{tag}", Name = "Line 209", VoltageKv = 110, IsActive = true };
            db.Regions.AddRange(prov, inactiveProv, ward);
            db.TransmissionLines.Add(line);
            await db.SaveChangesAsync();
            return (aId, prov.Id, inactiveProv.Id, ward.Id, line.Id);
        });
        _ = activeLineId;
        var adminClient = Client(adminId, UserRoles.SystemAdmin);

        // (a) Thiếu hoặc sai type -> 400 REGION_TYPE_INVALID.
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/regions", new { code = $"BAD1-{tag}", name = "Bad 1", type = "" }),
            HttpStatusCode.BadRequest, "REGION_TYPE_INVALID");
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/regions", new { code = $"BAD2-{tag}", name = "Bad 2", type = "District" }),
            HttpStatusCode.BadRequest, "REGION_TYPE_INVALID");
        await AssertErrorAsync(
            await PutJsonAsync(adminClient, $"/api/v1/regions/{wardId}", new { code = $"W-{tag}", name = "Phuong 1", type = "District", parentId = provinceId }),
            HttpStatusCode.BadRequest, "REGION_TYPE_INVALID");

        // (b) Cấp 1 truyền parentId != null -> 400 REGION_PARENT_INVALID.
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/regions", new { code = $"C1P-{tag}", name = "Tinh Co Cha", type = "Province", parentId = provinceId }),
            HttpStatusCode.BadRequest, "REGION_PARENT_INVALID");
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/regions", new { code = $"C1E-{tag}", name = "Tinh Empty", type = "City", parentId = Guid.Empty }),
            HttpStatusCode.BadRequest, "REGION_PARENT_INVALID");

        // (c) Cấp 2 thiếu parentId -> 400 REGION_PARENT_REQUIRED.
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/regions", new { code = $"WNP-{tag}", name = "Phuong Khong Cha", type = "Ward", parentId = (Guid?)null }),
            HttpStatusCode.BadRequest, "REGION_PARENT_REQUIRED");
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/regions", new { code = $"WEP-{tag}", name = "Phuong Empty Cha", type = "Commune", parentId = Guid.Empty }),
            HttpStatusCode.BadRequest, "REGION_PARENT_REQUIRED");

        // (d) Cấp 2 parent trỏ tới Cấp 2, không tồn tại, IsActive=false, hoặc tự trỏ chính mình -> 400 REGION_PARENT_INVALID.
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/regions", new { code = $"WC2-{tag}", name = "Cha Cap 2", type = "Ward", parentId = wardId }),
            HttpStatusCode.BadRequest, "REGION_PARENT_INVALID");
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/regions", new { code = $"WNF-{tag}", name = "Cha Khong Ton Tai", type = "Ward", parentId = Guid.NewGuid() }),
            HttpStatusCode.BadRequest, "REGION_PARENT_INVALID");
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/regions", new { code = $"WIN-{tag}", name = "Cha Inactive", type = "Ward", parentId = inactiveProvinceId }),
            HttpStatusCode.BadRequest, "REGION_PARENT_INVALID");
        await AssertErrorAsync(
            await PutJsonAsync(adminClient, $"/api/v1/regions/{wardId}", new { code = $"W-{tag}", name = "Tu Tro", type = "Ward", parentId = wardId }),
            HttpStatusCode.BadRequest, "REGION_PARENT_INVALID");

        // (e) Description > 500 ký tự -> 400 Bad Request (cả POST và PUT).
        var over500 = new string('A', 501);
        var postLongDesc = await PostJsonAsync(adminClient, "/api/v1/regions", new
        {
            code = $"DESC-{tag}",
            name = "Mo ta dai",
            type = "Province",
            parentId = (Guid?)null,
            description = over500
        });
        postLongDesc.StatusCode.Should().Be(HttpStatusCode.BadRequest, await postLongDesc.Content.ReadAsStringAsync());

        var putLongDesc = await PutJsonAsync(adminClient, $"/api/v1/regions/{wardId}", new
        {
            code = $"W-{tag}",
            name = "Phuong 1",
            type = "Ward",
            parentId = provinceId,
            description = over500
        });
        putLongDesc.StatusCode.Should().Be(HttpStatusCode.BadRequest, await putLongDesc.Content.ReadAsStringAsync());

        // (f) PUT đổi Cấp 2 -> Cấp 1 khi còn tài sản active -> 409 REGION_HAS_ACTIVE_ASSETS.
        await AssertErrorAsync(
            await PutJsonAsync(adminClient, $"/api/v1/regions/{wardId}", new
            {
                code = $"W-{tag}",
                name = "Phuong 1",
                type = "Province",
                parentId = (Guid?)null
            }),
            HttpStatusCode.Conflict, "REGION_HAS_ACTIVE_ASSETS");

        // PUT đổi Cấp 1 -> Cấp 2 khi còn vùng con active -> 409 REGION_HAS_ACTIVE_ASSETS.
        var otherProvinceResp = await PostJsonAsync(adminClient, "/api/v1/regions", new
        {
            code = $"P2-{tag}",
            name = "Tinh 2",
            type = "Province"
        });
        var otherProvinceId = (await ReadJsonAsync(otherProvinceResp)).RootElement.GetProperty("data").GetProperty("id").GetGuid();
        await AssertErrorAsync(
            await PutJsonAsync(adminClient, $"/api/v1/regions/{provinceId}", new
            {
                code = $"P-{tag}",
                name = "Tinh 1",
                type = "Ward",
                parentId = otherProvinceId
            }),
            HttpStatusCode.Conflict, "REGION_HAS_ACTIVE_ASSETS");

        // (g) PUT không tồn tại -> 404.
        var notFoundResp = await PutJsonAsync(adminClient, $"/api/v1/regions/{Guid.NewGuid()}", new
        {
            code = $"NF-{tag}",
            name = "Khong ton tai",
            type = "Province"
        });
        notFoundResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---------------------------------------------------------------- FR-003 & HC-02

    [Fact]
    [Trait("Req", "FR-003")]
    [Trait("Req", "HC-02")]
    public async Task FR003_HC02_OperationalAssignment_Level1Blocked400_InactiveBlocked400_And_LegacyReadAllowed()
    {
        if (!_pg.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        var seed = await WithDbAsync(async db =>
        {
            var province = new Region { Id = Guid.NewGuid(), Code = $"P-{tag}", Name = "TP Ho Chi Minh", Type = "Province", IsActive = true };
            var activeWard = new Region { Id = Guid.NewGuid(), Code = $"WA-{tag}", Name = "Phuong Active", Type = "Ward", ParentId = province.Id, IsActive = true };
            var inactiveWard = new Region { Id = Guid.NewGuid(), Code = $"WI-{tag}", Name = "Phuong Inactive", Type = "Ward", ParentId = province.Id, IsActive = false };
            db.Regions.AddRange(province, activeWard, inactiveWard);
            await db.SaveChangesAsync();

            var adminId = await SeedUserSqlAsync(db, tag, UserRoles.SystemAdmin, null);
            var legacyManagerId = await SeedUserSqlAsync(db, $"LM-{tag}", UserRoles.Manager, province.Id);
            var targetUserId = await SeedUserSqlAsync(db, $"TG-{tag}", UserRoles.Inspector, null);

            // Seed dữ liệu cũ gắn trực tiếp vào Cấp 1 (Province) + tuyến trên vùng Ward inactive cho test import/project.
            var legacyLine = new TransmissionLine { Id = Guid.NewGuid(), RegionId = province.Id, LineCode = $"LN-L1-{tag}", Name = "Legacy Line", VoltageKv = 110, IsActive = true };
            var legacyTower = new Tower { Id = Guid.NewGuid(), RegionId = province.Id, TransmissionLineId = legacyLine.Id, TowerCode = "T-L1-1", SequenceOrder = 1, IsActive = true, Geom = new Point(106.70, 10.77) { SRID = 4326 } };
            var legacyDrone = new Uav { Id = Guid.NewGuid(), UavCode = $"UAV-L1-{tag}", Name = "Legacy Drone", Model = "M300", AssignedRegionId = province.Id, OperationalStatus = DroneOperationalStatus.Available, TechnicalHealth = TechnicalHealth.Healthy };
            var legacyProject = new InspectionProject
            {
                Id = Guid.NewGuid(),
                ProjectCode = $"PRJ-L1-{tag}",
                Name = "Legacy Project",
                RegionId = province.Id,
                ManagerId = legacyManagerId,
                Status = InspectionProjectStatus.Active,
                StartDate = DateTime.UtcNow.AddDays(-1),
                EndDate = DateTime.UtcNow.AddDays(10)
            };
            var legacyAssessment = new PreMissionAssessment
            {
                Id = Guid.NewGuid(),
                ProjectId = legacyProject.Id,
                ManagerId = legacyManagerId,
                RegionId = province.Id,
                PlannedStart = DateTime.UtcNow.AddDays(1),
                PlannedEnd = DateTime.UtcNow.AddDays(2),
                Status = PreMissionAssessmentStatus.Completed
            };
            var legacyMission = new Mission
            {
                Id = Guid.NewGuid(),
                MissionCode = $"MS-L1-{tag}",
                Title = "Legacy Mission",
                ProjectId = legacyProject.Id,
                PreMissionAssessmentId = legacyAssessment.Id,
                ManagerId = legacyManagerId,
                RegionId = province.Id,
                UavId = legacyDrone.Id,
                Status = MissionStatus.Completed
            };

            var inactiveLine = new TransmissionLine { Id = Guid.NewGuid(), RegionId = inactiveWard.Id, LineCode = $"LN-IN-{tag}", Name = "Inactive Ward Line", VoltageKv = 110, IsActive = true };
            var inactiveProject = new InspectionProject
            {
                Id = Guid.NewGuid(),
                ProjectCode = $"PRJ-IN-{tag}",
                Name = "Inactive Ward Project",
                RegionId = inactiveWard.Id,
                ManagerId = adminId,
                Status = InspectionProjectStatus.Active,
                StartDate = DateTime.UtcNow.AddDays(-1),
                EndDate = DateTime.UtcNow.AddDays(10)
            };

            db.TransmissionLines.AddRange(legacyLine, inactiveLine);
            db.Towers.Add(legacyTower);
            db.Uavs.Add(legacyDrone);
            db.InspectionProjects.AddRange(legacyProject, inactiveProject);
            db.PreMissionAssessments.Add(legacyAssessment);
            db.Missions.Add(legacyMission);
            await db.SaveChangesAsync();

            return new
            {
                ProvinceId = province.Id,
                ActiveWardId = activeWard.Id,
                InactiveWardId = inactiveWard.Id,
                AdminId = adminId,
                LegacyManagerId = legacyManagerId,
                TargetUserId = targetUserId,
                LegacyLineId = legacyLine.Id,
                LegacyLineCode = legacyLine.LineCode,
                LegacyTowerId = legacyTower.Id,
                LegacyDroneId = legacyDrone.Id,
                LegacyProjectId = legacyProject.Id,
                LegacyMissionId = legacyMission.Id,
                InactiveLineId = inactiveLine.Id,
                InactiveLineCode = inactiveLine.LineCode,
                InactiveProjectId = inactiveProject.Id
            };
        });

        var adminClient = Client(seed.AdminId, UserRoles.SystemAdmin);
        var legacyManagerClient = Client(seed.LegacyManagerId, UserRoles.Manager);

        // 1) Dữ liệu cũ gắn Cấp 1 vẫn ĐỌC được bình thường (200 OK).
        (await legacyManagerClient.GetAsync($"/api/v1/drones/{seed.LegacyDroneId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await legacyManagerClient.GetAsync($"/api/v1/lines/{seed.LegacyLineId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await legacyManagerClient.GetAsync($"/api/v1/towers/{seed.LegacyTowerId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await legacyManagerClient.GetAsync($"/api/v1/projects/{seed.LegacyProjectId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await legacyManagerClient.GetAsync($"/api/v1/missions/{seed.LegacyMissionId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await adminClient.GetAsync($"/api/v1/users/{seed.LegacyManagerId}/geographic-scopes")).StatusCode.Should().Be(HttpStatusCode.OK);

        // 2) PUT /drones/{id} của UAV cũ KHÔNG gửi assignedRegionId (chỉ đổi tên / ngừng hoạt động) vẫn 200 OK.
        var updateLegacyDroneNoRegion = await PutJsonAsync(adminClient, $"/api/v1/drones/{seed.LegacyDroneId}", new
        {
            name = "Legacy Drone Updated",
            operationalStatus = "Unavailable"
        });
        updateLegacyDroneNoRegion.StatusCode.Should().Be(HttpStatusCode.OK, await updateLegacyDroneNoRegion.Content.ReadAsStringAsync());

        // 3) Không kế thừa quyền từ vùng cha Cấp 1 xuống vùng con Cấp 2 (C-02 R3): Manager chỉ có scope provinceId -> 403 trên activeWardId.
        var inheritAttempt = await PostJsonAsync(legacyManagerClient, "/api/v1/lines", new
        {
            regionId = seed.ActiveWardId,
            lineCode = $"LN-INH-{tag}",
            name = "No Inherit",
            voltageKv = 110
        });
        inheritAttempt.StatusCode.Should().Be(HttpStatusCode.Forbidden, await inheritAttempt.Content.ReadAsStringAsync());

        // 4) Gắn vào Cấp 1 (Province) ở đủ 6 điểm đầu vào -> 400 REGION_LEVEL_NOT_OPERATIONAL.
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/lines", new { regionId = seed.ProvinceId, lineCode = $"LN-C1-{tag}", name = "L1", voltageKv = 110 }),
            HttpStatusCode.BadRequest, "REGION_LEVEL_NOT_OPERATIONAL");
        await AssertErrorAsync(
            await PutJsonAsync(adminClient, $"/api/v1/lines/{seed.LegacyLineId}", new { regionId = seed.ProvinceId, lineCode = seed.LegacyLineCode, name = "L1 Upd", voltageKv = 110, isActive = true }),
            HttpStatusCode.BadRequest, "REGION_LEVEL_NOT_OPERATIONAL");

        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/towers", new { regionId = seed.ProvinceId, transmissionLineId = seed.LegacyLineId, towerCode = "T-C1", towerType = "Suspension", sequenceOrder = 2, latitude = 10.78, longitude = 106.71 }),
            HttpStatusCode.BadRequest, "REGION_LEVEL_NOT_OPERATIONAL");
        await AssertErrorAsync(
            await PutJsonAsync(adminClient, $"/api/v1/towers/{seed.LegacyTowerId}", new { regionId = seed.ProvinceId, transmissionLineId = seed.LegacyLineId, towerCode = "T-L1-1", towerType = "Suspension", sequenceOrder = 1, latitude = 10.77, longitude = 106.70, isActive = true }),
            HttpStatusCode.BadRequest, "REGION_LEVEL_NOT_OPERATIONAL");
        var importLevel1Csv = $"""
            TransmissionLineCode,TowerCode,Latitude,Longitude,TowerType,Address
            {seed.LegacyLineCode},T-IMP-L1,10.7810,106.7110,Suspension,Addr
            """;
        await AssertErrorAsync(
            await UploadCsvAsync(adminClient, "/api/v1/towers/import", importLevel1Csv),
            HttpStatusCode.BadRequest, "REGION_LEVEL_NOT_OPERATIONAL");

        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/projects", new { projectCode = $"P-C1-{tag}", name = "Prj L1", regionId = seed.ProvinceId, startDate = DateTime.UtcNow.AddDays(1), endDate = DateTime.UtcNow.AddDays(5), transmissionLineIds = new[] { seed.LegacyLineId } }),
            HttpStatusCode.BadRequest, "REGION_LEVEL_NOT_OPERATIONAL");
        await AssertErrorAsync(
            await PutJsonAsync(adminClient, $"/api/v1/projects/{seed.LegacyProjectId}", new { projectCode = $"PRJ-L1-{tag}", name = "Prj L1 Upd", regionId = seed.ProvinceId, startDate = DateTime.UtcNow.AddDays(-1), endDate = DateTime.UtcNow.AddDays(12) }),
            HttpStatusCode.BadRequest, "REGION_LEVEL_NOT_OPERATIONAL");

        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/drones", new { code = $"UAV-C1-{tag}", name = "Uav L1", model = "M300", assignedRegionId = seed.ProvinceId }),
            HttpStatusCode.BadRequest, "REGION_LEVEL_NOT_OPERATIONAL");
        await AssertErrorAsync(
            await PutJsonAsync(adminClient, $"/api/v1/drones/{seed.LegacyDroneId}", new { assignedRegionId = seed.ProvinceId }),
            HttpStatusCode.BadRequest, "REGION_LEVEL_NOT_OPERATIONAL");

        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/pre-mission-assessments", new { regionId = seed.ProvinceId, projectId = seed.LegacyProjectId, plannedStart = DateTime.UtcNow.AddDays(1), plannedEnd = DateTime.UtcNow.AddDays(2), towerIds = new[] { seed.LegacyTowerId }, inspectorCount = 1, analystCount = 1, technicianCount = 1, maxDronesLimit = 1 }),
            HttpStatusCode.BadRequest, "REGION_LEVEL_NOT_OPERATIONAL");

        await AssertErrorAsync(
            await PutJsonAsync(adminClient, $"/api/v1/users/{seed.TargetUserId}/geographic-scopes", new { regionIds = new[] { seed.ProvinceId } }),
            HttpStatusCode.BadRequest, "REGION_LEVEL_NOT_OPERATIONAL");

        // 5) Gắn vào vùng Cấp 2 IsActive = false -> 400 REGION_INACTIVE tại cả 6 điểm đầu vào.
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/lines", new { regionId = seed.InactiveWardId, lineCode = $"LN-I2-{tag}", name = "L Inactive", voltageKv = 110 }),
            HttpStatusCode.BadRequest, "REGION_INACTIVE");
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/towers", new { regionId = seed.InactiveWardId, transmissionLineId = seed.InactiveLineId, towerCode = "T-IN-1", towerType = "Suspension", sequenceOrder = 1, latitude = 10.78, longitude = 106.71 }),
            HttpStatusCode.BadRequest, "REGION_INACTIVE");
        var importInactiveCsv = $"""
            TransmissionLineCode,TowerCode,Latitude,Longitude,TowerType,Address
            {seed.InactiveLineCode},T-IMP-IN,10.7820,106.7120,Suspension,Addr
            """;
        await AssertErrorAsync(
            await UploadCsvAsync(adminClient, "/api/v1/towers/import", importInactiveCsv),
            HttpStatusCode.BadRequest, "REGION_INACTIVE");
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/projects", new { projectCode = $"P-I2-{tag}", name = "Prj Inactive", regionId = seed.InactiveWardId, startDate = DateTime.UtcNow.AddDays(1), endDate = DateTime.UtcNow.AddDays(5), transmissionLineIds = new[] { seed.InactiveLineId } }),
            HttpStatusCode.BadRequest, "REGION_INACTIVE");
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/drones", new { code = $"UAV-I2-{tag}", name = "Uav Inactive", model = "M300", assignedRegionId = seed.InactiveWardId }),
            HttpStatusCode.BadRequest, "REGION_INACTIVE");
        await AssertErrorAsync(
            await PostJsonAsync(adminClient, "/api/v1/pre-mission-assessments", new { regionId = seed.InactiveWardId, projectId = seed.InactiveProjectId, plannedStart = DateTime.UtcNow.AddDays(1), plannedEnd = DateTime.UtcNow.AddDays(2), towerIds = Array.Empty<Guid>(), inspectorCount = 1, analystCount = 1, technicianCount = 1, maxDronesLimit = 1 }),
            HttpStatusCode.BadRequest, "REGION_INACTIVE");
        await AssertErrorAsync(
            await PutJsonAsync(adminClient, $"/api/v1/users/{seed.TargetUserId}/geographic-scopes", new { regionIds = new[] { seed.InactiveWardId } }),
            HttpStatusCode.BadRequest, "REGION_INACTIVE");
    }

    // ---------------------------------------------------------------- FR-004 & HC-04

    [Fact]
    [Trait("Req", "FR-004")]
    [Trait("Req", "HC-04")]
    public async Task FR004_HC04_GetRegions_FilterTypeAndParentId_DefaultDesc_And_InvalidType400()
    {
        if (!_pg.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        var baseTime = DateTime.UtcNow.AddHours(-1);
        var (adminId, p1Id, p2Id, wOldId, wNewInactiveId, c1Id) = await WithDbAsync(async db =>
        {
            var aId = await SeedUserSqlAsync(db, tag, UserRoles.SystemAdmin, null);
            var p1 = new Region { Id = Guid.NewGuid(), Code = $"P1-{tag}", Name = "Tinh 1", Type = "Province", CreatedAt = baseTime };
            var p2 = new Region { Id = Guid.NewGuid(), Code = $"P2-{tag}", Name = "Thanh Pho 2", Type = "City", CreatedAt = baseTime.AddMinutes(1) };
            var wOld = new Region { Id = Guid.NewGuid(), Code = $"WO-{tag}", Name = "Phuong Cu", Type = "Ward", ParentId = p1.Id, IsActive = true, CreatedAt = baseTime.AddMinutes(2) };
            var c1 = new Region { Id = Guid.NewGuid(), Code = $"CM-{tag}", Name = "Xa 1", Type = "Commune", ParentId = p1.Id, IsActive = true, CreatedAt = baseTime.AddMinutes(3) };
            var wNewInactive = new Region { Id = Guid.NewGuid(), Code = $"WN-{tag}", Name = "Phuong Moi", Type = "Ward", ParentId = p1.Id, IsActive = false, CreatedAt = baseTime.AddMinutes(4) };
            var wOther = new Region { Id = Guid.NewGuid(), Code = $"WX-{tag}", Name = "Phuong P2", Type = "Ward", ParentId = p2.Id, IsActive = true, CreatedAt = baseTime.AddMinutes(5) };

            db.Regions.AddRange(p1, p2, wOld, c1, wNewInactive, wOther);
            await db.SaveChangesAsync();
            return (aId, p1.Id, p2.Id, wOld.Id, wNewInactive.Id, c1.Id);
        });
        _ = p2Id;
        _ = c1Id;

        var adminClient = Client(adminId, UserRoles.SystemAdmin);

        // Lọc type=ward (case-insensitive) + parentId={p1Id} mặc định chỉ lấy active -> đúng 1 bản ghi wOldId.
        using (var activeDoc = await ReadJsonAsync(await adminClient.GetAsync($"/api/v1/regions?type=ward&parentId={p1Id}&page=1&pageSize=20")))
        {
            var ids = activeDoc.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
                .Select(x => x.GetProperty("id").GetGuid()).ToList();
            ids.Should().Equal(wOldId);
        }

        // Thêm includeInactive=true -> trả cả wNewInactiveId và wOldId, thứ tự CreatedAt DESC, Id DESC (mới nhất trước).
        using (var allDoc = await ReadJsonAsync(await adminClient.GetAsync($"/api/v1/regions?type=Ward&parentId={p1Id}&includeInactive=true&page=1&pageSize=20")))
        {
            var ids = allDoc.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
                .Select(x => x.GetProperty("id").GetGuid()).ToList();
            ids.Should().Equal(wNewInactiveId, wOldId);
        }

        // Truyền type không hợp lệ -> 400 REGION_TYPE_INVALID.
        await AssertErrorAsync(
            await adminClient.GetAsync("/api/v1/regions?type=District"),
            HttpStatusCode.BadRequest, "REGION_TYPE_INVALID");
    }

    // ---------------------------------------------------------------- FR-005 (a) & (b)

    [Fact]
    [Trait("Req", "FR-005")]
    public async Task FR005a_MissionAssetsForRegion_ExcludesInactiveTowers()
    {
        if (!_pg.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        var (adminId, missionId, activeTowerId, inactiveTowerId) = await WithDbAsync(async db =>
        {
            var province = new Region { Id = Guid.NewGuid(), Code = $"P5-{tag}", Name = "Tinh 5", Type = "Province", IsActive = true };
            var ward = new Region { Id = Guid.NewGuid(), Code = $"W5-{tag}", Name = "Phuong 5", Type = "Ward", ParentId = province.Id, IsActive = true };
            db.Regions.AddRange(province, ward);
            await db.SaveChangesAsync();

            var aId = await SeedUserSqlAsync(db, tag, UserRoles.SystemAdmin, null);
            var line = new TransmissionLine { Id = Guid.NewGuid(), RegionId = ward.Id, LineCode = $"LN5-{tag}", Name = "Line 5", VoltageKv = 110, IsActive = true };
            var activeTower = new Tower { Id = Guid.NewGuid(), RegionId = ward.Id, TransmissionLineId = line.Id, TowerCode = "T5-ACT", SequenceOrder = 1, IsActive = true, Geom = new Point(106.70, 10.77) { SRID = 4326 } };
            var inactiveTower = new Tower { Id = Guid.NewGuid(), RegionId = ward.Id, TransmissionLineId = line.Id, TowerCode = "T5-INACT", SequenceOrder = 2, IsActive = false, Geom = new Point(106.71, 10.78) { SRID = 4326 } };
            var project = new InspectionProject
            {
                Id = Guid.NewGuid(),
                ProjectCode = $"PRJ5-{tag}",
                Name = "Prj 5",
                RegionId = ward.Id,
                ManagerId = aId,
                Status = InspectionProjectStatus.Active,
                StartDate = DateTime.UtcNow.AddDays(-1),
                EndDate = DateTime.UtcNow.AddDays(5)
            };
            var mission = new Mission
            {
                Id = Guid.NewGuid(),
                MissionCode = $"MS5-{tag}",
                Title = "Scope Resolve Mission",
                ProjectId = project.Id,
                ManagerId = aId,
                RegionId = ward.Id,
                Status = MissionStatus.Draft
            };
            db.TransmissionLines.Add(line);
            db.Towers.AddRange(activeTower, inactiveTower);
            db.InspectionProjects.Add(project);
            db.Missions.Add(mission);
            await db.SaveChangesAsync();

            return (aId, mission.Id, activeTower.Id, inactiveTower.Id);
        });

        var adminClient = Client(adminId, UserRoles.SystemAdmin);
        var resolveResp = await PostJsonAsync(adminClient, $"/api/v1/missions/{missionId}/scope/resolve", new { boundaryWkt = "" });
        resolveResp.StatusCode.Should().Be(HttpStatusCode.OK, await resolveResp.Content.ReadAsStringAsync());

        using var doc = await ReadJsonAsync(resolveResp);
        var returnedIds = doc.RootElement.GetProperty("data").EnumerateArray()
            .Select(x => x.GetProperty("id").GetGuid()).ToList();

        returnedIds.Should().Contain(activeTowerId);
        returnedIds.Should().NotContain(inactiveTowerId);
    }

    [Fact]
    [Trait("Req", "FR-005")]
    [Trait("Req", "HC-04")]
    public void FR005b_HC04_Controllers_HaveRequiredProducesResponseTypeAttributes()
    {
        var deleteDrone = typeof(DronesController).GetMethod(nameof(DronesController.DeleteDrone))!;
        var deleteDroneCodes = deleteDrone.GetCustomAttributes(typeof(ProducesResponseTypeAttribute), false)
            .Cast<ProducesResponseTypeAttribute>().Select(a => a.StatusCode).ToHashSet();
        deleteDroneCodes.Should().Contain([200, 400, 401, 403, 404, 409]);

        var createRegion = typeof(RegionController).GetMethod(nameof(RegionController.Create))!;
        var createRegionCodes = createRegion.GetCustomAttributes(typeof(ProducesResponseTypeAttribute), false)
            .Cast<ProducesResponseTypeAttribute>().Select(a => a.StatusCode).ToHashSet();
        createRegionCodes.Should().Contain([201, 400, 401, 403, 409]);

        var updateRegion = typeof(RegionController).GetMethod(nameof(RegionController.Update))!;
        var updateRegionCodes = updateRegion.GetCustomAttributes(typeof(ProducesResponseTypeAttribute), false)
            .Cast<ProducesResponseTypeAttribute>().Select(a => a.StatusCode).ToHashSet();
        updateRegionCodes.Should().Contain([200, 400, 401, 403, 404, 409]);
    }

    // ---------------------------------------------------------------- FR-006 & HC-02

    [Fact]
    [Trait("Req", "FR-006")]
    [Trait("Req", "HC-02")]
    public async Task FR006_HC02_Regions_Auth401_Rbac403_And_GetById404()
    {
        if (!_pg.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        var (provinceId, managerId, inspectorId, analystId, techId) = await WithDbAsync(async db =>
        {
            var prov = new Region { Id = Guid.NewGuid(), Code = $"P6-{tag}", Name = "Tinh 6", Type = "Province", IsActive = true };
            db.Regions.Add(prov);
            await db.SaveChangesAsync();

            return (
                prov.Id,
                await SeedUserSqlAsync(db, tag, UserRoles.Manager, prov.Id),
                await SeedUserSqlAsync(db, tag, UserRoles.Inspector, prov.Id),
                await SeedUserSqlAsync(db, tag, UserRoles.Analyst, prov.Id),
                await SeedUserSqlAsync(db, tag, UserRoles.Technician, prov.Id)
            );
        });

        var anon = AnonymousClient();
        (await anon.GetAsync("/api/v1/regions")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await PostJsonAsync(anon, "/api/v1/regions", new { code = "X", name = "X", type = "Province" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await PutJsonAsync(anon, $"/api/v1/regions/{provinceId}", new { code = "X", name = "X", type = "Province" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // POST /regions: Manager, Inspector, Analyst, Technician -> 403.
        foreach (var (uid, role) in new[]
        {
            (managerId, UserRoles.Manager),
            (inspectorId, UserRoles.Inspector),
            (analystId, UserRoles.Analyst),
            (techId, UserRoles.Technician)
        })
        {
            var resp = await PostJsonAsync(Client(uid, role), "/api/v1/regions", new
            {
                code = $"NO-{tag}",
                name = "Denied",
                type = "Province"
            });
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{role} không được tạo vùng");
        }

        // PUT /regions/{id}: Inspector, Analyst, Technician -> 403.
        foreach (var (uid, role) in new[]
        {
            (inspectorId, UserRoles.Inspector),
            (analystId, UserRoles.Analyst),
            (techId, UserRoles.Technician)
        })
        {
            var resp = await PutJsonAsync(Client(uid, role), $"/api/v1/regions/{provinceId}", new
            {
                code = $"P6-{tag}",
                name = "Denied",
                type = "Province"
            });
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{role} không được sửa vùng");
        }

        // GET /regions/{id} không tồn tại -> 404.
        (await Client(managerId, UserRoles.Manager).GetAsync($"/api/v1/regions/{Guid.NewGuid()}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}

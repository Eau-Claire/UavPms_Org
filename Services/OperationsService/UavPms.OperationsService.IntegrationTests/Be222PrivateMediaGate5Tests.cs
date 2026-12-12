using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NetTopologySuite.Geometries;
using Npgsql;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-222 Gate 5 Integration Tests (PostgreSQL + JWT + real MinIO container):
/// - FR-001: Mọi response trả URL media do hệ thống quản lý phải phát URL HTTPS/HTTP ký trực tiếp bằng browser PublicBaseUrl
///   sau khi kiểm role, vùng và phân công; URL ngoài phạm vi (/images/, host ngoài) giữ nguyên.
/// - FR-002 / FR-004: Bucket tạo mới không bật anonymous read (GET ẩn danh -> 403), URL ký đọc 200 và hỗ trợ HTTP Range 206,
///   TTL mặc định 600s và override TTL hết hạn -> 403, re-fetch cấp URL mới khi còn quyền và từ chối khi thu hồi quyền.
/// - FR-003: Không lưu URL ký vào DB hoặc Outbox.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class Be222PrivateMediaGate5Tests(PostgresFixture pg) : IDisposable
{
    private const string InternalEndpoint = "internal-minio:9000";
    private const string BrowserBaseUrl = "https://browser-cdn.uavpms.local:8443";
    private const string TestBucket = "uav-media";
    private readonly List<WebApplicationFactory<MissionController>> _factories = [];

    public void Dispose()
    {
        foreach (var f in _factories)
        {
            f.Dispose();
        }
        StorageKeys.Configure(null);
    }

    private OpsSignedApiFactory CreateApiFactory(int? expirySeconds = null, string? endpointOverride = null, string? publicBaseOverride = null, string? bucketOverride = null, bool useRealMinio = false)
    {
        var f = new OpsSignedApiFactory(
            pg.ConnectionString,
            endpointOverride ?? InternalEndpoint,
            publicBaseOverride ?? BrowserBaseUrl,
            bucketOverride ?? TestBucket,
            expirySeconds,
            useRealMinio);
        _factories.Add(f);
        return f;
    }

    private static HttpClient ClientFor(WebApplicationFactory<MissionController> factory, Guid userId, params string[] roles)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Be101World.Token(userId, roles));
        return client;
    }

    private static byte[] ValidJpeg(byte salt) =>
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, salt, 0xFF, 0xD9];

    private static byte[] ValidMp4(int length = 4096)
    {
        var bytes = new byte[length];
        bytes[3] = 24;
        bytes[4] = (byte)'f';
        bytes[5] = (byte)'t';
        bytes[6] = (byte)'y';
        bytes[7] = (byte)'p';
        bytes[8] = (byte)'i';
        bytes[9] = (byte)'s';
        bytes[10] = (byte)'o';
        bytes[11] = (byte)'m';
        return bytes;
    }

    private static void AssertSignedManagedUrl(string? url, string expectedBaseUrl, string expectedBucket, int expectedExpiresSeconds)
    {
        url.Should().NotBeNullOrWhiteSpace();
        var uri = new Uri(url!, UriKind.Absolute);
        url!.Should().StartWith($"{expectedBaseUrl.TrimEnd('/')}/{expectedBucket}/");
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
        query["X-Amz-Algorithm"].ToString().Should().Be("AWS4-HMAC-SHA256");
        query["X-Amz-Expires"].ToString().Should().Be(expectedExpiresSeconds.ToString());
        query["X-Amz-SignedHeaders"].ToString().Should().Be("host");
        query["X-Amz-Signature"].ToString().Should().NotBeNullOrWhiteSpace();
        uri.Host.Should().NotBe("internal-minio");
    }

    private sealed class World
    {
        public Guid RegionId, OtherRegionId, TowerId, ProjectId, MissionId;
        public Guid AdminId, ManagerId, InspectorId, AnalystId, TechnicianId, OutsiderId;
        public Guid ManagedMediaId, LegacyLocalMediaId, AnomalyId, ExternalAnomalyId, TicketId, ProofId;
        public string ManagedMediaKey = string.Empty;
        public string AnomalyKey = string.Empty;
        public string ProofKey = string.Empty;
    }

    private async Task<World> SeedWorldAsync(string bucket = TestBucket)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var w = new World();
        await using var db = pg.CreateContext();

        var region = new Region { Code = $"R222-{tag}", Name = "Region 222", Type = "Ward", IsActive = true };
        var otherRegion = new Region { Code = $"R222X-{tag}", Name = "Region 222 Other", Type = "Ward", IsActive = true };
        db.Regions.AddRange(region, otherRegion);
        await db.SaveChangesAsync();

        foreach (var roleName in new[] { UserRoles.SystemAdmin, UserRoles.Manager, UserRoles.Inspector, UserRoles.Analyst, UserRoles.Technician })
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
            var email = $"{key}-{tag}@be222.test";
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

        w.RegionId = region.Id;
        w.OtherRegionId = otherRegion.Id;
        w.AdminId = await SeedUserAsync("adm", UserRoles.SystemAdmin, null);
        w.ManagerId = await SeedUserAsync("mgr", UserRoles.Manager, region.Id);
        w.InspectorId = await SeedUserAsync("insp", UserRoles.Inspector, region.Id);
        w.AnalystId = await SeedUserAsync("ana", UserRoles.Analyst, region.Id);
        w.TechnicianId = await SeedUserAsync("tech", UserRoles.Technician, region.Id);
        w.OutsiderId = await SeedUserAsync("out", UserRoles.Inspector, otherRegion.Id);

        var project = new InspectionProject
        {
            ProjectCode = $"PRJ222-{tag}",
            Name = $"Project 222 {tag}",
            RegionId = region.Id,
            ManagerId = w.ManagerId,
            Status = InspectionProjectStatus.Active,
            StartDate = DateTime.UtcNow.AddDays(-2),
            EndDate = DateTime.UtcNow.AddDays(30)
        };
        var tower = new Tower
        {
            RegionId = region.Id,
            TowerCode = $"T222-{tag}",
            TowerType = "Cột thép",
            IsActive = true,
            Geom = new Point(106.7, 10.77) { SRID = 4326 }
        };
        db.AddRange(project, tower);
        await db.SaveChangesAsync();

        var mission = new Mission
        {
            MissionCode = $"MS222-{tag}",
            Title = $"Mission 222 {tag}",
            ProjectId = project.Id,
            RegionId = region.Id,
            ManagerId = w.ManagerId,
            Status = MissionStatus.InProgress,
            StartedAt = DateTime.UtcNow.AddHours(-1)
        };
        db.Missions.Add(mission);
        await db.SaveChangesAsync();

        db.MissionAssignments.AddRange(
            new MissionAssignment
            {
                MissionId = mission.Id, UserId = w.InspectorId, AssignmentRole = MissionAssignment.InspectorRole,
                Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted, AssignedById = w.ManagerId
            },
            new MissionAssignment
            {
                MissionId = mission.Id, UserId = w.AnalystId, AssignmentRole = MissionAssignment.AnalystRole,
                Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted, AssignedById = w.ManagerId
            },
            new MissionAssignment
            {
                MissionId = mission.Id, UserId = w.TechnicianId, AssignmentRole = MissionAssignment.TechnicianRole,
                Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted, AssignedById = w.ManagerId
            });
        db.MissionTargets.Add(new MissionTarget { MissionId = mission.Id, TowerId = tower.Id, Sequence = 1 });
        await db.SaveChangesAsync();

        var cat = await db.DefectCategories.FirstOrDefaultAsync();
        if (cat == null)
        {
            cat = new DefectCategory { CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", SeverityWeight = 2, IsEmergencyClass = false };
            db.DefectCategories.Add(cat);
            await db.SaveChangesAsync();
        }
        var catId = cat.Id;

        w.ManagedMediaKey = $"{bucket}/2026/12/src-{tag}.mp4";
        w.AnomalyKey = $"{bucket}/2026/12/anom-{tag}.jpg";
        w.ProofKey = $"{bucket}/2026/12/proof-{tag}.jpg";

        var prevBase = StorageKeys.BaseUrl;
        StorageKeys.Configure(null);
        try
        {
            var managedMedia = new InspectionMedia
            {
                Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, UploadedBy = w.InspectorId,
                MediaType = "Video", FileUrl = w.ManagedMediaKey, ValidationStatus = "PendingReview",
                AiProcessingStatus = "Completed", ReviewStatus = "Pending", CapturedAt = DateTime.UtcNow.AddMinutes(-20)
            };
            var legacyMedia = new InspectionMedia
            {
                Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, UploadedBy = w.InspectorId,
                MediaType = "Image", FileUrl = "/images/legacy-seeded.jpg", ValidationStatus = "PendingReview",
                AiProcessingStatus = "Completed", ReviewStatus = "Pending", CapturedAt = DateTime.UtcNow.AddMinutes(-25)
            };
            var anomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(), MediaId = managedMedia.Id, TowerId = tower.Id, TargetAssetType = "Tower",
                CategoryId = catId, BoundingBox = "{}", ConfidenceScore = 0.9, ValidationStatus = "Confirmed",
                ImageUrl = w.AnomalyKey, ValidatedAt = DateTime.UtcNow.AddMinutes(-10)
            };
            var extAnomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(), MediaId = legacyMedia.Id, TowerId = tower.Id, TargetAssetType = "Tower",
                CategoryId = catId, BoundingBox = "{}", ConfidenceScore = 0.8, ValidationStatus = "Pending",
                ImageUrl = "https://external.example.com/static-img.jpg"
            };
            var ticket = new MaintenanceTicket
            {
                Id = Guid.NewGuid(), TicketCode = $"MT222-{tag}", AnomalyId = anomaly.Id, MissionId = mission.Id,
                ProjectId = project.Id, ManagerId = w.ManagerId, TechnicianId = w.TechnicianId,
                Status = TicketStatus.InProgress, Priority = TicketPriority.Medium, Description = "Repair defect 222",
                StartedAt = DateTime.UtcNow.AddMinutes(-5)
            };
            var proof = new MaintenanceProof
            {
                Id = Guid.NewGuid(), TicketId = ticket.Id, UploadedBy = w.TechnicianId,
                ProofType = MaintenanceProof.ProofTypeAfter, FileUrl = w.ProofKey, TechnicianNotes = "Done"
            };
            db.AddRange(managedMedia, legacyMedia, anomaly, extAnomaly, ticket, proof);
            await db.SaveChangesAsync();

            w.TowerId = tower.Id;
            w.ProjectId = project.Id;
            w.MissionId = mission.Id;
            w.ManagedMediaId = managedMedia.Id;
            w.LegacyLocalMediaId = legacyMedia.Id;
            w.AnomalyId = anomaly.Id;
            w.ExternalAnomalyId = extAnomaly.Id;
            w.TicketId = ticket.Id;
            w.ProofId = proof.Id;
        }
        finally
        {
            StorageKeys.Configure(prevBase);
        }

        return w;
    }

    [Fact]
    public async Task FR001_MissionMedia_Inspections_Detections_SignManagedUrlsWith600sAndBrowserHost_NeverPersistSignedUrls()
    {
        if (!pg.Available) return;

        var factory = CreateApiFactory();
        var w = await SeedWorldAsync();
        var inspector = ClientFor(factory, w.InspectorId, UserRoles.Inspector);
        var manager = ClientFor(factory, w.ManagerId, UserRoles.Manager);

        // 1. POST /api/v1/missions/{id}/media & alias POST /api/v1/inspections/upload
        using (var form = new MultipartFormDataContent())
        {
            var fc = new ByteArrayContent(ValidJpeg(0x21));
            fc.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(fc, "file", "cap1.jpg");
            form.Add(new StringContent(DateTime.UtcNow.AddMinutes(-1).ToString("O")), "capturedAt");

            var up1 = await inspector.PostAsync($"/api/v1/missions/{w.MissionId}/media", form);
            up1.StatusCode.Should().Be(HttpStatusCode.OK);
            var up1Json = JsonDocument.Parse(await up1.Content.ReadAsStringAsync());
            var up1Url = up1Json.RootElement.GetProperty("data").GetProperty("fileUrl").GetString();
            AssertSignedManagedUrl(up1Url, BrowserBaseUrl, TestBucket, 600);
        }

        using (var form = new MultipartFormDataContent())
        {
            var fc = new ByteArrayContent(ValidJpeg(0x22));
            fc.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(fc, "file", "cap2.jpg");
            form.Add(new StringContent(w.MissionId.ToString()), "missionId");
            form.Add(new StringContent(DateTime.UtcNow.AddMinutes(-1).ToString("O")), "capturedAt");

            var up2 = await inspector.PostAsync("/api/v1/inspections/upload", form);
            up2.StatusCode.Should().Be(HttpStatusCode.OK);
            var up2Json = JsonDocument.Parse(await up2.Content.ReadAsStringAsync());
            var up2Url = up2Json.RootElement.GetProperty("data").GetProperty("fileUrl").GetString();
            AssertSignedManagedUrl(up2Url, BrowserBaseUrl, TestBucket, 600);
        }

        // 2. GET /api/v1/inspections/mission/{missionId} & GET /api/v1/inspections/report/{id}
        var listResp = await manager.GetAsync($"/api/v1/inspections/mission/{w.MissionId}");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var listJson = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync());
        var listItems = listJson.RootElement.GetProperty("data").EnumerateArray().ToList();
        var managedDto = listItems.Single(x => x.GetProperty("id").GetGuid() == w.ManagedMediaId);
        AssertSignedManagedUrl(managedDto.GetProperty("fileUrl").GetString(), BrowserBaseUrl, TestBucket, 600);
        var legacyDto = listItems.Single(x => x.GetProperty("id").GetGuid() == w.LegacyLocalMediaId);
        legacyDto.GetProperty("fileUrl").GetString().Should().Be("/images/legacy-seeded.jpg");

        var singleResp = await manager.GetAsync($"/api/v1/inspections/report/{w.ManagedMediaId}");
        singleResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var singleUrl = JsonDocument.Parse(await singleResp.Content.ReadAsStringAsync())
            .RootElement.GetProperty("data").GetProperty("fileUrl").GetString();
        AssertSignedManagedUrl(singleUrl, BrowserBaseUrl, TestBucket, 600);

        // 3. GET /api/v1/missions/{id}/detections
        var detResp = await manager.GetAsync($"/api/v1/missions/{w.MissionId}/detections");
        detResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var detItems = JsonDocument.Parse(await detResp.Content.ReadAsStringAsync()).RootElement.GetProperty("data").EnumerateArray().ToList();
        var detManaged = detItems.Single(x => x.GetProperty("id").GetString() == w.AnomalyId.ToString());
        AssertSignedManagedUrl(detManaged.GetProperty("imageUrl").GetString(), BrowserBaseUrl, TestBucket, 600);
        AssertSignedManagedUrl(detManaged.GetProperty("sourceUrl").GetString(), BrowserBaseUrl, TestBucket, 600);
        var detExt = detItems.Single(x => x.GetProperty("id").GetString() == w.ExternalAnomalyId.ToString());
        detExt.GetProperty("imageUrl").GetString().Should().Be("https://external.example.com/static-img.jpg");
        detExt.GetProperty("sourceUrl").GetString().Should().Be("/images/legacy-seeded.jpg");

        // 4. FR-003: DB and Outbox NEVER store signed query parameters
        await using var conn = new NpgsqlConnection(pg.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"""
            SELECT COUNT(*) FROM "InspectionMedia" WHERE "MissionId" = @mid AND "FileUrl" LIKE '%X-Amz-Signature%';
            SELECT COUNT(*) FROM "OutboxMessages" WHERE "Payload"::text LIKE '%X-Amz-Signature%';
            """, conn);
        cmd.Parameters.AddWithValue("mid", w.MissionId);
        await using var reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        reader.GetInt64(0).Should().Be(0);
        await reader.NextResultAsync();
        await reader.ReadAsync();
        reader.GetInt64(0).Should().Be(0);
    }

    [Fact]
    public async Task FR001_Maintenance_Towers_Monitor_Gis_SignAfterAuth_EnforceRbacAndRevocation_AndHonorTtlOverride()
    {
        if (!pg.Available) return;

        var factory = CreateApiFactory(expirySeconds: 120);
        var w = await SeedWorldAsync();
        var anon = factory.CreateClient();
        var manager = ClientFor(factory, w.ManagerId, UserRoles.Manager);
        var tech = ClientFor(factory, w.TechnicianId, UserRoles.Technician);
        var outsider = ClientFor(factory, w.OutsiderId, UserRoles.Inspector);

        // Unauthorized / out-of-scope rejected before signing
        (await anon.GetAsync($"/api/v1/inspections/mission/{w.MissionId}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.GetAsync($"/api/v1/inspections/report/{w.ManagedMediaId}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await outsider.GetAsync($"/api/v1/inspections/mission/{w.MissionId}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await outsider.GetAsync($"/api/v1/inspections/report/{w.ManagedMediaId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.GetAsync($"/api/v1/missions/{w.MissionId}/detections")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await outsider.GetAsync($"/api/v1/maintenance/tickets/{w.TicketId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.GetAsync($"/api/v1/towers/{w.TowerId}/history")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Authorized Maintenance Ticket detail + list + proof upload (TTL override 120s)
        var tDetail = await manager.GetAsync($"/api/v1/maintenance/tickets/{w.TicketId}");
        tDetail.StatusCode.Should().Be(HttpStatusCode.OK);
        var tDetailJson = JsonDocument.Parse(await tDetail.Content.ReadAsStringAsync()).RootElement.GetProperty("data");
        AssertSignedManagedUrl(tDetailJson.GetProperty("anomaly").GetProperty("imageUrl").GetString(), BrowserBaseUrl, TestBucket, 120);
        var proofArr = tDetailJson.GetProperty("maintenanceProofs").EnumerateArray().ToList();
        AssertSignedManagedUrl(proofArr[0].GetProperty("fileUrl").GetString(), BrowserBaseUrl, TestBucket, 120);
        AssertSignedManagedUrl(proofArr[0].GetProperty("afterRepairImageUrl").GetString(), BrowserBaseUrl, TestBucket, 120);

        using (var proofForm = new MultipartFormDataContent())
        {
            var fc = new ByteArrayContent(ValidJpeg(0x33));
            fc.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            proofForm.Add(fc, "file", "after2.jpg");
            proofForm.Add(new StringContent("After"), "proofType");
            proofForm.Add(new StringContent("Verified repair"), "technicianNotes");
            var postProof = await tech.PostAsync($"/api/v1/maintenance/tickets/{w.TicketId}/proof", proofForm);
            postProof.StatusCode.Should().Be(HttpStatusCode.OK);
            var pJson = JsonDocument.Parse(await postProof.Content.ReadAsStringAsync()).RootElement.GetProperty("data");
            AssertSignedManagedUrl(pJson.GetProperty("fileUrl").GetString(), BrowserBaseUrl, TestBucket, 120);
            AssertSignedManagedUrl(pJson.GetProperty("afterRepairImageUrl").GetString(), BrowserBaseUrl, TestBucket, 120);
        }

        // Tower history, Monitor history/defects, GIS infrastructure
        var towerResp = await manager.GetAsync($"/api/v1/towers/{w.TowerId}/history");
        towerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var towerJson = JsonDocument.Parse(await towerResp.Content.ReadAsStringAsync()).RootElement.GetProperty("data");
        var tAnom = towerJson.GetProperty("anomalies").EnumerateArray().First(x => x.GetProperty("id").GetGuid() == w.AnomalyId);
        AssertSignedManagedUrl(tAnom.GetProperty("imageUrl").GetString(), BrowserBaseUrl, TestBucket, 120);
        var tProof = towerJson.GetProperty("maintenanceHistory").EnumerateArray().First(x => x.GetProperty("id").GetGuid() == w.TicketId)
            .GetProperty("proofs").EnumerateArray().First(x => x.GetProperty("id").GetGuid() == w.ProofId);
        AssertSignedManagedUrl(tProof.GetProperty("fileUrl").GetString(), BrowserBaseUrl, TestBucket, 120);

        var histResp = await manager.GetAsync($"/api/v1/monitor/inspections?missionId={w.MissionId}");
        histResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var histItems = JsonDocument.Parse(await histResp.Content.ReadAsStringAsync()).RootElement.GetProperty("data").GetProperty("items").EnumerateArray().ToList();
        var histManaged = histItems.Single(x => x.GetProperty("inspectionId").GetGuid() == w.ManagedMediaId);
        AssertSignedManagedUrl(histManaged.GetProperty("imageUrl").GetString(), BrowserBaseUrl, TestBucket, 120);

        var recentResp = await manager.GetAsync("/api/v1/monitor/recent-defects?page=1&pageSize=20");
        recentResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var recentManaged = JsonDocument.Parse(await recentResp.Content.ReadAsStringAsync()).RootElement.GetProperty("data").GetProperty("items")
            .EnumerateArray().First(x => x.GetProperty("inspectionId").GetGuid() == w.AnomalyId);
        AssertSignedManagedUrl(recentManaged.GetProperty("imageUrl").GetString(), BrowserBaseUrl, TestBucket, 120);

        var gisResp = await manager.GetAsync($"/api/v1/gis/infrastructure?administrativeAreaId={w.RegionId}");
        gisResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var gisAnomaly = JsonDocument.Parse(await gisResp.Content.ReadAsStringAsync()).RootElement.GetProperty("data").GetProperty("anomalies")
            .EnumerateArray().First(x => x.GetProperty("anomalyId").GetGuid() == w.AnomalyId);
        AssertSignedManagedUrl(gisAnomaly.GetProperty("imageUrl").GetString(), BrowserBaseUrl, TestBucket, 120);

        // Permission revocation: revoke Inspector's region & assignment -> re-fetch denied, no new signed URL issued
        var inspectorClient = ClientFor(factory, w.InspectorId, UserRoles.Inspector);
        (await inspectorClient.GetAsync($"/api/v1/inspections/report/{w.ManagedMediaId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        await using (var db = pg.CreateContext())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "MissionAssignments" SET "IsDeleted" = true WHERE "MissionId" = {w.MissionId} AND "UserId" = {w.InspectorId};
                UPDATE "UserGeographicScopes" SET "IsDeleted" = true WHERE "UserId" = {w.InspectorId};
                """);
        }
        (await inspectorClient.GetAsync($"/api/v1/inspections/report/{w.ManagedMediaId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task FR002_FR004_RealMinioPrivateBucket_RejectsAnonymous403_AllowsSigned200AndRange206_Expires403_RefetchesNewUrl()
    {
        if (!pg.Available) return;

        await using var minio = new ContainerBuilder("bitnamilegacy/minio:latest")
            .WithEnvironment("MINIO_ROOT_USER", "be222miniouser")
            .WithEnvironment("MINIO_ROOT_PASSWORD", "be222miniopass123")
            .WithPortBinding(9000, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9000).ForPath("/minio/health/live")))
            .Build();
        await minio.StartAsync();

        var port = minio.GetMappedPublicPort(9000);
        var hostPort = $"{minio.Hostname}:{port}";
        var baseUrl = $"http://{hostPort}";
        var bucket = $"uav-priv-{Guid.NewGuid():N}"[..20];

        var factory = CreateApiFactory(
            expirySeconds: 2,
            endpointOverride: hostPort,
            publicBaseOverride: baseUrl,
            bucketOverride: bucket,
            useRealMinio: true);

        var w = await SeedWorldAsync(bucket);
        var inspector = ClientFor(factory, w.InspectorId, UserRoles.Inspector);
        var videoBytes = ValidMp4(4096);

        Guid uploadedMediaId;
        string signedUrl;
        using (var form = new MultipartFormDataContent())
        {
            var fc = new ByteArrayContent(videoBytes);
            fc.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
            form.Add(fc, "file", "flight_priv.mp4");
            form.Add(new StringContent(DateTime.UtcNow.AddMinutes(-1).ToString("O")), "capturedAt");

            var uploadResp = await inspector.PostAsync($"/api/v1/missions/{w.MissionId}/media", form);
            uploadResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var data = JsonDocument.Parse(await uploadResp.Content.ReadAsStringAsync()).RootElement.GetProperty("data");
            uploadedMediaId = data.GetProperty("mediaId").GetGuid();
            signedUrl = data.GetProperty("fileUrl").GetString()!;
        }

        AssertSignedManagedUrl(signedUrl, baseUrl, bucket, 2);

        using var rawHttp = new HttpClient();
        // Anonymous unsigned request MUST be 403 Forbidden (bucket is private)
        var unsignedUrl = signedUrl.Split('?')[0];
        var anonResp = await rawHttp.GetAsync(unsignedUrl);
        anonResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Signed request MUST succeed 200 and support HTTP Range 206 for video seeking
        var fullResp = await rawHttp.GetAsync(signedUrl);
        fullResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await fullResp.Content.ReadAsByteArrayAsync()).Should().Equal(videoBytes);

        using (var rangeReq = new HttpRequestMessage(HttpMethod.Get, signedUrl))
        {
            rangeReq.Headers.Range = new RangeHeaderValue(0, 1023);
            var rangeResp = await rawHttp.SendAsync(rangeReq);
            rangeResp.StatusCode.Should().Be(HttpStatusCode.PartialContent);
            (await rangeResp.Content.ReadAsByteArrayAsync()).Should().Equal(videoBytes[..1024]);
        }

        // Wait past 2s TTL -> MinIO MUST reject expired signed URL with 403
        await Task.Delay(TimeSpan.FromSeconds(3.2));
        var expiredResp = await rawHttp.GetAsync(signedUrl);
        expiredResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Authorized caller re-fetches GET endpoint -> receives fresh working signed URL
        var refreshResp = await inspector.GetAsync($"/api/v1/inspections/report/{uploadedMediaId}");
        refreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshedUrl = JsonDocument.Parse(await refreshResp.Content.ReadAsStringAsync())
            .RootElement.GetProperty("data").GetProperty("fileUrl").GetString()!;
        AssertSignedManagedUrl(refreshedUrl, baseUrl, bucket, 2);
        var refetchMediaResp = await rawHttp.GetAsync(refreshedUrl);
        refetchMediaResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private sealed class OpsSignedApiFactory(
        string connectionString,
        string endpoint,
        string publicBaseUrl,
        string bucket,
        int? expirySeconds,
        bool useRealMinio) : WebApplicationFactory<MissionController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            var cfg = new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connectionString,
                ["Jwt:SecretKey"] = Be101ApiFactory.JwtSecret,
                ["Jwt:Issuer"] = Be101ApiFactory.JwtIssuer,
                ["Jwt:Audience"] = Be101ApiFactory.JwtAudience,
                ["RunMigrations"] = "false",
                ["Minio:Endpoint"] = endpoint,
                ["Minio:PublicBaseUrl"] = publicBaseUrl,
                ["Minio:Bucket"] = bucket,
                ["Minio:AccessKey"] = "be222miniouser",
                ["Minio:SecretKey"] = "be222miniopass123",
                ["Minio:UseSsl"] = "false"
            };
            if (expirySeconds.HasValue)
            {
                cfg["Minio:PresignedUrlExpirySeconds"] = expirySeconds.Value.ToString();
            }

            foreach (var kv in cfg)
            {
                builder.UseSetting(kv.Key, kv.Value);
            }
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(cfg));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHostedService>();
                if (!useRealMinio)
                {
                    services.RemoveAll<IFileStorageService>();
                    services.AddSingleton<IFileStorageService>(new FakeMinioStorage(publicBaseUrl, bucket));
                }
            });
        }
    }

    private sealed class FakeMinioStorage(string publicBaseUrl, string bucket) : IFileStorageService
    {
        public Task<string> SaveImageAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default)
            => Task.FromResult($"{publicBaseUrl.TrimEnd('/')}/{bucket}/2026/12/{Guid.NewGuid():N}_{Path.GetFileName(fileName)}");

        public Task DeleteImageAsync(string imagePath, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}

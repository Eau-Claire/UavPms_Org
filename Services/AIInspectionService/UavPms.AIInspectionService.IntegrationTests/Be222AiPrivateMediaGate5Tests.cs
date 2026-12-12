using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Amazon.S3;
using DotNet.Testcontainers.Builders;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NetTopologySuite.Geometries;
using Npgsql;
using UavPms.AIInspectionService.API.Controllers;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Services;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.AIInspectionService.IntegrationTests;

/// <summary>
/// BE-REQ-222 Gate 5 Integration Tests (AIInspectionService HTTP + JWT + PostgreSQL + real MinIO):
/// - FR-001: Mọi response của AIInspectionService trả media URL do hệ thống quản lý phải được ký 600s bằng browser PublicBaseUrl
///   sau khi kiểm quyền, không lưu chữ ký vào DB/Outbox.
/// - FR-003 / FR-004: Internal DirectAiMediaStore đọc object từ bucket private qua SDK; HTTP ẩn danh -> 403;
///   frame/manual anomaly/field-report signed URL đọc được 200 OK.
/// </summary>
[Collection(AiPostgresCollection.Name)]
public sealed class Be222AiPrivateMediaGate5Tests(AiPostgresApiFixture fx) : IDisposable
{
    private const string InternalEndpoint = "internal-minio:9000";
    private const string BrowserBaseUrl = "https://browser-cdn.uavpms.local:8443";
    private const string TestBucket = "uav-media";
    private readonly List<WebApplicationFactory<AnomaliesController>> _factories = [];

    public void Dispose()
    {
        foreach (var f in _factories)
        {
            f.Dispose();
        }
        StorageKeys.Configure(null);
    }

    private AiSignedApiFactory CreateFactory(string? endpoint = null, string? publicBase = null, string? bucket = null, bool useRealMinio = false)
    {
        using var db = fx.CreateOpsContext();
        var connBuilder = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()!)
        {
            Password = Testcontainers.PostgreSql.PostgreSqlBuilder.DefaultPassword
        };
        var f = new AiSignedApiFactory(
            connBuilder.ConnectionString,
            endpoint ?? InternalEndpoint,
            publicBase ?? BrowserBaseUrl,
            bucket ?? TestBucket,
            useRealMinio);
        _factories.Add(f);
        return f;
    }

    private static HttpClient ClientFor(WebApplicationFactory<AnomaliesController> factory, Guid userId, params string[] roles)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", AiPostgresApiFixture.Token(userId, AiPostgresApiFixture.JwtSecret, roles));
        return client;
    }

    private static byte[] ValidJpeg(byte salt) =>
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, salt, 0xFF, 0xD9];

    private static void AssertSignedManagedUrl(string? url, string expectedBase, string expectedBucket, int expectedExpires = 600)
    {
        url.Should().NotBeNullOrWhiteSpace();
        var uri = new Uri(url!, UriKind.Absolute);
        url!.Should().StartWith($"{expectedBase.TrimEnd('/')}/{expectedBucket}/");
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
        query["X-Amz-Algorithm"].ToString().Should().Be("AWS4-HMAC-SHA256");
        query["X-Amz-Expires"].ToString().Should().Be(expectedExpires.ToString());
        query["X-Amz-SignedHeaders"].ToString().Should().Be("host");
        query["X-Amz-Signature"].ToString().Should().NotBeNullOrWhiteSpace();
    }

    private sealed class World
    {
        public Guid RegionA, RegionB, TowerA, MissionId;
        public Guid ManagerId, InspectorId, AnalystId, OutsiderAnalystId;
        public Guid FailedMediaId, VideoMediaId, LegacyMediaId, AnomalyId, RunId;
    }

    private async Task<World> SeedWorldAsync(string bucket = TestBucket)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var w = new World();
        await using var db = fx.CreateOpsContext();

        var regionA = new Region { Code = $"RA222-{tag}", Name = "Region A 222", Type = "Ward", IsActive = true };
        var regionB = new Region { Code = $"RB222-{tag}", Name = "Region B 222", Type = "Ward", IsActive = true };
        db.Regions.AddRange(regionA, regionB);
        await db.SaveChangesAsync();

        foreach (var roleName in new[] { UserRoles.SystemAdmin, UserRoles.Manager, UserRoles.Inspector, UserRoles.Analyst, UserRoles.Technician })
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
            var email = $"{key}-{tag}@be222ai.test";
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

        w.RegionA = regionA.Id;
        w.RegionB = regionB.Id;
        w.ManagerId = await SeedUserAsync("mgr", UserRoles.Manager, regionA.Id);
        w.InspectorId = await SeedUserAsync("insp", UserRoles.Inspector, regionA.Id);
        w.AnalystId = await SeedUserAsync("ana", UserRoles.Analyst, regionA.Id);
        w.OutsiderAnalystId = await SeedUserAsync("out", UserRoles.Analyst, regionB.Id);

        var project = new InspectionProject
        {
            ProjectCode = $"PA222-{tag}", Name = "Proj AI 222", RegionId = regionA.Id, ManagerId = w.ManagerId,
            Status = InspectionProjectStatus.Active, StartDate = DateTime.UtcNow.AddDays(-2), EndDate = DateTime.UtcNow.AddDays(14)
        };
        var line = new TransmissionLine { RegionId = regionA.Id, LineCode = $"LA222-{tag}", Name = "Line AI 222", VoltageKv = 110, IsActive = true };
        db.AddRange(project, line);
        await db.SaveChangesAsync();

        var tower = new Tower { RegionId = regionA.Id, TransmissionLineId = line.Id, SequenceOrder = 1, TowerCode = $"TA222-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.7, 10.77) { SRID = 4326 } };
        db.Towers.Add(tower);
        await db.SaveChangesAsync();

        var mission = new Mission
        {
            MissionCode = $"MA222-{tag}", Title = "Mission AI 222", ProjectId = project.Id, RegionId = regionA.Id,
            ManagerId = w.ManagerId, Status = MissionStatus.InProgress, StartedAt = DateTime.UtcNow.AddHours(-1)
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
            });
        await db.SaveChangesAsync();

        var cat = await db.DefectCategories.FirstOrDefaultAsync();
        if (cat == null)
        {
            cat = new DefectCategory { CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", SeverityWeight = 2, IsEmergencyClass = false };
            db.DefectCategories.Add(cat);
            await db.SaveChangesAsync();
        }
        var catId = cat.Id;

        var prevBase = StorageKeys.BaseUrl;
        StorageKeys.Configure(null);
        try
        {
            var failedImg = new InspectionMedia
            {
                Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, UploadedBy = w.InspectorId,
                MediaType = "Image", Source = InspectionMedia.SourceUavFlight,
                FileUrl = $"{bucket}/2026/12/ai-fail-{tag}.jpg", ValidationStatus = "Failed", CapturedAt = DateTime.UtcNow.AddMinutes(-20)
            };
            var video = new InspectionMedia
            {
                Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, UploadedBy = w.InspectorId,
                MediaType = "Video", Source = InspectionMedia.SourceUavFlight,
                FileUrl = $"{bucket}/2026/12/ai-vid-{tag}.mp4", ValidationStatus = "Failed", DurationSeconds = 60, CapturedAt = DateTime.UtcNow.AddMinutes(-15)
            };
            var legacyMedia = new InspectionMedia
            {
                Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = tower.Id, UploadedBy = w.InspectorId,
                MediaType = "Image", Source = InspectionMedia.SourceUavFlight,
                FileUrl = "/images/ai-legacy.jpg", ValidationStatus = "Completed", CapturedAt = DateTime.UtcNow.AddMinutes(-10)
            };
            db.InspectionMedia.AddRange(failedImg, video, legacyMedia);
            await db.SaveChangesAsync();

            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "InspectionMedia"
                SET "AiProcessingStatus" = 'Failed', "ReviewStatus" = 'Pending'
                WHERE "Id" IN ({failedImg.Id}, {video.Id})
                """);

            var anomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(), MediaId = failedImg.Id, TowerId = tower.Id, TargetAssetType = "Tower",
                CategoryId = catId, BoundingBox = "{}", ConfidenceScore = 0.88, ValidationStatus = "Pending",
                ImageUrl = $"{bucket}/2026/12/anom-img-{tag}.jpg", CropUrl = $"{bucket}/2026/12/anom-crop-{tag}.jpg"
            };
            var run = new AIAnalysisRun
            {
                Id = Guid.NewGuid(), MediaId = failedImg.Id, ExecutionLocation = AIAnalysisRun.Cloud,
                RequestedBy = w.AnalystId, AnalysisType = AnalysisType.DefectDetection, ModelName = "SERVER",
                Status = AIAnalysisStatus.Failed
            };
            db.DetectedAnomalies.Add(anomaly);
            db.AIAnalysisRuns.Add(run);
            await db.SaveChangesAsync();

            w.TowerA = tower.Id;
            w.MissionId = mission.Id;
            w.FailedMediaId = failedImg.Id;
            w.VideoMediaId = video.Id;
            w.LegacyMediaId = legacyMedia.Id;
            w.AnomalyId = anomaly.Id;
            w.RunId = run.Id;
        }
        finally
        {
            StorageKeys.Configure(prevBase);
        }

        return w;
    }

    [Fact]
    public async Task FR001_FR003_AllAiMediaEndpoints_ReturnPresignedUrls_Default600s_EnforceAuth_KeepDbClean()
    {
        if (!fx.Available) return;

        var factory = CreateFactory();
        var w = await SeedWorldAsync();
        var anon = factory.CreateClient();
        var analyst = ClientFor(factory, w.AnalystId, UserRoles.Analyst);
        var inspector = ClientFor(factory, w.InspectorId, UserRoles.Inspector);
        var outsider = ClientFor(factory, w.OutsiderAnalystId, UserRoles.Analyst);

        // Unauthorized / out-of-scope rejected before signing
        (await anon.GetAsync($"/api/v1/anomalies/{w.AnomalyId}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await outsider.GetAsync($"/api/v1/anomalies/{w.AnomalyId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.GetAsync($"/api/v1/missions/{w.MissionId}/ai-analysis/detections")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.GetAsync($"/api/v1/ai-analysis/{w.RunId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 1. GET /ai-analysis/{id} & GET /missions/{id}/ai-analysis/detections
        var runResp = await analyst.GetAsync($"/api/v1/ai-analysis/{w.RunId}");
        runResp.StatusCode.Should().Be(HttpStatusCode.OK);
        AssertSignedManagedUrl(
            JsonDocument.Parse(await runResp.Content.ReadAsStringAsync()).RootElement.GetProperty("data").GetProperty("fileUrl").GetString(),
            BrowserBaseUrl, TestBucket);

        var detResp = await analyst.GetAsync($"/api/v1/missions/{w.MissionId}/ai-analysis/detections");
        detResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var detMedia = JsonDocument.Parse(await detResp.Content.ReadAsStringAsync()).RootElement.GetProperty("data").EnumerateArray().First();
        AssertSignedManagedUrl(detMedia.GetProperty("fileUrl").GetString(), BrowserBaseUrl, TestBucket);
        var detItem = detMedia.GetProperty("detections").EnumerateArray().First();
        AssertSignedManagedUrl(detItem.GetProperty("imageUrl").GetString(), BrowserBaseUrl, TestBucket);
        AssertSignedManagedUrl(detItem.GetProperty("cropUrl").GetString(), BrowserBaseUrl, TestBucket);

        // 2. GET /anomalies/{id}, /anomalies, /anomalies/pending
        var aOne = await analyst.GetAsync($"/api/v1/anomalies/{w.AnomalyId}");
        aOne.StatusCode.Should().Be(HttpStatusCode.OK);
        var aOneData = JsonDocument.Parse(await aOne.Content.ReadAsStringAsync()).RootElement.GetProperty("data");
        AssertSignedManagedUrl(aOneData.GetProperty("mediaUrl").GetString(), BrowserBaseUrl, TestBucket);
        AssertSignedManagedUrl(aOneData.GetProperty("imageUrl").GetString(), BrowserBaseUrl, TestBucket);
        AssertSignedManagedUrl(aOneData.GetProperty("cropUrl").GetString(), BrowserBaseUrl, TestBucket);

        var aPending = await analyst.GetAsync("/api/v1/anomalies/pending?pageIndex=1&pageSize=20");
        aPending.StatusCode.Should().Be(HttpStatusCode.OK);
        var aPendItem = JsonDocument.Parse(await aPending.Content.ReadAsStringAsync()).RootElement
            .GetProperty("data").GetProperty("items").EnumerateArray().First(x => x.GetProperty("id").GetString() == w.AnomalyId.ToString());
        AssertSignedManagedUrl(aPendItem.GetProperty("imageUrl").GetString(), BrowserBaseUrl, TestBucket);

        // 3. POST /missions/{id}/ai-analysis/from-media/{mediaId}
        var fromMedia = await analyst.PostAsync($"/api/v1/missions/{w.MissionId}/ai-analysis/from-media/{w.FailedMediaId}", null);
        fromMedia.StatusCode.Should().Be(HttpStatusCode.OK);
        AssertSignedManagedUrl(
            JsonDocument.Parse(await fromMedia.Content.ReadAsStringAsync()).RootElement.GetProperty("data").GetProperty("fileUrl").GetString(),
            BrowserBaseUrl, TestBucket);

        // 4. POST /missions/{id}/media/{mediaId}/captured-frames & manual-anomalies
        Guid frameId;
        using (var frameForm = new MultipartFormDataContent())
        {
            var fc = new ByteArrayContent(ValidJpeg(0x41));
            fc.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            frameForm.Add(fc, "file", "frame.jpg");
            frameForm.Add(new StringContent("12.5"), "timestampSeconds");
            var frameResp = await analyst.PostAsync($"/api/v1/missions/{w.MissionId}/media/{w.VideoMediaId}/captured-frames", frameForm);
            frameResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var fData = JsonDocument.Parse(await frameResp.Content.ReadAsStringAsync()).RootElement.GetProperty("data");
            frameId = fData.GetProperty("id").GetGuid();
            AssertSignedManagedUrl(fData.GetProperty("fileUrl").GetString(), BrowserBaseUrl, TestBucket);
        }

        using (var manReq = new StringContent(JsonSerializer.Serialize(new
        {
            targetAssetType = "Tower",
            towerId = w.TowerA,
            categoryCode = "BIRD_NEST",
            severity = "Normal",
            description = "Manual defect on captured frame",
            boundingBox = "{\"x\":0.1,\"y\":0.2,\"width\":0.2,\"height\":0.2}"
        }), Encoding.UTF8, "application/json"))
        {
            var manResp = await analyst.PostAsync($"/api/v1/missions/{w.MissionId}/media/{frameId}/manual-anomalies", manReq);
            manResp.StatusCode.Should().Be(HttpStatusCode.Created);
            AssertSignedManagedUrl(
                JsonDocument.Parse(await manResp.Content.ReadAsStringAsync()).RootElement.GetProperty("data").GetProperty("imageUrl").GetString(),
                BrowserBaseUrl, TestBucket);
        }

        // 5. POST & GET /api/v1/field-reports
        using (var frForm = new MultipartFormDataContent())
        {
            frForm.Add(new StringContent("Tower"), "targetAssetType");
            frForm.Add(new StringContent(w.TowerA.ToString()), "towerId");
            frForm.Add(new StringContent("BIRD_NEST"), "categoryCode");
            frForm.Add(new StringContent("Normal"), "severity");
            frForm.Add(new StringContent("Field report private media check"), "description");
            var fc = new ByteArrayContent(ValidJpeg(0x52));
            fc.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            frForm.Add(fc, "files", "fr.jpg");
            var frPost = await inspector.PostAsync("/api/v1/field-reports", frForm);
            frPost.StatusCode.Should().Be(HttpStatusCode.Created);
            var frMediaUrl = JsonDocument.Parse(await frPost.Content.ReadAsStringAsync()).RootElement
                .GetProperty("data").GetProperty("mediaItems").EnumerateArray().First().GetProperty("fileUrl").GetString();
            AssertSignedManagedUrl(frMediaUrl, BrowserBaseUrl, TestBucket);
        }

        var frGet = await inspector.GetAsync("/api/v1/field-reports?page=1&pageSize=10");
        frGet.StatusCode.Should().Be(HttpStatusCode.OK);
        var frListItemUrl = JsonDocument.Parse(await frGet.Content.ReadAsStringAsync()).RootElement
            .GetProperty("data").GetProperty("items").EnumerateArray().First().GetProperty("mediaItems").EnumerateArray().First().GetProperty("fileUrl").GetString();
        AssertSignedManagedUrl(frListItemUrl, BrowserBaseUrl, TestBucket);

        // 6. DB / Outbox must remain completely clean of X-Amz-Signature
        await using var verifyDb = fx.CreateOpsContext();
        var leakedMedia = await verifyDb.Database.SqlQueryRaw<long>(
            """SELECT COUNT(*) AS "Value" FROM "InspectionMedia" WHERE "FileUrl" LIKE '%X-Amz-Signature%'""").SingleAsync();
        var leakedAnomaly = await verifyDb.Database.SqlQueryRaw<long>(
            """SELECT COUNT(*) AS "Value" FROM "DetectedAnomalies" WHERE "ImageUrl" LIKE '%X-Amz-Signature%' OR "CropUrl" LIKE '%X-Amz-Signature%'""").SingleAsync();
        var leakedOutbox = await verifyDb.Database.SqlQueryRaw<long>(
            """SELECT COUNT(*) AS "Value" FROM "OutboxMessages" WHERE "Payload"::text LIKE '%X-Amz-Signature%'""").SingleAsync();
        leakedMedia.Should().Be(0);
        leakedAnomaly.Should().Be(0);
        leakedOutbox.Should().Be(0);
    }

    [Fact]
    public async Task FR003_FR004_AiMinioPrivateBucket_Anonymous403_DirectAiStoreSdkReads_AndSignedFrameLoads200()
    {
        if (!fx.Available) return;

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
        var bucket = $"uav-aipriv-{Guid.NewGuid():N}"[..20];

        var factory = CreateFactory(endpoint: hostPort, publicBase: baseUrl, bucket: bucket, useRealMinio: true);
        var w = await SeedWorldAsync(bucket);
        var analyst = ClientFor(factory, w.AnalystId, UserRoles.Analyst);

        // Capture a real frame via AI HTTP endpoint into real MinIO private bucket
        string signedFrameUrl;
        using (var frameForm = new MultipartFormDataContent())
        {
            var fc = new ByteArrayContent(ValidJpeg(0x71));
            fc.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            frameForm.Add(fc, "file", "priv_frame.jpg");
            frameForm.Add(new StringContent("5"), "timestampSeconds");
            var resp = await analyst.PostAsync($"/api/v1/missions/{w.MissionId}/media/{w.VideoMediaId}/captured-frames", frameForm);
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
            signedFrameUrl = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.GetProperty("data").GetProperty("fileUrl").GetString()!;
        }

        AssertSignedManagedUrl(signedFrameUrl, baseUrl, bucket);

        // Unsigned HTTP MUST fail 403; signed HTTP MUST succeed 200
        using var http = new HttpClient();
        var unsigned = signedFrameUrl.Split('?')[0];
        (await http.GetAsync(unsigned)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await http.GetAsync(signedFrameUrl)).StatusCode.Should().Be(HttpStatusCode.OK);

        // DirectAiMediaStore reads stored object directly via SDK (even on private bucket!)
        using var scope = factory.Services.CreateScope();
        var directStore = scope.ServiceProvider.GetRequiredService<IDirectAiMediaStore>();
        var tmpFile = Path.Combine(Path.GetTempPath(), $"be222-ai-read-{Guid.NewGuid():N}.jpg");
        try
        {
            await directStore.CopyAsync(unsigned, tmpFile, 1024 * 1024, CancellationToken.None);
            (await File.ReadAllBytesAsync(tmpFile)).Should().Equal(ValidJpeg(0x71));
        }
        finally
        {
            if (File.Exists(tmpFile)) File.Delete(tmpFile);
        }
    }

    private sealed class AiSignedApiFactory(
        string connectionString,
        string endpoint,
        string publicBaseUrl,
        string bucket,
        bool useRealMinio) : WebApplicationFactory<AnomaliesController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            var cfg = new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connectionString,
                ["Jwt:SecretKey"] = AiPostgresApiFixture.JwtSecret,
                ["Jwt:Issuer"] = AiPostgresApiFixture.JwtIssuer,
                ["Jwt:Audience"] = AiPostgresApiFixture.JwtAudience,
                ["RunMigrations"] = "false",
                ["Minio:Endpoint"] = endpoint,
                ["Minio:PublicBaseUrl"] = publicBaseUrl,
                ["Minio:Bucket"] = bucket,
                ["Minio:AccessKey"] = "be222miniouser",
                ["Minio:SecretKey"] = "be222miniopass123",
                ["Minio:UseSsl"] = "false"
            };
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
                    services.AddSingleton<IFileStorageService>(new FakeAiStorage(publicBaseUrl, bucket));
                }
            });
        }
    }

    private sealed class FakeAiStorage(string publicBaseUrl, string bucket) : IFileStorageService
    {
        public Task<string> SaveImageAsync(Stream fileStream, string fileName)
            => Task.FromResult($"{publicBaseUrl.TrimEnd('/')}/{bucket}/2026/12/{Guid.NewGuid():N}_{Path.GetFileName(fileName)}");

        public Task DeleteImageAsync(string imagePath)
            => Task.CompletedTask;
    }
}

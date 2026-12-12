using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;
using UavPms.AIInspectionService.API.Controllers;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Services;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.AIInspectionService.IntegrationTests;

/// <summary>
/// BE-REQ-218 Gate 5 Integration Tests (AIInspectionService HTTP + JWT + PostgreSQL/PostGIS thật):
/// - FR-001 / HC-01: Tuyến tương thích POST /api/v1/ai-analysis/upload từ chối mission Completed với 409 MISSION_ORIGINAL_MEDIA_CLOSED,
///   kiểm quyền trước khi trả 409, giữ 401/403/404/400 và InProgress.
/// - FR-002 / HC-02: Upload đồng thời với Complete; nếu Complete thắng trước khi ghi DB -> 409, 0 media/run mới và chỉ xóa object vừa tạo.
/// - FR-004: Sau Complete vẫn xem detections, cắt frame, tạo lỗi manual, mark-clean, chạy lại AI từ media cũ và duyệt lỗi.
/// </summary>
[Collection(AiPostgresCollection.Name)]
public sealed class Be218AiOriginalMediaAfterCompleteGate5Tests(AiPostgresApiFixture fx) : IDisposable
{
    private Be218AiApiFactory? _factory;

    public void Dispose() => _factory?.Dispose();

    private Be218AiApiFactory Factory
    {
        get
        {
            if (_factory != null) return _factory;
            using var db = fx.CreateOpsContext();
            var connBuilder = new Npgsql.NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()!)
            {
                Password = Testcontainers.PostgreSql.PostgreSqlBuilder.DefaultPassword
            };
            _factory = new Be218AiApiFactory(connBuilder.ConnectionString);
            return _factory;
        }
    }

    private HttpClient AnonymousClient() =>
        Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private HttpClient Client(Guid userId, params string[] roles)
    {
        var client = AnonymousClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", AiPostgresApiFixture.Token(userId, AiPostgresApiFixture.JwtSecret, roles));
        return client;
    }

    private static byte[] ValidPngBytes(byte widthSalt = 0x10) =>
    [
        137, 80, 78, 71, 13, 10, 26, 10,
        0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
        0, 0, 0x07, widthSalt, 0, 0, 0x04, 0x38, 8, 2, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82
    ];

    private static byte[] ValidJpegBytes(byte salt = 0x20) =>
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, salt, 0xFF, 0xD9];

    private static MultipartFormDataContent BuildAiUploadForm(Guid? missionId, params (byte[] Bytes, string FileName)[] files)
    {
        var form = new MultipartFormDataContent();
        foreach (var (bytes, fileName) in files)
        {
            var fileContent = new ByteArrayContent(bytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(fileContent, "files", fileName);
        }
        if (missionId.HasValue)
        {
            form.Add(new StringContent(missionId.Value.ToString()), "missionId");
        }
        form.Add(new StringContent("DefectDetection"), "analysisType");
        return form;
    }

    private static MultipartFormDataContent BuildFrameForm(double timestampSeconds)
    {
        var form = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(ValidJpegBytes(0x61));
        bytes.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(bytes, "file", "frame.jpg");
        form.Add(new StringContent(timestampSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)), "timestampSeconds");
        return form;
    }

    private sealed class World
    {
        public Guid RegionA, RegionB, TowerA, SpanA, ProjectA;
        public Guid AdminId, ManagerAId, TechnicianAId, InspectorAId, AnalystAId, AnalystUnassignedId, AnalystWrongRegionId;
        public Guid MissionInProgressId, MissionCompletedId;
        public Guid CompletedVideoId, CompletedCleanImageId, CompletedFailedImageId, CompletedAnomalyId;
    }

    private async Task<World> SeedWorldAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var w = new World();
        await using var db = fx.CreateOpsContext();

        var regionA = new Region { Code = $"RA218-{tag}", Name = "Region A 218", Type = "Ward", IsActive = true };
        var regionB = new Region { Code = $"RB218-{tag}", Name = "Region B 218", Type = "Ward", IsActive = true };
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

        async Task<Guid> SeedUserAsync(string key, string roleName, Guid? scopeRegionId)
        {
            var userId = Guid.NewGuid();
            var email = $"{key}-{tag}@be218ai.test";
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

        w.RegionA = regionA.Id;
        w.RegionB = regionB.Id;
        w.AdminId = await SeedUserAsync("adm", UserRoles.SystemAdmin, null);
        w.ManagerAId = await SeedUserAsync("mgra", UserRoles.Manager, regionA.Id);
        w.TechnicianAId = await SeedUserAsync("techa", UserRoles.Technician, regionA.Id);
        w.InspectorAId = await SeedUserAsync("inspa", UserRoles.Inspector, regionA.Id);
        w.AnalystAId = await SeedUserAsync("anaa", UserRoles.Analyst, regionA.Id);
        w.AnalystUnassignedId = await SeedUserAsync("una", UserRoles.Analyst, regionA.Id);
        w.AnalystWrongRegionId = await SeedUserAsync("anab", UserRoles.Analyst, regionB.Id);

        var project = new InspectionProject
        {
            ProjectCode = $"PA218-{tag}",
            Name = $"Project AI 218 {tag}",
            RegionId = regionA.Id,
            ManagerId = w.ManagerAId,
            Status = InspectionProjectStatus.Active,
            StartDate = DateTime.UtcNow.AddDays(-2),
            EndDate = DateTime.UtcNow.AddDays(30)
        };
        var line = new TransmissionLine { RegionId = regionA.Id, LineCode = $"LA218-{tag}", Name = "Line A", VoltageKv = 110, IsActive = true };
        db.AddRange(project, line);
        await db.SaveChangesAsync();

        var t1 = new Tower { RegionId = regionA.Id, TransmissionLineId = line.Id, SequenceOrder = 1, TowerCode = $"TA1-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.70, 10.77) { SRID = 4326 } };
        var t2 = new Tower { RegionId = regionA.Id, TransmissionLineId = line.Id, SequenceOrder = 2, TowerCode = $"TA2-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.71, 10.78) { SRID = 4326 } };
        db.Towers.AddRange(t1, t2);
        await db.SaveChangesAsync();

        var span = new Span
        {
            TransmissionLineId = line.Id,
            FromTowerId = t1.Id,
            ToTowerId = t2.Id,
            SpanCode = $"{line.LineCode}:{t1.TowerCode}-{t2.TowerCode}",
            SequenceOrder = 1,
            Geom = new LineString([new Coordinate(106.70, 10.77), new Coordinate(106.71, 10.78)]) { SRID = 4326 },
            LengthMeters = 800,
            IsActive = true
        };
        db.Spans.Add(span);

        var mInProgress = new Mission
        {
            MissionCode = $"MA218-IP-{tag}",
            Title = "Mission AI InProgress",
            ProjectId = project.Id,
            RegionId = regionA.Id,
            ManagerId = w.ManagerAId,
            Status = MissionStatus.InProgress,
            StartedAt = DateTime.UtcNow.AddHours(-1)
        };
        var mCompleted = new Mission
        {
            MissionCode = $"MA218-CO-{tag}",
            Title = "Mission AI Completed",
            ProjectId = project.Id,
            RegionId = regionA.Id,
            ManagerId = w.ManagerAId,
            Status = MissionStatus.Completed,
            StartedAt = DateTime.UtcNow.AddHours(-2),
            EndedAt = DateTime.UtcNow.AddMinutes(-20)
        };
        db.Missions.AddRange(mInProgress, mCompleted);
        await db.SaveChangesAsync();

        foreach (var mission in new[] { mInProgress, mCompleted })
        {
            db.MissionAssignments.AddRange(
                new MissionAssignment
                {
                    MissionId = mission.Id,
                    UserId = w.InspectorAId,
                    AssignmentRole = MissionAssignment.InspectorRole,
                    Status = MissionAssignmentStatus.Active,
                    ResponseStatus = MissionAssignmentResponse.Accepted,
                    AssignedById = w.ManagerAId
                },
                new MissionAssignment
                {
                    MissionId = mission.Id,
                    UserId = w.AnalystAId,
                    AssignmentRole = MissionAssignment.AnalystRole,
                    Status = MissionAssignmentStatus.Active,
                    ResponseStatus = MissionAssignmentResponse.Accepted,
                    AssignedById = w.ManagerAId
                },
                new MissionAssignment
                {
                    MissionId = mission.Id,
                    UserId = w.AnalystWrongRegionId,
                    AssignmentRole = MissionAssignment.AnalystRole,
                    Status = MissionAssignmentStatus.Active,
                    ResponseStatus = MissionAssignmentResponse.Accepted,
                    AssignedById = w.ManagerAId
                });
        }

        var completedVideo = new InspectionMedia
        {
            MissionId = mCompleted.Id,
            TowerId = t1.Id,
            MediaType = "Video",
            Source = InspectionMedia.SourceUavFlight,
            FileUrl = $"uav-media/co-vid-{tag}.mp4",
            ValidationStatus = "Failed",
            DurationSeconds = 60,
            CapturedAt = DateTime.UtcNow.AddMinutes(-30)
        };
        var completedCleanImg = new InspectionMedia
        {
            MissionId = mCompleted.Id,
            TowerId = t1.Id,
            MediaType = "Image",
            Source = InspectionMedia.SourceUavFlight,
            FileUrl = $"uav-media/co-clean-{tag}.jpg",
            ValidationStatus = "Failed",
            CapturedAt = DateTime.UtcNow.AddMinutes(-28)
        };
        var completedFailedImg = new InspectionMedia
        {
            MissionId = mCompleted.Id,
            TowerId = t1.Id,
            MediaType = "Image",
            Source = InspectionMedia.SourceUavFlight,
            FileUrl = $"uav-media/co-fail-{tag}.jpg",
            ValidationStatus = "Failed",
            CapturedAt = DateTime.UtcNow.AddMinutes(-26)
        };
        db.InspectionMedia.AddRange(completedVideo, completedCleanImg, completedFailedImg);
        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "InspectionMedia"
            SET "AiProcessingStatus" = 'Failed', "ReviewStatus" = 'Pending'
            WHERE "Id" IN ({completedVideo.Id}, {completedCleanImg.Id}, {completedFailedImg.Id})
            """);

        var category = await db.DefectCategories.FirstAsync();
        var anomaly = new DetectedAnomaly
        {
            MediaId = completedFailedImg.Id,
            TowerId = t1.Id,
            TargetAssetType = "Tower",
            CategoryId = category.Id,
            BoundingBox = "{}",
            ConfidenceScore = 0.85,
            ValidationStatus = "Pending"
        };
        var failedRun = new AIAnalysisRun
        {
            MediaId = completedFailedImg.Id,
            ExecutionLocation = AIAnalysisRun.Cloud,
            RequestedBy = w.AnalystAId,
            AnalysisType = AnalysisType.DefectDetection,
            ModelName = "SERVER",
            Status = AIAnalysisStatus.Failed,
            ErrorMessage = "Simulated failure before Complete"
        };
        db.DetectedAnomalies.Add(anomaly);
        db.AIAnalysisRuns.Add(failedRun);
        await db.SaveChangesAsync();

        w.ProjectA = project.Id;
        w.TowerA = t1.Id;
        w.SpanA = span.Id;
        w.MissionInProgressId = mInProgress.Id;
        w.MissionCompletedId = mCompleted.Id;
        w.CompletedVideoId = completedVideo.Id;
        w.CompletedCleanImageId = completedCleanImg.Id;
        w.CompletedFailedImageId = completedFailedImg.Id;
        w.CompletedAnomalyId = anomaly.Id;
        return w;
    }

    [Fact]
    public async Task FR001_AiCompatibilityUpload_RejectsCompletedWith409_AfterAuthAndRbac()
    {
        if (!fx.Available) return;
        var w = await SeedWorldAsync();
        Factory.Storage.Reset();
        const string route = "/api/v1/ai-analysis/upload";

        // 401
        (await AnonymousClient().PostAsync(route, BuildAiUploadForm(w.MissionCompletedId, (ValidPngBytes(0x01), "a.png"))))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 403 precedence before 409 on Completed mission
        foreach (var (userId, role) in new[]
                 {
                     (w.ManagerAId, UserRoles.Manager),
                     (w.TechnicianAId, UserRoles.Technician),
                     (w.AnalystUnassignedId, UserRoles.Analyst),
                     (w.AnalystWrongRegionId, UserRoles.Analyst)
                 })
        {
            using var denied = Client(userId, role);
            (await denied.PostAsync(route, BuildAiUploadForm(w.MissionCompletedId, (ValidPngBytes(0x02), "b.png"))))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden, $"user {role} must receive 403 before 409");
        }

        using var analystClient = Client(w.AnalystAId, UserRoles.Analyst);
        using var inspectorClient = Client(w.InspectorAId, UserRoles.Inspector);
        using var adminClient = Client(w.AdminId, UserRoles.SystemAdmin);

        // 404 & 400
        (await analystClient.PostAsync(route, BuildAiUploadForm(Guid.NewGuid(), (ValidPngBytes(0x03), "missing.png"))))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await analystClient.PostAsync(route, BuildAiUploadForm(null, (ValidPngBytes(0x04), "nomission.png"))))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await analystClient.PostAsync(route, BuildAiUploadForm(w.MissionCompletedId)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 409 MISSION_ORIGINAL_MEDIA_CLOSED for SystemAdmin, Inspector, Analyst
        foreach (var (client, salt, label) in new[]
                 {
                     (analystClient, (byte)0x11, "Analyst"),
                     (inspectorClient, (byte)0x12, "Inspector"),
                     (adminClient, (byte)0x13, "Admin")
                 })
        {
            var resp = await client.PostAsync(route, BuildAiUploadForm(w.MissionCompletedId, (ValidPngBytes(salt), $"{label}.png")));
            resp.StatusCode.Should().Be(HttpStatusCode.Conflict, label);
            var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
            body.GetProperty("success").GetBoolean().Should().BeFalse();
            body.GetProperty("errorCode").GetString().Should().Be("MISSION_ORIGINAL_MEDIA_CLOSED");
        }

        Factory.Storage.SavedUrls.Should().BeEmpty();
        Factory.Storage.DeletedUrls.Should().BeEmpty();

        await using (var db = fx.CreateOpsContext())
        {
            (await db.InspectionMedia.CountAsync(m => m.MissionId == w.MissionCompletedId)).Should().Be(3);
            (await db.AIAnalysisRuns.CountAsync(r => r.Media!.MissionId == w.MissionCompletedId)).Should().Be(1);
        }

        // InProgress continues to accept upload
        (await analystClient.PostAsync(route, BuildAiUploadForm(w.MissionInProgressId, (ValidPngBytes(0x21), "ok.png"))))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task FR002_AiCompatibilityUpload_ConcurrentWithComplete_CleansOnlyNewObjects()
    {
        if (!fx.Available) return;
        var w = await SeedWorldAsync();
        using var analystClient = Client(w.AnalystAId, UserRoles.Analyst);

        // Seed 1 existing media with checksum + file on disk to test both Order 1 and selective cleanup in Order 2
        var existingBytes = ValidPngBytes(0x41);
        var existingChecksum = Convert.ToHexStringLower(SHA256.HashData(existingBytes));
        string existingUrl;
        await using (var s = new MemoryStream(existingBytes))
        {
            existingUrl = await Factory.Storage.SeedFileAsync(s, "existing-ai.png");
        }
        await using (var db = fx.CreateOpsContext())
        {
            var existingMedia = new InspectionMedia
            {
                MissionId = w.MissionInProgressId,
                TowerId = w.TowerA,
                MediaType = "Image",
                Source = InspectionMedia.SourceUavFlight,
                FileUrl = existingUrl,
                Checksum = existingChecksum,
                ValidationStatus = "Completed",
                CapturedAt = DateTime.UtcNow.AddMinutes(-5)
            };
            db.InspectionMedia.Add(existingMedia);
            await db.SaveChangesAsync();
            db.AIAnalysisRuns.Add(new AIAnalysisRun
            {
                MediaId = existingMedia.Id,
                ExecutionLocation = AIAnalysisRun.Cloud,
                RequestedBy = w.AnalystAId,
                AnalysisType = AnalysisType.DefectDetection,
                ModelName = "SERVER",
                Status = AIAnalysisStatus.Completed
            });
            await db.SaveChangesAsync();
        }

        // Order 1: upload succeeds while InProgress; transitioning mission to Completed afterward preserves accepted media + run.
        Factory.Storage.Reset();
        var okResp = await analystClient.PostAsync(
            "/api/v1/ai-analysis/upload",
            BuildAiUploadForm(w.MissionInProgressId, (ValidPngBytes(0x42), "order1.png")));
        okResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var okUrl = Factory.Storage.SavedUrls.Single();

        // Order 2: upload with [existingBytes (reused by checksum), freshBytes (newly saved)] races with Complete committing during SaveImageAsync.
        Factory.Storage.Reset();
        Factory.Storage.OnSaveCompletedAsync = async _ =>
        {
            Factory.Storage.OnSaveCompletedAsync = null;
            await using var raceDb = fx.CreateOpsContext();
            await raceDb.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "Missions" SET "Status" = 'Completed', "EndedAt" = now() WHERE "Id" = {w.MissionInProgressId}
                """);
        };

        var raceResp = await analystClient.PostAsync(
            "/api/v1/ai-analysis/upload",
            BuildAiUploadForm(w.MissionInProgressId, (existingBytes, "existing-ai.png"), (ValidPngBytes(0x43), "loser-new.png")));

        raceResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await raceResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be("MISSION_ORIGINAL_MEDIA_CLOSED");

        Factory.Storage.SavedUrls.Should().ContainSingle();
        var rejectedNewUrl = Factory.Storage.SavedUrls.Single();
        Factory.Storage.DeletedUrls.Should().Equal([rejectedNewUrl], "only newly uploaded object may be deleted");
        File.Exists(Factory.Storage.ResolveDiskPath(rejectedNewUrl)).Should().BeFalse();
        File.Exists(Factory.Storage.ResolveDiskPath(existingUrl)).Should().BeTrue("existing duplicate media object must stay intact");
        File.Exists(Factory.Storage.ResolveDiskPath(okUrl)).Should().BeTrue("earlier accepted media must stay intact");

        await using (var db = fx.CreateOpsContext())
        {
            (await db.InspectionMedia.CountAsync(m => m.MissionId == w.MissionInProgressId)).Should().Be(2);
            (await db.AIAnalysisRuns.CountAsync(r => r.Media!.MissionId == w.MissionInProgressId)).Should().Be(2);
        }
    }

    [Fact]
    public async Task FR004_CompletedMission_KeepsDetectionsReviewCapturedFramesManualAnomaliesMarkCleanAndFromMedia()
    {
        if (!fx.Available) return;
        var w = await SeedWorldAsync();
        using var analystClient = Client(w.AnalystAId, UserRoles.Analyst);

        (await analystClient.GetAsync($"/api/v1/missions/{w.MissionCompletedId}/ai-analysis/detections"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var reviewResp = await analystClient.PutAsJsonAsync(
            $"/api/v1/missions/{w.MissionCompletedId}/ai-analysis/detections/{w.CompletedAnomalyId}/review",
            new { decision = "Rejected", notes = "False positive sau khi hoàn thành" });
        reviewResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var frameResp = await analystClient.PostAsync(
            $"/api/v1/missions/{w.MissionCompletedId}/media/{w.CompletedVideoId}/captured-frames",
            BuildFrameForm(12.5));
        frameResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var frameId = (await frameResp.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("id").GetGuid();

        var manualResp = await analystClient.PostAsJsonAsync(
            $"/api/v1/missions/{w.MissionCompletedId}/media/{frameId}/manual-anomalies",
            new
            {
                targetAssetType = "Span",
                spanId = w.SpanA,
                categoryCode = "OTHER",
                severity = "Normal",
                description = "Tạo lỗi thủ công từ frame sau Complete"
            });
        manualResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var cleanResp = await analystClient.PostAsync(
            $"/api/v1/missions/{w.MissionCompletedId}/media/{w.CompletedCleanImageId}/mark-clean",
            null);
        cleanResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var fromMediaResp = await analystClient.PostAsync(
            $"/api/v1/missions/{w.MissionCompletedId}/ai-analysis/from-media/{w.CompletedFailedImageId}",
            null);
        fromMediaResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private sealed class Be218AiApiFactory : WebApplicationFactory<AnomaliesController>
    {
        private readonly string _connectionString;
        private readonly string _storageDir = Path.Combine(Path.GetTempPath(), $"be218-ai-{Guid.NewGuid():N}");

        public RecordingFileStorage Storage { get; }

        public Be218AiApiFactory(string connectionString)
        {
            _connectionString = connectionString;
            Directory.CreateDirectory(_storageDir);
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["FileStorage:AlertImagesPath"] = _storageDir })
                .Build();
            var logger = LoggerFactory.Create(_ => { }).CreateLogger<LocalFileStorageService>();
            Storage = new RecordingFileStorage(new LocalFileStorageService(config, logger), _storageDir);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _connectionString,
                ["Jwt:SecretKey"] = AiPostgresApiFixture.JwtSecret,
                ["Jwt:Issuer"] = AiPostgresApiFixture.JwtIssuer,
                ["Jwt:Audience"] = AiPostgresApiFixture.JwtAudience,
                ["RunMigrations"] = "false",
                ["FileStorage:AlertImagesPath"] = _storageDir
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IFileStorageService>();
                services.AddSingleton<IFileStorageService>(Storage);
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && Directory.Exists(_storageDir))
            {
                try { Directory.Delete(_storageDir, recursive: true); } catch { /* ignore test cleanup errors */ }
            }
        }
    }

    private sealed class RecordingFileStorage(LocalFileStorageService inner, string storageDir) : IFileStorageService
    {
        public ConcurrentQueue<string> SavedUrls { get; } = new();
        public ConcurrentQueue<string> DeletedUrls { get; } = new();
        public Func<string, Task>? OnSaveCompletedAsync { get; set; }

        public void Reset()
        {
            while (SavedUrls.TryDequeue(out _)) { }
            while (DeletedUrls.TryDequeue(out _)) { }
            OnSaveCompletedAsync = null;
        }

        public async Task<string> SeedFileAsync(Stream fileStream, string fileName) =>
            await inner.SaveImageAsync(fileStream, fileName);

        public async Task<string> SaveImageAsync(Stream fileStream, string fileName)
        {
            var url = await inner.SaveImageAsync(fileStream, fileName);
            SavedUrls.Enqueue(url);
            if (OnSaveCompletedAsync is { } hook)
            {
                await hook(url);
            }
            return url;
        }

        public async Task DeleteImageAsync(string imagePath)
        {
            DeletedUrls.Enqueue(imagePath);
            await inner.DeleteImageAsync(imagePath);
        }

        public string ResolveDiskPath(string url) =>
            Path.Combine(storageDir, Uri.UnescapeDataString(Path.GetFileName(url)));
    }
}

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-218 Gate 5 Integration Tests (OperationsService HTTP + JWT + PostgreSQL/PostGIS thật):
/// - FR-001 / HC-01: Chặn upload ảnh/video gốc sau Complete bằng 409 MISSION_ORIGINAL_MEDIA_CLOSED trên đường chuẩn
///   POST /api/v1/missions/{id}/media và alias POST /api/v1/inspections/upload; giữ 401/403/404/400 và InProgress/Suspended.
/// - FR-002 / HC-02: Upload đồng thời với Complete theo hai thứ tự ghi nhận; thua race phải 409, không tạo media/outbox và chỉ xóa object vừa tạo.
/// - FR-004: Sau Complete vẫn đọc media và upload minh chứng bảo trì bình thường.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class Be218OriginalMediaAfterCompleteGate5Tests(PostgresFixture pg) : IDisposable
{
    private OpsApiFactory? _factory;

    public void Dispose() => _factory?.Dispose();

    private OpsApiFactory Factory => _factory ??= new OpsApiFactory(pg.ConnectionString);

    private HttpClient AnonymousClient() =>
        Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private HttpClient Client(Guid userId, params string[] roles)
    {
        var client = AnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Be101World.Token(userId, roles));
        return client;
    }

    private static byte[] ValidJpegBytes(byte salt = 0x10) =>
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, salt, 0xFF, 0xD9];

    private static MultipartFormDataContent BuildMissionMediaForm(byte[] bytes, string fileName = "shot.jpg", string contentType = "image/jpeg")
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "file", fileName);
        form.Add(new StringContent(DateTime.UtcNow.AddMinutes(-1).ToString("O")), "capturedAt");
        return form;
    }

    private static MultipartFormDataContent BuildAliasUploadForm(Guid missionId, byte[] bytes, string fileName = "alias.jpg")
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(fileContent, "file", fileName);
        form.Add(new StringContent(missionId.ToString()), "missionId");
        form.Add(new StringContent(DateTime.UtcNow.AddMinutes(-1).ToString("O")), "capturedAt");
        return form;
    }

    private static MultipartFormDataContent BuildProofForm(string proofType = "After")
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(ValidJpegBytes(0x7A));
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(fileContent, "file", "proof.jpg");
        form.Add(new StringContent(proofType), "proofType");
        form.Add(new StringContent("Đã xử lý xong điểm lỗi"), "technicianNotes");
        return form;
    }

    private sealed class World
    {
        public Guid RegionId, OtherRegionId, TowerId, ProjectId;
        public Guid AdminId, ManagerId, TechnicianId, InspectorAssignedId, AnalystAssignedId;
        public Guid InspectorUnassignedId, InspectorWrongRegionId, AnalystWrongRegionId;
        public Guid MissionInProgressId, MissionSuspendedId, MissionCompletedId;
    }

    private async Task<World> SeedWorldAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var w = new World();
        await using var db = pg.CreateContext();

        var region = new Region { Code = $"R218-{tag}", Name = "Region 218", Type = "Ward", IsActive = true };
        var otherRegion = new Region { Code = $"R218X-{tag}", Name = "Region 218 Other", Type = "Ward", IsActive = true };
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
            var email = $"{key}-{tag}@be218.test";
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
        w.TechnicianId = await SeedUserAsync("tech", UserRoles.Technician, region.Id);
        w.InspectorAssignedId = await SeedUserAsync("insp", UserRoles.Inspector, region.Id);
        w.AnalystAssignedId = await SeedUserAsync("ana", UserRoles.Analyst, region.Id);
        w.InspectorUnassignedId = await SeedUserAsync("uninsp", UserRoles.Inspector, region.Id);
        w.InspectorWrongRegionId = await SeedUserAsync("outinsp", UserRoles.Inspector, otherRegion.Id);
        w.AnalystWrongRegionId = await SeedUserAsync("outana", UserRoles.Analyst, otherRegion.Id);

        var project = new InspectionProject
        {
            ProjectCode = $"PRJ218-{tag}",
            Name = $"Project 218 {tag}",
            RegionId = region.Id,
            ManagerId = w.ManagerId,
            Status = InspectionProjectStatus.Active,
            StartDate = DateTime.UtcNow.AddDays(-2),
            EndDate = DateTime.UtcNow.AddDays(30)
        };
        var tower = new Tower
        {
            RegionId = region.Id,
            TowerCode = $"T218-{tag}",
            TowerType = "Cột thép",
            IsActive = true,
            Geom = new Point(106.7, 10.77) { SRID = 4326 }
        };
        db.AddRange(project, tower);
        await db.SaveChangesAsync();

        Mission NewMission(string suffix, MissionStatus status) => new()
        {
            MissionCode = $"MS218-{suffix}-{tag}",
            Title = $"Mission 218 {suffix}",
            ProjectId = project.Id,
            RegionId = region.Id,
            ManagerId = w.ManagerId,
            Status = status,
            StartedAt = DateTime.UtcNow.AddHours(-2),
            EndedAt = status == MissionStatus.Completed ? DateTime.UtcNow.AddMinutes(-15) : null
        };

        var mInProgress = NewMission("IP", MissionStatus.InProgress);
        var mSuspended = NewMission("SU", MissionStatus.Suspended);
        var mCompleted = NewMission("CO", MissionStatus.Completed);
        db.Missions.AddRange(mInProgress, mSuspended, mCompleted);
        await db.SaveChangesAsync();

        foreach (var mission in new[] { mInProgress, mSuspended, mCompleted })
        {
            db.MissionAssignments.AddRange(
                new MissionAssignment
                {
                    MissionId = mission.Id,
                    UserId = w.InspectorAssignedId,
                    AssignmentRole = MissionAssignment.InspectorRole,
                    Status = MissionAssignmentStatus.Active,
                    ResponseStatus = MissionAssignmentResponse.Accepted,
                    AssignedById = w.ManagerId
                },
                new MissionAssignment
                {
                    MissionId = mission.Id,
                    UserId = w.AnalystAssignedId,
                    AssignmentRole = MissionAssignment.AnalystRole,
                    Status = MissionAssignmentStatus.Active,
                    ResponseStatus = MissionAssignmentResponse.Accepted,
                    AssignedById = w.ManagerId
                },
                new MissionAssignment
                {
                    MissionId = mission.Id,
                    UserId = w.InspectorWrongRegionId,
                    AssignmentRole = MissionAssignment.InspectorRole,
                    Status = MissionAssignmentStatus.Active,
                    ResponseStatus = MissionAssignmentResponse.Accepted,
                    AssignedById = w.ManagerId
                });
            db.MissionTargets.Add(new MissionTarget { MissionId = mission.Id, TowerId = tower.Id, Sequence = 1 });
        }

        await db.SaveChangesAsync();
        w.ProjectId = project.Id;
        w.TowerId = tower.Id;
        w.MissionInProgressId = mInProgress.Id;
        w.MissionSuspendedId = mSuspended.Id;
        w.MissionCompletedId = mCompleted.Id;
        return w;
    }

    [Fact]
    public async Task FR001_Completed_RejectsStandardAndAliasRoutes_AfterAuthAndRbacPrecedence()
    {
        if (!pg.Available) return;
        var w = await SeedWorldAsync();
        Factory.Storage.Reset();

        var completedMediaRoute = $"/api/v1/missions/{w.MissionCompletedId}/media";
        const string aliasRoute = "/api/v1/inspections/upload";

        // 401 Anonymous
        (await AnonymousClient().PostAsync(completedMediaRoute, BuildMissionMediaForm(ValidJpegBytes(0x01))))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await AnonymousClient().PostAsync(aliasRoute, BuildAliasUploadForm(w.MissionCompletedId, ValidJpegBytes(0x02))))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 403 precedence before 409 on Completed mission (Manager, Technician, unassigned, wrong region)
        foreach (var (userId, role) in new[]
                 {
                     (w.ManagerId, UserRoles.Manager),
                     (w.TechnicianId, UserRoles.Technician),
                     (w.InspectorUnassignedId, UserRoles.Inspector),
                     (w.InspectorWrongRegionId, UserRoles.Inspector),
                     (w.AnalystWrongRegionId, UserRoles.Analyst)
                 })
        {
            using var denied = Client(userId, role);
            (await denied.PostAsync(completedMediaRoute, BuildMissionMediaForm(ValidJpegBytes(0x03))))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden, $"user {role} must receive 403 before 409 on standard route");
            (await denied.PostAsync(aliasRoute, BuildAliasUploadForm(w.MissionCompletedId, ValidJpegBytes(0x04))))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden, $"user {role} must receive 403 before 409 on alias route");
        }

        using var inspectorClient = Client(w.InspectorAssignedId, UserRoles.Inspector);
        using var analystClient = Client(w.AnalystAssignedId, UserRoles.Analyst);
        using var adminClient = Client(w.AdminId, UserRoles.SystemAdmin);

        // 404 missing mission
        (await inspectorClient.PostAsync($"/api/v1/missions/{Guid.NewGuid()}/media", BuildMissionMediaForm(ValidJpegBytes(0x05))))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 400 invalid file/request
        (await inspectorClient.PostAsync(completedMediaRoute, BuildMissionMediaForm([0x01, 0x02], "broken.jpg")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 409 MISSION_ORIGINAL_MEDIA_CLOSED for SystemAdmin, Inspector, Analyst across standard & alias routes
        foreach (var (client, route, buildForm, label) in new (HttpClient, string, Func<MultipartFormDataContent>, string)[]
                 {
                     (inspectorClient, completedMediaRoute, () => BuildMissionMediaForm(ValidJpegBytes(0x11)), "Inspector standard"),
                     (analystClient, completedMediaRoute, () => BuildMissionMediaForm(ValidJpegBytes(0x12)), "Analyst standard"),
                     (adminClient, completedMediaRoute, () => BuildMissionMediaForm(ValidJpegBytes(0x13)), "Admin standard"),
                     (inspectorClient, aliasRoute, () => BuildAliasUploadForm(w.MissionCompletedId, ValidJpegBytes(0x14)), "Inspector alias"),
                     (adminClient, aliasRoute, () => BuildAliasUploadForm(w.MissionCompletedId, ValidJpegBytes(0x15)), "Admin alias")
                 })
        {
            var resp = await client.PostAsync(route, buildForm());
            resp.StatusCode.Should().Be(HttpStatusCode.Conflict, label);
            var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
            body.GetProperty("success").GetBoolean().Should().BeFalse();
            body.GetProperty("errorCode").GetString().Should().Be("MISSION_ORIGINAL_MEDIA_CLOSED");
        }

        Factory.Storage.SavedUrls.Should().BeEmpty("rejected Completed uploads must not write storage");
        Factory.Storage.DeletedUrls.Should().BeEmpty();

        await using (var db = pg.CreateContext())
        {
            (await db.InspectionMedia.CountAsync(m => m.MissionId == w.MissionCompletedId)).Should().Be(0);
            var outboxPayloads = await db.OutboxMessages.AsNoTracking()
                .Where(o => o.MessageType == nameof(InspectionMediaUploadedEvent))
                .Select(o => o.Payload)
                .ToListAsync();
            outboxPayloads.Count(p => p.Contains(w.MissionCompletedId.ToString(), StringComparison.OrdinalIgnoreCase)).Should().Be(0);
        }

        // InProgress and Suspended continue to accept original upload
        (await inspectorClient.PostAsync($"/api/v1/missions/{w.MissionInProgressId}/media", BuildMissionMediaForm(ValidJpegBytes(0x21))))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await inspectorClient.PostAsync($"/api/v1/missions/{w.MissionSuspendedId}/media", BuildMissionMediaForm(ValidJpegBytes(0x22))))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await inspectorClient.PostAsync(aliasRoute, BuildAliasUploadForm(w.MissionInProgressId, ValidJpegBytes(0x23))))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task FR002_ConcurrentUploadAndComplete_EnforcesBothCommitOrdersWithoutOrphans()
    {
        if (!pg.Available) return;
        var w = await SeedWorldAsync();
        using var inspectorClient = Client(w.InspectorAssignedId, UserRoles.Inspector);

        // Order 1: Upload accepted before Complete -> both pre-existing completed media and newly uploaded media survive Complete.
        await SeedCompletedAiMediaAsync(w.MissionInProgressId, "existing-order1.jpg");
        Factory.Storage.Reset();

        var beforeCompleteResp = await inspectorClient.PostAsync(
            $"/api/v1/missions/{w.MissionInProgressId}/media",
            BuildMissionMediaForm(ValidJpegBytes(0x31), "before-complete.jpg"));
        beforeCompleteResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var uploadedBeforeUrl = (await beforeCompleteResp.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("fileUrl").GetString()!;

        (await inspectorClient.PostAsync($"/api/v1/missions/{w.MissionInProgressId}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        await using (var db = pg.CreateContext())
        {
            var mission = await db.Missions.AsNoTracking().SingleAsync(m => m.Id == w.MissionInProgressId);
            mission.Status.Should().Be(MissionStatus.Completed);
            (await db.InspectionMedia.CountAsync(m => m.MissionId == w.MissionInProgressId)).Should().Be(2);
            var outboxPayloads = await db.OutboxMessages.AsNoTracking()
                .Where(o => o.MessageType == nameof(InspectionMediaUploadedEvent))
                .Select(o => o.Payload)
                .ToListAsync();
            outboxPayloads.Count(p => p.Contains(w.MissionInProgressId.ToString(), StringComparison.OrdinalIgnoreCase)).Should().Be(1);
        }
        File.Exists(Factory.Storage.ResolveDiskPath(uploadedBeforeUrl)).Should().BeTrue();

        // Order 2: Seed a second InProgress mission with 1 existing media on disk; Complete wins during SaveImageAsync before DB persist.
        var raceMissionId = await SeedExtraInProgressMissionAsync(w, "RACE");
        var existingRaceUrl = await SeedCompletedAiMediaAsync(raceMissionId, "existing-race.jpg");
        Factory.Storage.Reset();

        var completeStatusCode = default(HttpStatusCode);
        Factory.Storage.OnSaveCompletedAsync = async _ =>
        {
            Factory.Storage.OnSaveCompletedAsync = null;
            using var raceCompleteClient = Client(w.InspectorAssignedId, UserRoles.Inspector);
            var completeResp = await raceCompleteClient.PostAsync($"/api/v1/missions/{raceMissionId}/complete", null);
            completeStatusCode = completeResp.StatusCode;
        };

        var loserResp = await inspectorClient.PostAsync(
            $"/api/v1/missions/{raceMissionId}/media",
            BuildMissionMediaForm(ValidJpegBytes(0x41), "after-complete-race.jpg"));

        completeStatusCode.Should().Be(HttpStatusCode.OK);
        loserResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await loserResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be("MISSION_ORIGINAL_MEDIA_CLOSED");

        Factory.Storage.SavedUrls.Should().ContainSingle();
        var rejectedNewUrl = Factory.Storage.SavedUrls.Single();
        Factory.Storage.DeletedUrls.Should().Equal([rejectedNewUrl], "only the object created by the losing request may be deleted");
        File.Exists(Factory.Storage.ResolveDiskPath(rejectedNewUrl)).Should().BeFalse();
        File.Exists(Factory.Storage.ResolveDiskPath(existingRaceUrl)).Should().BeTrue("existing media file must remain untouched");

        await using (var db = pg.CreateContext())
        {
            (await db.InspectionMedia.CountAsync(m => m.MissionId == raceMissionId)).Should().Be(1);
            var outboxPayloads = await db.OutboxMessages.AsNoTracking()
                .Where(o => o.MessageType == nameof(InspectionMediaUploadedEvent))
                .Select(o => o.Payload)
                .ToListAsync();
            outboxPayloads.Count(p => p.Contains(raceMissionId.ToString(), StringComparison.OrdinalIgnoreCase)).Should().Be(0);
        }
    }

    [Fact]
    public async Task FR004_CompletedMission_KeepsMediaReadAndMaintenanceProofUpload()
    {
        if (!pg.Available) return;
        var w = await SeedWorldAsync();
        await SeedCompletedAiMediaAsync(w.MissionCompletedId, "post-complete-read.jpg");

        Guid ticketId;
        await using (var db = pg.CreateContext())
        {
            var cat = await db.DefectCategories.FirstAsync();
            var media = await db.InspectionMedia.FirstAsync(m => m.MissionId == w.MissionCompletedId);
            var anomaly = new DetectedAnomaly
            {
                MediaId = media.Id,
                TowerId = w.TowerId,
                TargetAssetType = "Tower",
                CategoryId = cat.Id,
                BoundingBox = "{}",
                ConfidenceScore = 0.91,
                ValidationStatus = "Confirmed"
            };
            db.DetectedAnomalies.Add(anomaly);
            await db.SaveChangesAsync();

            var ticket = new MaintenanceTicket
            {
                TicketCode = $"MT218-{Guid.NewGuid():N}"[..18],
                AnomalyId = anomaly.Id,
                MissionId = w.MissionCompletedId,
                ProjectId = w.ProjectId,
                ManagerId = w.ManagerId,
                TechnicianId = w.TechnicianId,
                Description = "Sửa lỗi sau hoàn thành chuyến bay",
                Status = TicketStatus.InProgress,
                Priority = TicketPriority.High,
                StartedAt = DateTime.UtcNow.AddMinutes(-10)
            };
            db.MaintenanceTickets.Add(ticket);
            await db.SaveChangesAsync();
            ticketId = ticket.Id;
        }

        using var inspectorClient = Client(w.InspectorAssignedId, UserRoles.Inspector);
        var readResp = await inspectorClient.GetAsync($"/api/v1/inspections/mission/{w.MissionCompletedId}");
        readResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await readResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetArrayLength().Should().Be(1);

        using var techClient = Client(w.TechnicianId, UserRoles.Technician);
        var proofResp = await techClient.PostAsync($"/api/v1/maintenance/tickets/{ticketId}/proof", BuildProofForm("Before"));
        proofResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task<string> SeedCompletedAiMediaAsync(Guid missionId, string fileName)
    {
        await using var stream = new MemoryStream(ValidJpegBytes(0x55));
        var fileUrl = await Factory.Storage.SeedFileAsync(stream, fileName);

        await using var db = pg.CreateContext();
        var media = new InspectionMedia
        {
            MissionId = missionId,
            TowerId = null,
            MediaType = "Image",
            Source = InspectionMedia.SourceUavFlight,
            FileUrl = fileUrl,
            AiProcessingStatus = "Completed",
            ReviewStatus = "Pending",
            ValidationStatus = "Completed",
            CapturedAt = DateTime.UtcNow.AddMinutes(-20)
        };
        db.InspectionMedia.Add(media);
        await db.SaveChangesAsync();
        return fileUrl;
    }

    private async Task<Guid> SeedExtraInProgressMissionAsync(World w, string suffix)
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        await using var db = pg.CreateContext();
        var mission = new Mission
        {
            MissionCode = $"MS218-{suffix}-{tag}",
            Title = $"Mission {suffix}",
            ProjectId = w.ProjectId,
            RegionId = w.RegionId,
            ManagerId = w.ManagerId,
            Status = MissionStatus.InProgress,
            StartedAt = DateTime.UtcNow.AddHours(-1)
        };
        db.Missions.Add(mission);
        await db.SaveChangesAsync();

        db.MissionAssignments.Add(new MissionAssignment
        {
            MissionId = mission.Id,
            UserId = w.InspectorAssignedId,
            AssignmentRole = MissionAssignment.InspectorRole,
            Status = MissionAssignmentStatus.Active,
            ResponseStatus = MissionAssignmentResponse.Accepted,
            AssignedById = w.ManagerId
        });
        db.MissionTargets.Add(new MissionTarget { MissionId = mission.Id, TowerId = w.TowerId, Sequence = 1 });
        await db.SaveChangesAsync();
        return mission.Id;
    }

    private sealed class OpsApiFactory : WebApplicationFactory<MissionController>
    {
        private readonly string _connectionString;
        private readonly string _storageDir = Path.Combine(Path.GetTempPath(), $"be218-ops-{Guid.NewGuid():N}");

        public RecordingFileStorage Storage { get; }

        public OpsApiFactory(string connectionString)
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
                ["Jwt:SecretKey"] = Be101ApiFactory.JwtSecret,
                ["Jwt:Issuer"] = Be101ApiFactory.JwtIssuer,
                ["Jwt:Audience"] = Be101ApiFactory.JwtAudience,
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

        public async Task<string> SaveImageAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default)
        {
            var url = await inner.SaveImageAsync(fileStream, fileName, cancellationToken);
            SavedUrls.Enqueue(url);
            if (OnSaveCompletedAsync is { } hook)
            {
                await hook(url);
            }
            return url;
        }

        public async Task DeleteImageAsync(string imagePath, CancellationToken cancellationToken = default)
        {
            DeletedUrls.Enqueue(imagePath);
            await inner.DeleteImageAsync(imagePath, cancellationToken);
        }

        public string ResolveDiskPath(string url) =>
            Path.Combine(storageDir, Uri.UnescapeDataString(Path.GetFileName(url)));
    }
}

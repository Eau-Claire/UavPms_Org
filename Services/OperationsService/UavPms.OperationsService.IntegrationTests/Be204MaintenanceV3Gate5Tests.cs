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
using Npgsql;
using UavPms.OperationsService.API.Hubs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-204 Gate 5 Integration Tests (HTTP + JWT + PostgreSQL/PostGIS thật).
/// Phủ FR-001..FR-007 &amp; HC-01..HC-04: 410 Gone /materials + giữ read-only MaterialLogs,
/// điều kiện tạo phiếu &amp; tự điền MissionId/ProjectId, ActualStartedAt bất biến, D-07 + Before/After + trường kỹ thuật,
/// VerificationNotes khi đóng, MaintenanceTicketReworks nhiều vòng, Cancel bảo toàn anomaly &amp; phân trang 1-based DESC.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class Be204MaintenanceV3Gate5Tests : IDisposable
{
    private const string JwtSecret = "be204-gate5-signing-key-0123456789-abcdef";
    private const string JwtIssuer = "UavPms";
    private const string JwtAudience = "UavPmsClient";

    private readonly PostgresFixture _pg;
    private OpsPostgresApiFactory? _factory;

    public Be204MaintenanceV3Gate5Tests(PostgresFixture pg) => _pg = pg;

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
        public Guid RegionA, RegionB;
        public Guid ProjectId, MissionId, TowerId;
        public Guid ConfirmedAnomalyId, UnconfirmedAnomalyId;
        public Guid OpenTicketId, MaterialLogId;
        public Guid AdminId, ManagerAId, ManagerBId, TechnicianAId, InspectorAId;
    }

    private async Task<World> SeedWorldAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var w = new World();
        await using var db = _pg.CreateContext();

        var regionA = new Region { Code = $"R204A-{tag}", Name = "Region 204 A", Type = "Province" };
        var regionB = new Region { Code = $"R204B-{tag}", Name = "Region 204 B", Type = "Province" };
        db.Regions.AddRange(regionA, regionB);
        await db.SaveChangesAsync();

        foreach (var roleName in new[] { UserRoles.SystemAdmin, UserRoles.Manager, UserRoles.Technician, UserRoles.Inspector, UserRoles.Analyst })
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
            var email = $"{key}-{tag}@be204.test";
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
                db.UserGeographicScopes.Add(new UserGeographicScope { UserId = userId, RegionId = scopeRegionId.Value });
            return userId;
        }

        w.RegionA = regionA.Id;
        w.RegionB = regionB.Id;
        w.AdminId = await SeedUserAsync("adm", UserRoles.SystemAdmin, null);
        w.ManagerAId = await SeedUserAsync("mgra", UserRoles.Manager, regionA.Id);
        w.ManagerBId = await SeedUserAsync("mgrb", UserRoles.Manager, regionB.Id);
        w.TechnicianAId = await SeedUserAsync("techa", UserRoles.Technician, regionA.Id);
        w.InspectorAId = await SeedUserAsync("inspa", UserRoles.Inspector, regionA.Id);

        var project = new InspectionProject
        {
            ProjectCode = $"PRJ204-{tag}",
            Name = $"Project {tag}",
            RegionId = regionA.Id,
            ManagerId = w.ManagerAId,
            Status = InspectionProjectStatus.Active,
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow.AddDays(30)
        };
        var line = new TransmissionLine { RegionId = regionA.Id, LineCode = $"L204-{tag}", Name = $"Line {tag}", VoltageKv = 110, IsActive = true };
        var tower = new Tower { RegionId = regionA.Id, TowerCode = $"T204-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.7, 10.77) { SRID = 4326 } };
        var category = new DefectCategory { CategoryCode = $"CAT204-{tag}", CategoryName = "Nứt sứ", Description = "", SeverityWeight = 0.9, IsEmergencyClass = false };
        db.AddRange(project, line, tower, category);
        await db.SaveChangesAsync();

        var mission = new Mission
        {
            MissionCode = $"MS204-{tag}",
            Title = $"Mission {tag}",
            ProjectId = project.Id,
            RegionId = regionA.Id,
            ManagerId = w.ManagerAId,
            Status = MissionStatus.Completed
        };
        db.Missions.Add(mission);
        await db.SaveChangesAsync();

        var media = new InspectionMedia
        {
            MissionId = mission.Id,
            TowerId = tower.Id,
            MediaType = "Image",
            Source = InspectionMedia.SourceUavFlight,
            FileUrl = $"uav-media/{tag}.jpg",
            ValidationStatus = "PendingReview",
            CapturedAt = DateTime.UtcNow.AddHours(-2)
        };
        var confirmedAnomaly = new DetectedAnomaly
        {
            MediaId = media.Id,
            TargetAssetType = "Tower",
            TowerId = tower.Id,
            CategoryId = category.Id,
            BoundingBox = "{}",
            ConfidenceScore = 0.92,
            ValidationStatus = DetectedAnomaly.StatusConfirmed,
            AnalystNotes = "Confirmed defect"
        };
        var unconfirmedAnomaly = new DetectedAnomaly
        {
            MediaId = media.Id,
            TargetAssetType = "Tower",
            TowerId = tower.Id,
            CategoryId = category.Id,
            BoundingBox = "{}",
            ConfidenceScore = 0.72,
            ValidationStatus = "InReview",
            AnalystNotes = ""
        };
        db.AddRange(media, confirmedAnomaly, unconfirmedAnomaly);
        await db.SaveChangesAsync();

        var openTicket = new MaintenanceTicket
        {
            TicketCode = $"TK204-{tag}",
            AnomalyId = confirmedAnomaly.Id,
            ManagerId = w.ManagerAId,
            TechnicianId = w.TechnicianAId,
            Status = TicketStatus.Assigned,
            Priority = TicketPriority.High,
            Description = "Sửa chữa sứ nứt trên cột T204",
            AssignedAt = DateTime.UtcNow.AddMinutes(-30)
        };
        var oldMaterial = new MaterialLog
        {
            TicketId = openTicket.Id,
            LoggedBy = w.TechnicianAId,
            ComponentName = "Chuỗi sứ thủy tinh 110kV",
            ComponentCode = "INS-110",
            QuantityUsed = 2,
            Unit = "bộ",
            FieldObservations = "Lịch sử vật tư cũ cần giữ nguyên read-only"
        };
        db.AddRange(openTicket, oldMaterial);
        await db.SaveChangesAsync();

        w.ProjectId = project.Id;
        w.MissionId = mission.Id;
        w.TowerId = tower.Id;
        w.ConfirmedAnomalyId = confirmedAnomaly.Id;
        w.UnconfirmedAnomalyId = unconfirmedAnomaly.Id;
        w.OpenTicketId = openTicket.Id;
        w.MaterialLogId = oldMaterial.Id;
        return w;
    }

    private static MultipartFormDataContent BuildProofForm(string proofType, string notes = "Ghi chú minh chứng")
    {
        var form = new MultipartFormDataContent();
        var bytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0xFF, 0xD9 };
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(content, "file", $"{proofType.ToLowerInvariant()}.jpg");
        form.Add(new StringContent(proofType), "proofType");
        form.Add(new StringContent(notes), "technicianNotes");
        return form;
    }

    [Fact]
    public async Task FR001_MaterialsEndpoint_Returns410Gone_AndPreservesReadOnlyMaterialLogs()
    {
        if (!_pg.Available) return;
        var w = await SeedWorldAsync();

        var unauthResp = await AnonymousClient().PostAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/materials", new
        {
            componentName = "Dây tiếp địa",
            quantityUsed = 1,
            unit = "cuộn"
        });
        unauthResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var techResp = await Client(w.TechnicianAId, UserRoles.Technician).PostAsJsonAsync(
            $"/api/v1/maintenance/tickets/{w.OpenTicketId}/materials",
            new { componentName = "Dây tiếp địa", quantityUsed = 1, unit = "cuộn" });
        techResp.StatusCode.Should().Be(HttpStatusCode.Gone);
        var techJson = await techResp.Content.ReadFromJsonAsync<JsonElement>();
        techJson.GetProperty("success").GetBoolean().Should().BeFalse();
        techJson.GetProperty("errorCode").GetString().Should().Be("ENDPOINT_GONE");

        var detailResp = await Client(w.ManagerAId, UserRoles.Manager).GetAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}");
        detailResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var detailJson = await detailResp.Content.ReadFromJsonAsync<JsonElement>();
        var materials = detailJson.GetProperty("data").GetProperty("materialLogs").EnumerateArray().ToList();
        materials.Should().ContainSingle(m => m.GetProperty("id").GetGuid() == w.MaterialLogId);
    }

    [Fact]
    public async Task FR002_CreateTicket_RequiresConfirmedAndNoActiveTicket_AndAutoFillsMissionProject()
    {
        if (!_pg.Available) return;
        var w = await SeedWorldAsync();
        var mgrClient = Client(w.ManagerAId, UserRoles.Manager);

        // Chưa Confirmed -> 400 ANOMALY_NOT_CONFIRMED
        var unconfirmedResp = await mgrClient.PostAsJsonAsync("/api/v1/maintenance/tickets", new
        {
            anomalyId = w.UnconfirmedAnomalyId,
            priority = "High",
            description = "Không được phép tạo từ anomaly chưa duyệt"
        });
        unconfirmedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await unconfirmedResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be("ANOMALY_NOT_CONFIRMED");

        // Đang có phiếu Assigned -> 409 TICKET_ALREADY_OPEN
        var duplicateResp = await mgrClient.PostAsJsonAsync("/api/v1/maintenance/tickets", new
        {
            anomalyId = w.ConfirmedAnomalyId,
            priority = "High",
            description = "Không được tạo trùng phiếu đang mở"
        });
        duplicateResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await duplicateResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be(ConflictErrorCodes.TicketAlreadyOpen);

        // Hủy phiếu cũ -> tạo lại phiếu mới (TechnicianId nullable -> Open) & tự điền MissionId + ProjectId
        var cancelResp = await mgrClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new
        {
            status = "Cancelled",
            cancelReason = "Cần lập lại phiếu mới"
        });
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var recreateResp = await mgrClient.PostAsJsonAsync("/api/v1/maintenance/tickets", new
        {
            anomalyId = w.ConfirmedAnomalyId,
            priority = "Emergency",
            description = "Tạo lại phiếu sau khi hủy"
        });
        recreateResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdData = (await recreateResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        createdData.GetProperty("status").GetString().Should().Be("Open");
        createdData.GetProperty("technicianId").ValueKind.Should().Be(JsonValueKind.Null);
        createdData.GetProperty("missionId").GetGuid().Should().Be(w.MissionId);
        createdData.GetProperty("projectId").GetGuid().Should().Be(w.ProjectId);

        // Inspector/Manager ngoài vùng -> 403; Anomaly không tồn tại -> 404
        (await Client(w.InspectorAId, UserRoles.Inspector).PostAsJsonAsync("/api/v1/maintenance/tickets", new
        {
            anomalyId = w.ConfirmedAnomalyId, priority = "High", description = "Forbidden role"
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await Client(w.ManagerBId, UserRoles.Manager).PostAsJsonAsync("/api/v1/maintenance/tickets", new
        {
            anomalyId = w.ConfirmedAnomalyId, priority = "High", description = "Wrong region"
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await mgrClient.PostAsJsonAsync("/api/v1/maintenance/tickets", new
        {
            anomalyId = Guid.NewGuid(), priority = "High", description = "Missing anomaly"
        })).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task FR003_To_FR006_FullRepairLifecycle_D07_BeforeAfter_ReworkHistory_AndCloseNotes()
    {
        if (!_pg.Available) return;
        var w = await SeedWorldAsync();
        var techClient = Client(w.TechnicianAId, UserRoles.Technician);
        var mgrClient = Client(w.ManagerAId, UserRoles.Manager);
        var adminClient = Client(w.AdminId, UserRoles.SystemAdmin);

        // D-07: SystemAdmin & Manager không được bắt đầu sửa hoặc gửi nghiệm thu
        (await adminClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new { status = "InProgress" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await mgrClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new { status = "InProgress" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Bắt đầu lần 1 -> ghi ActualStartedAt (StartedAt)
        var startResp = await techClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new { status = "InProgress" });
        startResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstStartedAt = (await startResp.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("actualStartedAt").GetDateTime();

        // Tải ảnh After trước -> UploadProof trả đúng proofType = After
        var afterResp = await techClient.PostAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/proof", BuildProofForm("After"));
        afterResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await afterResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("proofType").GetString().Should().Be("After");

        // Bỏ fallback ảnh defect: chưa có ảnh Before rõ ràng -> 400 REPAIR_PROOF_BEFORE_AFTER_REQUIRED
        var noBeforeSubmit = await techClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new
        {
            status = "PendingVerification",
            rootCause = "Sứ cách điện nứt do phóng điện bề mặt lâu ngày",
            correctiveAction = "Thay thế chuỗi sứ cách điện mới đạt chuẩn",
            executionMethod = "PowerCut",
            actualCompletedAt = DateTime.UtcNow.AddSeconds(-2)
        });
        noBeforeSubmit.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await noBeforeSubmit.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be("REPAIR_PROOF_BEFORE_AFTER_REQUIRED");

        // Tải ảnh Before -> UploadProof trả đúng proofType = Before
        var beforeResp = await techClient.PostAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/proof", BuildProofForm("Before"));
        beforeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await beforeResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("proofType").GetString().Should().Be("Before");

        // Sai ExecutionMethod / ActualCompletedAt trước StartedAt / tương lai / RootCause ngắn -> 400
        (await techClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new
        {
            status = "PendingVerification",
            rootCause = "Sứ cách điện nứt do phóng điện bề mặt lâu ngày",
            correctiveAction = "Thay thế chuỗi sứ cách điện mới đạt chuẩn",
            executionMethod = "DroneDrop",
            actualCompletedAt = DateTime.UtcNow.AddSeconds(-2)
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await techClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new
        {
            status = "PendingVerification",
            rootCause = "Sứ cách điện nứt do phóng điện bề mặt lâu ngày",
            correctiveAction = "Thay thế chuỗi sứ cách điện mới đạt chuẩn",
            executionMethod = "Hotline",
            actualCompletedAt = DateTime.UtcNow.AddMinutes(5)
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Submit lần 1 hợp lệ
        var submit1Resp = await techClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new
        {
            status = "PendingVerification",
            rootCause = "Sứ cách điện bị nứt rạn do lão hóa nhiệt và bụi bẩn",
            correctiveAction = "Thay thế chuỗi sứ cách điện 110kV mới và siết bulông",
            executionMethod = "Hotline",
            actualCompletedAt = DateTime.UtcNow.AddSeconds(-1)
        });
        submit1Resp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Close thiếu VerificationNotes -> 400 VERIFICATION_NOTES_REQUIRED
        var closeNoNotes = await mgrClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/close", new { });
        closeNoNotes.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await closeNoNotes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be("VERIFICATION_NOTES_REQUIRED");

        // Rework thiếu lý do -> 400 REWORK_REASON_REQUIRED
        (await mgrClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new { status = "InProgress" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Rework vòng 1 -> giữ nguyên ActualStartedAt & ghi dòng Rework #1
        var rework1Resp = await mgrClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new
        {
            status = "InProgress",
            reworkReason = "Ảnh sau sửa còn lóa nắng, cần chụp lại góc trực diện"
        });
        rework1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rework1Data = (await rework1Resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        rework1Data.GetProperty("actualStartedAt").GetDateTime().Should().BeCloseTo(firstStartedAt, TimeSpan.FromMilliseconds(5));

        // Submit lần 2 -> đặt ResubmittedAt trên dòng Rework #1, sau đó Rework vòng 2
        var submit2Resp = await techClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new
        {
            status = "PendingVerification",
            rootCause = "Sứ cách điện bị nứt rạn do lão hóa nhiệt và bụi bẩn",
            correctiveAction = "Đã thay chuỗi sứ 110kV mới và chụp lại ảnh rõ nét góc cận",
            executionMethod = "PowerCut",
            actualCompletedAt = DateTime.UtcNow.AddSeconds(-1)
        });
        submit2Resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var rework2Resp = await mgrClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new
        {
            status = "InProgress",
            reworkReason = "Bổ sung mô tả mô-men siết bulông vào CorrectiveAction"
        });
        rework2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await rework2Resp.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("actualStartedAt").GetDateTime().Should().BeCloseTo(firstStartedAt, TimeSpan.FromMilliseconds(5));

        // Submit lần 3 và Manager đóng phiếu với VerificationNotes
        var submit3Resp = await techClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new
        {
            status = "PendingVerification",
            rootCause = "Sứ cách điện bị nứt rạn do lão hóa nhiệt và bụi bẩn",
            correctiveAction = "Đã thay chuỗi sứ 110kV mới và siết bulông đủ mô-men chuẩn",
            executionMethod = "PowerCut",
            actualCompletedAt = DateTime.UtcNow.AddSeconds(-1)
        });
        submit3Resp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Technician không được đóng phiếu -> 403
        (await techClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/close", new
        {
            verificationNotes = "Tự nghiệm thu"
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var closeResp = await mgrClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/close", new
        {
            verificationNotes = "Đã đối chiếu ảnh trước/sau và thông số, nghiệm thu đạt chuẩn"
        });
        closeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var closedData = (await closeResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        closedData.GetProperty("status").GetString().Should().Be("Closed");
        closedData.GetProperty("verificationNotes").GetString().Should().Be("Đã đối chiếu ảnh trước/sau và thông số, nghiệm thu đạt chuẩn");
        closedData.GetProperty("executionMethod").GetString().Should().Be("PowerCut");
        closedData.GetProperty("actualStartedAt").GetDateTime().Should().BeCloseTo(firstStartedAt, TimeSpan.FromMilliseconds(5));
        var reworks = closedData.GetProperty("reworks").EnumerateArray().ToList();
        reworks.Should().HaveCount(2);
        reworks[0].GetProperty("reworkNumber").GetInt32().Should().Be(1);
        reworks[0].GetProperty("resubmittedAt").ValueKind.Should().NotBe(JsonValueKind.Null);
        reworks[1].GetProperty("reworkNumber").GetInt32().Should().Be(2);
        reworks[1].GetProperty("resubmittedAt").ValueKind.Should().NotBe(JsonValueKind.Null);

        await using var verifyDb = _pg.CreateContext();
        (await verifyDb.DetectedAnomalies.SingleAsync(a => a.Id == w.ConfirmedAnomalyId)).ValidationStatus.Should().Be("Resolved");
    }

    [Fact]
    public async Task FR007_CancelTicket_PreservesConfirmedAnomaly_AndListPagination1BasedDesc()
    {
        if (!_pg.Available) return;
        var w = await SeedWorldAsync();
        var mgrClient = Client(w.ManagerAId, UserRoles.Manager);

        var cancelResp = await mgrClient.PutAsJsonAsync($"/api/v1/maintenance/tickets/{w.OpenTicketId}/status", new
        {
            status = "Cancelled",
            cancelReason = "Hủy để chuyển đội thi công khác"
        });
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);

        await using (var db = _pg.CreateContext())
        {
            var anomaly = await db.DetectedAnomalies.SingleAsync(a => a.Id == w.ConfirmedAnomalyId);
            anomaly.IsDeleted.Should().BeFalse();
            anomaly.ValidationStatus.Should().Be(DetectedAnomaly.StatusConfirmed);
        }

        var createResp = await mgrClient.PostAsJsonAsync("/api/v1/maintenance/tickets", new
        {
            anomalyId = w.ConfirmedAnomalyId,
            priority = "High",
            description = "Phiếu mới thay thế phiếu đã hủy"
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var secondId = (await createResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetGuid();

        // Phân trang page=1&pageSize=1 trả bản ghi mới nhất trước (secondId)
        var page1Resp = await mgrClient.GetAsync("/api/v1/maintenance/tickets?page=1&pageSize=1");
        page1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var page1Data = (await page1Resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        page1Data.GetProperty("page").GetInt32().Should().Be(1);
        page1Data.GetProperty("items")[0].GetProperty("id").GetGuid().Should().Be(secondId);
    }

    [Fact]
    public async Task FR002_PostgresSchema_HasV3ColumnsReworkTableMaterialLogsIntact_AndCheckConstraint()
    {
        if (!_pg.Available) return;
        var w = await SeedWorldAsync();
        await using var db = _pg.CreateContext();
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT count(*) FROM information_schema.tables
            WHERE table_name IN ('MaintenanceTicketReworks', 'MaterialLogs')
            """;
        Convert.ToInt32(await cmd.ExecuteScalarAsync()).Should().Be(2);

        cmd.CommandText = """
            SELECT count(*) FROM information_schema.columns
            WHERE table_name = 'MaintenanceTickets'
              AND column_name IN ('MissionId', 'ProjectId', 'RootCause', 'CorrectiveAction', 'ExecutionMethod', 'ActualCompletedAt', 'VerificationNotes')
            """;
        Convert.ToInt32(await cmd.ExecuteScalarAsync()).Should().Be(7);

        var act = () => db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "MaintenanceTickets" SET "ExecutionMethod" = 'InvalidMethod' WHERE "Id" = {w.OpenTicketId}
            """);
        await act.Should().ThrowAsync<PostgresException>().Where(e => e.SqlState == "23514");
    }
}

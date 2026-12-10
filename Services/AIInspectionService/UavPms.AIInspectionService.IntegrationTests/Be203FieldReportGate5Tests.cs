using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using Npgsql;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.AIInspectionService.IntegrationTests;

/// <summary>
/// BE-REQ-203 Gate 5 Integration Tests (HTTP + JWT + PostgreSQL/PostGIS thật).
/// Phủ FR-001..FR-008 &amp; HC-01..HC-05: danh mục OTHER, DB XOR + MediaId nullable + AnomalyMedia,
/// báo lỗi hiện trường (Inspector/Technician theo UserGeographicScopes trực tiếp, không GPS, không FastAPI),
/// thông báo khẩn dedupe cho Analyst, gắn Span/Tower, Approve -> Open Ticket (TechnicianId=null) &amp; Reject.
/// </summary>
[Collection(AiPostgresCollection.Name)]
public sealed class Be203FieldReportGate5Tests
{
    private const string FieldReportsUrl = "/api/v1/field-reports";
    private const string DefectCategoriesUrl = "/api/v1/defect-categories";
    private const string AnomaliesUrl = "/api/v1/anomalies";

    private readonly AiPostgresApiFixture _fx;

    public Be203FieldReportGate5Tests(AiPostgresApiFixture fx) => _fx = fx;

    private sealed class World
    {
        public Guid RegionA, RegionB, RegionParent, RegionChild;
        public Guid TowerA1, TowerA2, TowerB1, TowerChild;
        public Guid SpanA12, SpanB;
        public Guid Admin, ManagerA, InspectorA, TechnicianA, InspectorB;
        public Guid AnalystA1, AnalystA2, AnalystB, AnalystParent;
        public Guid TicketRegionA, TicketRegionB;
    }

    private static byte[] ValidJpegBytes() =>
        new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0xFF, 0xD9 };

    private static byte[] ValidPngBytes() =>
        new byte[]
        {
            137, 80, 78, 71, 13, 10, 26, 10,
            0, 0, 0, 13, 73, 72, 68, 82,
            0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82
        };

    private static MultipartFormDataContent BuildFieldReportForm(
        string targetAssetType,
        Guid? towerId,
        Guid? spanId,
        string categoryCode,
        string severity,
        string description,
        Guid? sourceTicketId = null,
        bool includeFiles = true,
        bool secondFile = false,
        string fileName = "field1.jpg",
        string contentType = "image/jpeg")
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(targetAssetType), "targetAssetType");
        if (towerId.HasValue) form.Add(new StringContent(towerId.Value.ToString()), "towerId");
        if (spanId.HasValue) form.Add(new StringContent(spanId.Value.ToString()), "spanId");
        form.Add(new StringContent(categoryCode), "categoryCode");
        form.Add(new StringContent(severity), "severity");
        form.Add(new StringContent(description), "description");
        if (sourceTicketId.HasValue) form.Add(new StringContent(sourceTicketId.Value.ToString()), "sourceTicketId");

        if (includeFiles)
        {
            var c1 = new ByteArrayContent(contentType == "image/png" ? ValidPngBytes() : ValidJpegBytes());
            c1.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            form.Add(c1, "files", fileName);

            if (secondFile)
            {
                var c2 = new ByteArrayContent(ValidPngBytes());
                c2.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                form.Add(c2, "files", "field2.png");
            }
        }

        return form;
    }

    private async Task<World> SeedWorldAsync()
    {
        var w = new World();
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using var db = _fx.CreateOpsContext();

        Region NewRegion(string code, Guid? parentId = null) =>
            new() { Code = $"{code}-{tag}", Name = $"{code} {tag}", Type = "Province", ParentId = parentId };

        var regionA = NewRegion("A203");
        var regionB = NewRegion("B203");
        var regionParent = NewRegion("P203");
        db.Regions.AddRange(regionA, regionB, regionParent);
        await db.SaveChangesAsync();

        var regionChild = NewRegion("C203", regionParent.Id);
        db.Regions.Add(regionChild);
        await db.SaveChangesAsync();

        var lineA = new TransmissionLine { RegionId = regionA.Id, LineCode = $"LA-{tag}", Name = $"Line A {tag}", VoltageKv = 110, IsActive = true };
        var lineB = new TransmissionLine { RegionId = regionB.Id, LineCode = $"LB-{tag}", Name = $"Line B {tag}", VoltageKv = 110, IsActive = true };
        var lineC = new TransmissionLine { RegionId = regionChild.Id, LineCode = $"LC-{tag}", Name = $"Line C {tag}", VoltageKv = 110, IsActive = true };
        db.TransmissionLines.AddRange(lineA, lineB, lineC);
        await db.SaveChangesAsync();

        var towerA1 = new Tower { RegionId = regionA.Id, TransmissionLineId = lineA.Id, SequenceOrder = 1, TowerCode = $"TA1-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.70, 10.77) { SRID = 4326 } };
        var towerA2 = new Tower { RegionId = regionA.Id, TransmissionLineId = lineA.Id, SequenceOrder = 2, TowerCode = $"TA2-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.71, 10.78) { SRID = 4326 } };
        var towerB1 = new Tower { RegionId = regionB.Id, TransmissionLineId = lineB.Id, SequenceOrder = 1, TowerCode = $"TB1-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.80, 10.80) { SRID = 4326 } };
        var towerB2 = new Tower { RegionId = regionB.Id, TransmissionLineId = lineB.Id, SequenceOrder = 2, TowerCode = $"TB2-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.81, 10.81) { SRID = 4326 } };
        var towerChild = new Tower { RegionId = regionChild.Id, TransmissionLineId = lineC.Id, SequenceOrder = 1, TowerCode = $"TC1-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.65, 10.75) { SRID = 4326 } };
        db.Towers.AddRange(towerA1, towerA2, towerB1, towerB2, towerChild);
        await db.SaveChangesAsync();

        var spanA12 = new Span
        {
            TransmissionLineId = lineA.Id, FromTowerId = towerA1.Id, ToTowerId = towerA2.Id,
            SpanCode = $"{lineA.LineCode}:{towerA1.TowerCode}-{towerA2.TowerCode}", SequenceOrder = 1,
            Geom = new LineString(new[] { new Coordinate(106.70, 10.77), new Coordinate(106.71, 10.78) }) { SRID = 4326 },
            LengthMeters = 1400, IsActive = true
        };
        var spanB = new Span
        {
            TransmissionLineId = lineB.Id, FromTowerId = towerB1.Id, ToTowerId = towerB2.Id,
            SpanCode = $"{lineB.LineCode}:{towerB1.TowerCode}-{towerB2.TowerCode}", SequenceOrder = 1,
            Geom = new LineString(new[] { new Coordinate(106.80, 10.80), new Coordinate(106.81, 10.81) }) { SRID = 4326 },
            LengthMeters = 1400, IsActive = true
        };
        db.Spans.AddRange(spanA12, spanB);

        // Đảm bảo Role chuẩn tồn tại
        foreach (var roleName in new[] { UserRoles.SystemAdmin, UserRoles.Manager, UserRoles.Inspector, UserRoles.Analyst, UserRoles.Technician })
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Roles" ("RoleName", "Description")
                VALUES ({roleName}, {roleName})
                ON CONFLICT ("RoleName") DO NOTHING
                """);
        }

        var users = new Dictionary<string, Guid>();
        async Task SeedUserAsync(string key, string roleName, Guid? scopeRegionId)
        {
            var userId = Guid.NewGuid();
            var email = $"{key.ToLowerInvariant()}-{tag}@be203.test";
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
            users[key] = userId;
        }

        await SeedUserAsync("Admin", UserRoles.SystemAdmin, null);
        await SeedUserAsync("ManagerA", UserRoles.Manager, regionA.Id);
        await SeedUserAsync("InspectorA", UserRoles.Inspector, regionA.Id);
        await SeedUserAsync("TechnicianA", UserRoles.Technician, regionA.Id);
        await SeedUserAsync("InspectorB", UserRoles.Inspector, regionB.Id);
        await SeedUserAsync("AnalystA1", UserRoles.Analyst, regionA.Id);
        await SeedUserAsync("AnalystA2", UserRoles.Analyst, regionA.Id);
        await SeedUserAsync("AnalystB", UserRoles.Analyst, regionB.Id);
        await SeedUserAsync("AnalystParent", UserRoles.Analyst, regionParent.Id);

        // Tạo dữ liệu source ticket hợp lệ ở RegionA và khác vùng ở RegionB
        var catCode = $"CAT203-{tag}";
        var cat = new DefectCategory { CategoryCode = catCode, CategoryName = "Ăn mòn", Description = "Test", SeverityWeight = 0.7, IsEmergencyClass = false };
        db.DefectCategories.Add(cat);
        await db.SaveChangesAsync();

        async Task<Guid> SeedTicketAsync(Guid managerId, Guid towerId, string suffix, Guid? technicianId = null)
        {
            var mission = new Mission { Id = Guid.NewGuid(), MissionCode = $"MS-{suffix}-{tag}", Title = suffix, ManagerId = managerId, RegionId = towerId == towerA1.Id ? regionA.Id : regionB.Id, Status = MissionStatus.Completed };
            var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = towerId, MediaType = "Image", FileUrl = $"uav-media/{tag}-{suffix}.jpg", ValidationStatus = "PendingReview", CapturedAt = DateTime.UtcNow };
            var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), MediaId = media.Id, TowerId = towerId, CategoryId = cat.Id, BoundingBox = "{}", ConfidenceScore = 0.9, ValidationStatus = DetectedAnomaly.StatusConfirmed, AnalystNotes = "ok" };
            var ticket = new MaintenanceTicket
            {
                Id = Guid.NewGuid(), TicketCode = $"TKT-{suffix}-{tag}", AnomalyId = anomaly.Id,
                ManagerId = managerId, TechnicianId = technicianId, Status = TicketStatus.Closed, Priority = TicketPriority.Medium,
                Description = "Phiếu gốc đã hoàn tất"
            };
            db.AddRange(mission, media, anomaly, ticket);
            await db.SaveChangesAsync();
            return ticket.Id;
        }

        w.TicketRegionA = await SeedTicketAsync(users["ManagerA"], towerA1.Id, "TA", users["TechnicianA"]);
        w.TicketRegionB = await SeedTicketAsync(users["Admin"], towerB1.Id, "TB");

        (w.RegionA, w.RegionB, w.RegionParent, w.RegionChild) = (regionA.Id, regionB.Id, regionParent.Id, regionChild.Id);
        (w.TowerA1, w.TowerA2, w.TowerB1, w.TowerChild) = (towerA1.Id, towerA2.Id, towerB1.Id, towerChild.Id);
        (w.SpanA12, w.SpanB) = (spanA12.Id, spanB.Id);
        (w.Admin, w.ManagerA, w.InspectorA, w.TechnicianA, w.InspectorB) =
            (users["Admin"], users["ManagerA"], users["InspectorA"], users["TechnicianA"], users["InspectorB"]);
        (w.AnalystA1, w.AnalystA2, w.AnalystB, w.AnalystParent) =
            (users["AnalystA1"], users["AnalystA2"], users["AnalystB"], users["AnalystParent"]);

        return w;
    }

    [Fact]
    public async Task FR001_DefectCategories_Returns5AiClassesPlusManualOther()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();
        var client = _fx.Client(w.InspectorA, UserRoles.Inspector);

        var resp = await client.GetAsync(DefectCategoriesUrl);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("success").GetBoolean().Should().BeTrue();
        var codes = body.GetProperty("data").EnumerateArray()
            .Select(x => (Code: x.GetProperty("categoryCode").GetString(), IsManualOnly: x.GetProperty("isManualOnly").GetBoolean()))
            .ToList();

        codes.Select(c => c.Code).Should().Contain(new[]
        {
            "BIRD_NEST", "BROKEN_INSULATOR", "BROKEN_STRAND", "FLASHOVER", "FOREIGN_OBJECT", "OTHER"
        });
        codes.Select(c => c.Code).Should().NotContain(new[]
        {
            "CORROSION", "CRACK", "HOTSPOT", "VEGETATION"
        });
        codes.Single(c => c.Code == "OTHER").IsManualOnly.Should().BeTrue();
        codes.Single(c => c.Code == "FLASHOVER").IsManualOnly.Should().BeFalse();
    }

    [Fact]
    public async Task FR002_PostgresSchema_EnforcesAssetXor_NullableMediaId_AndAnomalyMediaJoin()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();
        await using var db = _fx.CreateOpsContext();

        // Kiểm tra tồn tại bảng AnomalyMedia & cột mới trên DetectedAnomalies / InspectionMedia
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT is_nullable FROM information_schema.columns
            WHERE table_name = 'DetectedAnomalies' AND column_name = 'MediaId'
            """;
        (await cmd.ExecuteScalarAsync())?.ToString().Should().Be("YES");

        cmd.CommandText = """
            SELECT count(*) FROM information_schema.tables WHERE table_name = 'AnomalyMedia'
            """;
        Convert.ToInt32(await cmd.ExecuteScalarAsync()).Should().Be(1);

        // Chèn DetectedAnomaly có cả TowerId và SpanId -> CHECK constraint phải chặn
        var emptyJson = "{}";
        var actBothAssets = async () => await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "DetectedAnomalies"
            ("Id", "CategoryId", "TowerId", "SpanId", "TargetAssetType", "BoundingBox", "ConfidenceScore", "ValidationStatus", "AnalystNotes", "CreatedAt", "IsDeleted")
            SELECT {Guid.NewGuid()}, c."Id", {w.TowerA1}, {w.SpanA12}, 'Tower', {emptyJson}::jsonb, 0.6, 'InReview', '', now(), false
            FROM "DefectCategories" c LIMIT 1
            """);
        await actBothAssets.Should().ThrowAsync<PostgresException>();

        // Chèn DetectedAnomaly Confirmed không có TowerId lẫn SpanId -> CHECK constraint phải chặn (supersede FR-012)
        var actConfirmedNoAsset = async () => await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "DetectedAnomalies"
            ("Id", "CategoryId", "BoundingBox", "ConfidenceScore", "ValidationStatus", "AnalystNotes", "CreatedAt", "IsDeleted")
            SELECT {Guid.NewGuid()}, c."Id", {emptyJson}::jsonb, 0.6, 'Confirmed', '', now(), false
            FROM "DefectCategories" c LIMIT 1
            """);
        await actConfirmedNoAsset.Should().ThrowAsync<PostgresException>();
    }

    [Fact]
    public async Task FR003_FR005_FieldReportCreate_EnforcesScopeXorDescriptionSourceTicket_NoFastApi_AndNotifiesEmergencyAnalystsDeduped()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();
        var inspectorA = _fx.Client(w.InspectorA, UserRoles.Inspector);
        var technicianA = _fx.Client(w.TechnicianA, UserRoles.Technician);
        var managerA = _fx.Client(w.ManagerA, UserRoles.Manager);

        // 1. Manager không được tạo báo lỗi hiện trường -> 403
        using var mgrForm = BuildFieldReportForm("Tower", w.TowerA1, null, "OTHER", "Normal", "Phát hiện bất thường trên thân cột cần xử lý.");
        (await managerA.PostAsync(FieldReportsUrl, mgrForm)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. InspectorA gửi lỗi ở RegionB hoặc RegionChild (con của RegionParent) -> 403
        using var crossRegionForm = BuildFieldReportForm("Tower", w.TowerB1, null, "OTHER", "Normal", "Báo lỗi cột thuộc vùng khác phạm vi được gán.");
        (await inspectorA.PostAsync(FieldReportsUrl, crossRegionForm)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Mô tả < 10 ký tự -> 400
        using var shortDesc = BuildFieldReportForm("Tower", w.TowerA1, null, "OTHER", "Normal", "Quá ngắn");
        (await inspectorA.PostAsync(FieldReportsUrl, shortDesc)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Vi phạm XOR (truyền cả TowerId và SpanId) -> 400
        using var bothAssets = BuildFieldReportForm("Tower", w.TowerA1, w.SpanA12, "OTHER", "Normal", "Báo lỗi gắn cả cột và khoảng cột phải bị chặn.");
        (await inspectorA.PostAsync(FieldReportsUrl, bothAssets)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. SourceTicketId ngoài quyền và ID không tồn tại trả cùng 404.
        using var wrongSourceTicket = BuildFieldReportForm("Tower", w.TowerA1, null, "OTHER", "Normal", "Báo lỗi tham chiếu phiếu khác vùng phải lỗi.", w.TicketRegionB);
        (await inspectorA.PostAsync(FieldReportsUrl, wrongSourceTicket)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var ticketOfAnotherRole = BuildFieldReportForm("Tower", w.TowerA1, null, "OTHER", "Normal", "Báo lỗi tham chiếu phiếu không được giao.", w.TicketRegionA);
        (await inspectorA.PostAsync(FieldReportsUrl, ticketOfAnotherRole)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var missingSourceTicket = BuildFieldReportForm("Tower", w.TowerA1, null, "OTHER", "Normal", "Báo lỗi tham chiếu phiếu không tồn tại.", Guid.NewGuid());
        (await technicianA.PostAsync(FieldReportsUrl, missingSourceTicket)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 6. TechnicianA tạo báo lỗi Emergency trên Span kèm 2 ảnh & SourceTicketId cùng vùng -> 201 Created
        await using (var dbBefore = _fx.CreateOpsContext())
        {
            var runCountBefore = await dbBefore.AIAnalysisRuns.CountAsync();
            using var okForm = BuildFieldReportForm(
                "Span", null, w.SpanA12, "OTHER", "Emergency",
                "Phát hiện dây dẫn bị tưa gần mối nối khoảng cột giữa T1 và T2.",
                w.TicketRegionA, includeFiles: true, secondFile: true);
            var createResp = await technicianA.PostAsync(FieldReportsUrl, okForm);
            createResp.StatusCode.Should().Be(HttpStatusCode.Created);

            var payload = await createResp.Content.ReadFromJsonAsync<JsonElement>();
            payload.GetProperty("success").GetBoolean().Should().BeTrue();
            var data = payload.GetProperty("data");
            var anomalyId = data.GetProperty("id").GetGuid();
            data.GetProperty("targetAssetType").GetString().Should().Be("Span");
            data.GetProperty("spanId").GetGuid().Should().Be(w.SpanA12);
            data.GetProperty("categoryCode").GetString().Should().Be("OTHER");
            data.GetProperty("severity").GetString().Should().Be("Emergency");
            data.GetProperty("confidenceScore").GetDouble().Should().Be(1.0);
            data.GetProperty("sourceTicketId").GetGuid().Should().Be(w.TicketRegionA);
            data.GetProperty("validationStatus").GetString().Should().Be("InReview");
            data.GetProperty("mediaItems").GetArrayLength().Should().Be(2);

            await using var dbAfter = _fx.CreateOpsContext();
            // Không đẩy FastAPI -> không tạo AIAnalysisRun mới
            (await dbAfter.AIAnalysisRuns.CountAsync()).Should().Be(runCountBefore);

            // Phiếu gốc không bị sửa
            var oldTicket = await dbAfter.MaintenanceTickets.SingleAsync(t => t.Id == w.TicketRegionA);
            oldTicket.Status.Should().Be(TicketStatus.Closed);
            oldTicket.Description.Should().Be("Phiếu gốc đã hoàn tất");

            // FR-005: thông báo Emergency bắn ngay cho mọi Analyst trực tiếp ở RegionA (AnalystA1, AnalystA2), KHÔNG bắn AnalystB hay AnalystParent
            var notifications = await dbAfter.Notifications
                .Where(n => n.ReferenceId == anomalyId && n.Type == NotificationTypes.FieldReportEmergency)
                .ToListAsync();
            notifications.Select(n => n.UserId).Should().BeEquivalentTo(new[] { w.AnalystA1, w.AnalystA2 });

            var pushPayloads = await dbAfter.OutboxMessages
                .Where(m => m.MessageType == "NotificationPushEvent")
                .Select(m => m.Payload)
                .ToListAsync();
            var outboxCount = pushPayloads.Count(p => p.Contains(anomalyId.ToString()));
            outboxCount.Should().Be(2);

            // Kiểm tra InspectionMedia có MissionId = NULL và Source = 'FieldReport'
            var conn = dbAfter.Database.GetDbConnection();
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                SELECT m."MissionId"::text, m."Source"
                FROM "AnomalyMedia" am
                JOIN "InspectionMedia" m ON m."Id" = am."MediaId"
                WHERE am."AnomalyId" = '{anomalyId}'
                """;
            await using var reader = await cmd.ExecuteReaderAsync();
            var rows = new List<(string? MissionId, string Source)>();
            while (await reader.ReadAsync())
            {
                rows.Add((reader.IsDBNull(0) ? null : reader.GetString(0), reader.GetString(1)));
            }
            rows.Should().HaveCount(2);
            rows.Should().OnlyContain(r => r.MissionId == null && r.Source == "FieldReport");
        }
    }

    [Fact]
    public async Task FR004_FR006_FR007_FR008_ListScope_AssignSpan_ValidateOpenTicket_RejectReason_And401()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();

        // 401 khi không có JWT
        var anon = _fx.AnonymousClient();
        (await anon.GetAsync(FieldReportsUrl)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var inspectorA = _fx.Client(w.InspectorA, UserRoles.Inspector);
        var inspectorB = _fx.Client(w.InspectorB, UserRoles.Inspector);
        var analystA = _fx.Client(w.AnalystA1, UserRoles.Analyst);
        var analystB = _fx.Client(w.AnalystB, UserRoles.Analyst);

        // Tạo 2 field report ở RegionA (1 Normal trên Tower, 1 Normal để Reject)
        using var f1 = BuildFieldReportForm("Tower", w.TowerA1, null, "OTHER", "Normal", "Báo lỗi hiện trường mức thường cần kiểm tra lại.", includeFiles: true);
        var r1 = await inspectorA.PostAsync(FieldReportsUrl, f1);
        r1.StatusCode.Should().Be(HttpStatusCode.Created);
        var id1 = (await r1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetGuid();

        using var f2 = BuildFieldReportForm("Tower", w.TowerA2, null, "BIRD_NEST", "Normal", "Báo lỗi thứ hai sẽ bị từ chối khi thẩm định.", includeFiles: true);
        var r2 = await inspectorA.PostAsync(FieldReportsUrl, f2);
        r2.StatusCode.Should().Be(HttpStatusCode.Created);
        var id2 = (await r2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetGuid();

        // FR-004: GET /field-reports dùng page/pageSize 1-based DESC & scope vùng
        var listRespA = await inspectorA.GetAsync($"{FieldReportsUrl}?page=1&pageSize=10");
        listRespA.StatusCode.Should().Be(HttpStatusCode.OK);
        var listA = (await listRespA.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        listA.Should().ContainInOrder(id2, id1);

        var listRespB = await inspectorB.GetAsync($"{FieldReportsUrl}?page=1&pageSize=10");
        var listB = (await listRespB.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        listB.Should().NotContain(id1);
        listB.Should().NotContain(id2);

        // FR-006: Analyst ngoài vùng không được đổi tài sản / duyệt -> 403
        (await analystB.PutAsJsonAsync($"{AnomaliesUrl}/{id1}/tower", new { targetAssetType = "Span", spanId = w.SpanA12 }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // FR-006: AnalystA đổi id1 sang SpanA12 (XOR) -> 200 OK
        var assignSpanResp = await analystA.PutAsJsonAsync($"{AnomaliesUrl}/{id1}/tower", new { targetAssetType = "Span", spanId = w.SpanA12 });
        assignSpanResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var assignData = (await assignSpanResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        assignData.GetProperty("targetAssetType").GetString().Should().Be("Span");
        assignData.GetProperty("spanId").GetGuid().Should().Be(w.SpanA12);
        assignData.GetProperty("towerId").ValueKind.Should().Be(JsonValueKind.Null);

        // FR-007: Approve id1 -> giữ chuỗi "Confirmed" + sinh 1 MaintenanceTicket Open (TechnicianId = null, SLA 7 ngày)
        var confirmResp = await analystA.PutAsJsonAsync($"{AnomaliesUrl}/{id1}/validate", new { status = "Confirmed", analystNotes = "Đã xác nhận lỗi hiện trường trên khoảng cột." });
        confirmResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var confirmData = (await confirmResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        confirmData.GetProperty("validationStatus").GetString().Should().Be("Confirmed");
        var ticketIdStr = confirmData.GetProperty("maintenanceTaskId").GetString();
        Guid.TryParse(ticketIdStr, out var createdTicketId).Should().BeTrue();

        await using (var dbCheck = _fx.CreateOpsContext())
        {
            var ticket = await dbCheck.MaintenanceTickets.SingleAsync(t => t.Id == createdTicketId);
            ticket.Status.Should().Be(TicketStatus.Open);
            ticket.TechnicianId.Should().BeNull();
            ticket.DueDate.Should().BeCloseTo(DateTime.UtcNow.AddDays(7), TimeSpan.FromMinutes(2));
        }

        // FR-007: Reject thiếu lý do -> 400; Reject đủ lý do -> Rejected, không sinh phiếu
        (await analystA.PutAsJsonAsync($"{AnomaliesUrl}/{id2}/validate", new { status = "Rejected", analystNotes = " " }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var rejectResp = await analystA.PutAsJsonAsync($"{AnomaliesUrl}/{id2}/validate", new { status = "Rejected", analystNotes = "Ảnh chụp mờ do lóa nắng, không phải lỗi." });
        rejectResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rejectData = (await rejectResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        rejectData.GetProperty("validationStatus").GetString().Should().Be("Rejected");
        rejectData.GetProperty("maintenanceTaskId").ValueKind.Should().Be(JsonValueKind.Null);

        await using (var dbCheck2 = _fx.CreateOpsContext())
        {
            (await dbCheck2.MaintenanceTickets.AnyAsync(t => t.AnomalyId == id2)).Should().BeFalse();
        }
    }
}

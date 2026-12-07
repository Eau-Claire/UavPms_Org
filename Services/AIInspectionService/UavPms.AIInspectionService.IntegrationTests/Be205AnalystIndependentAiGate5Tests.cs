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
/// BE-REQ-205 Gate 5 Integration Tests (AIInspectionService HTTP + JWT + PostgreSQL/PostGIS thật):
/// - FR-001: Cột & CHECK constraint AiProcessingStatus / ReviewStatus / ParentMediaId / TimestampSeconds / ReviewedById / ReviewedAt
/// - FR-003: POST .../mark-clean (quyết định 7b InProgress/Suspended/Completed, chặn Cancelled & Q3 MEDIA_HAS_UNREJECTED_ANOMALIES)
/// - FR-004: POST .../captured-frames (Q4 chỉ cho Video cha cùng mission, ManualFrame Skipped không đẩy FastAPI)
/// - FR-005: POST .../manual-anomalies (Confirmed ngay, sinh MaintenanceTicket Open, chặn Q3 MEDIA_LOCKED_CLEAN & Cancelled)
/// </summary>
[Collection(AiPostgresCollection.Name)]
public sealed class Be205AnalystIndependentAiGate5Tests
{
    private readonly AiPostgresApiFixture _fx;

    public Be205AnalystIndependentAiGate5Tests(AiPostgresApiFixture fx) => _fx = fx;

    private sealed class World
    {
        public Guid RegionA, RegionB;
        public Guid TowerA, TowerB, SpanA, ProjectA;
        public Guid MissionInProgress, MissionSuspended, MissionCompleted, MissionCancelled;
        public Guid VideoInProgress, ImageInProgress, ImageSuspended, ImageCompleted, ImageCancelled;
        public Guid VideoOtherMission;
        public Guid AdminId, ManagerAId, InspectorAId, AnalystAId, AnalystOtherId, TechnicianAId;
    }

    private static byte[] ValidJpegBytes() =>
        new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0xFF, 0xD9 };

    private async Task<World> SeedWorldAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var w = new World();
        await using var db = _fx.CreateOpsContext();

        var regionA = new Region { Code = $"R205A-{tag}", Name = "Region 205 A", Type = "Province" };
        var regionB = new Region { Code = $"R205B-{tag}", Name = "Region 205 B", Type = "Province" };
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
            var email = $"{key}-{tag}@be205.test";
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
        w.InspectorAId = await SeedUserAsync("inspa", UserRoles.Inspector, regionA.Id);
        w.AnalystAId = await SeedUserAsync("anaa", UserRoles.Analyst, regionA.Id);
        w.AnalystOtherId = await SeedUserAsync("anab", UserRoles.Analyst, regionB.Id);
        w.TechnicianAId = await SeedUserAsync("techa", UserRoles.Technician, regionA.Id);

        var project = new InspectionProject
        {
            ProjectCode = $"PRJ205-{tag}",
            Name = $"Project 205 {tag}",
            RegionId = regionA.Id,
            ManagerId = w.ManagerAId,
            Status = InspectionProjectStatus.Active,
            StartDate = DateTime.UtcNow.AddDays(-2),
            EndDate = DateTime.UtcNow.AddDays(30)
        };
        var lineA = new TransmissionLine { RegionId = regionA.Id, LineCode = $"LA205-{tag}", Name = "Line A", VoltageKv = 110, IsActive = true };
        var lineB = new TransmissionLine { RegionId = regionB.Id, LineCode = $"LB205-{tag}", Name = "Line B", VoltageKv = 110, IsActive = true };
        db.AddRange(project, lineA, lineB);
        await db.SaveChangesAsync();

        var tA1 = new Tower { RegionId = regionA.Id, TransmissionLineId = lineA.Id, SequenceOrder = 1, TowerCode = $"TA1-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.70, 10.77) { SRID = 4326 } };
        var tA2 = new Tower { RegionId = regionA.Id, TransmissionLineId = lineA.Id, SequenceOrder = 2, TowerCode = $"TA2-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.71, 10.78) { SRID = 4326 } };
        var tB1 = new Tower { RegionId = regionB.Id, TransmissionLineId = lineB.Id, SequenceOrder = 1, TowerCode = $"TB1-{tag}", TowerType = "Cột thép", IsActive = true, Geom = new Point(106.80, 10.80) { SRID = 4326 } };
        db.Towers.AddRange(tA1, tA2, tB1);
        await db.SaveChangesAsync();

        var spanA = new Span
        {
            TransmissionLineId = lineA.Id,
            FromTowerId = tA1.Id,
            ToTowerId = tA2.Id,
            SpanCode = $"{lineA.LineCode}:{tA1.TowerCode}-{tA2.TowerCode}",
            SequenceOrder = 1,
            Geom = new LineString(new[] { new Coordinate(106.70, 10.77), new Coordinate(106.71, 10.78) }) { SRID = 4326 },
            LengthMeters = 900,
            IsActive = true
        };
        db.Spans.Add(spanA);

        Mission NewMission(string suffix, MissionStatus status, Guid? regionId = null) => new()
        {
            MissionCode = $"MS205-{suffix}-{tag}",
            Title = $"Mission {suffix}",
            ProjectId = project.Id,
            RegionId = regionId ?? regionA.Id,
            ManagerId = w.ManagerAId,
            Status = status,
            StartedAt = DateTime.UtcNow.AddHours(-2)
        };

        var mProg = NewMission("IP", MissionStatus.InProgress);
        var mSusp = NewMission("SU", MissionStatus.Suspended);
        var mComp = NewMission("CO", MissionStatus.Completed);
        var mCanc = NewMission("CA", MissionStatus.Cancelled);
        var mOther = NewMission("OT", MissionStatus.InProgress, regionB.Id);
        db.Missions.AddRange(mProg, mSusp, mComp, mCanc, mOther);
        await db.SaveChangesAsync();

        foreach (var mission in new[] { mProg, mSusp, mComp, mCanc })
        {
            db.MissionAssignments.Add(new MissionAssignment
            {
                MissionId = mission.Id,
                UserId = w.AnalystAId,
                AssignmentRole = MissionAssignment.AnalystRole,
                Status = MissionAssignmentStatus.Active,
                ResponseStatus = MissionAssignmentResponse.Accepted,
                AssignedById = w.ManagerAId
            });
            db.MissionAssignments.Add(new MissionAssignment
            {
                MissionId = mission.Id,
                UserId = w.InspectorAId,
                AssignmentRole = MissionAssignment.InspectorRole,
                Status = MissionAssignmentStatus.Active,
                ResponseStatus = MissionAssignmentResponse.Accepted,
                AssignedById = w.ManagerAId
            });
        }

        InspectionMedia NewMedia(Guid missionId, string type, string file) => new()
        {
            MissionId = missionId,
            TowerId = tA1.Id,
            MediaType = type,
            Source = InspectionMedia.SourceUavFlight,
            FileUrl = file,
            ValidationStatus = "Failed",
            DurationSeconds = type == "Video" ? 120.0 : null,
            CapturedAt = DateTime.UtcNow.AddMinutes(-30)
        };

        var vidIp = NewMedia(mProg.Id, "Video", $"uav-media/v-{tag}.mp4");
        var imgIp = NewMedia(mProg.Id, "Image", $"uav-media/ip-{tag}.jpg");
        var imgSu = NewMedia(mSusp.Id, "Image", $"uav-media/su-{tag}.jpg");
        var imgCo = NewMedia(mComp.Id, "Image", $"uav-media/co-{tag}.jpg");
        var imgCa = NewMedia(mCanc.Id, "Image", $"uav-media/ca-{tag}.jpg");
        var vidOt = NewMedia(mOther.Id, "Video", $"uav-media/ot-{tag}.mp4");
        db.InspectionMedia.AddRange(vidIp, imgIp, imgSu, imgCo, imgCa, vidOt);
        await db.SaveChangesAsync();

        w.ProjectA = project.Id;
        w.TowerA = tA1.Id;
        w.TowerB = tB1.Id;
        w.SpanA = spanA.Id;
        (w.MissionInProgress, w.MissionSuspended, w.MissionCompleted, w.MissionCancelled) = (mProg.Id, mSusp.Id, mComp.Id, mCanc.Id);
        (w.VideoInProgress, w.ImageInProgress, w.ImageSuspended, w.ImageCompleted, w.ImageCancelled) = (vidIp.Id, imgIp.Id, imgSu.Id, imgCo.Id, imgCa.Id);
        w.VideoOtherMission = vidOt.Id;
        return w;
    }

    private static MultipartFormDataContent BuildFrameForm(double timestampSeconds, string fileName = "frame.jpg")
    {
        var form = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(ValidJpegBytes());
        bytes.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(bytes, "file", fileName);
        form.Add(new StringContent(timestampSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)), "timestampSeconds");
        return form;
    }

    [Fact]
    public async Task FR001_PostgresSchema_InspectionMediaHasV3ColumnsAndConstraints()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();
        await using var db = _fx.CreateOpsContext();
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT count(*) FROM information_schema.columns
            WHERE table_name = 'InspectionMedia'
              AND column_name IN ('AiProcessingStatus', 'ReviewStatus', 'ParentMediaId', 'TimestampSeconds', 'ReviewedById', 'ReviewedAt')
            """;
        Convert.ToInt32(await cmd.ExecuteScalarAsync()).Should().Be(6);

        var badAi = () => db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "InspectionMedia" SET "AiProcessingStatus" = 'UnknownAi' WHERE "Id" = {w.ImageInProgress}
            """);
        await badAi.Should().ThrowAsync<PostgresException>().Where(e => e.SqlState == "23514");

        var badReview = () => db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "InspectionMedia" SET "ReviewStatus" = 'Approved' WHERE "Id" = {w.ImageInProgress}
            """);
        await badReview.Should().ThrowAsync<PostgresException>().Where(e => e.SqlState == "23514");
    }

    [Fact]
    public async Task FR003_MarkClean_Follows7bStates_BlocksUnrejectedAnomalies_AndEnforcesRbac()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();

        // 401 & 403 checks
        (await _fx.AnonymousClient().PostAsync($"/api/v1/missions/{w.MissionInProgress}/media/{w.ImageInProgress}/mark-clean", null))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _fx.Client(w.InspectorAId, UserRoles.Inspector).PostAsync($"/api/v1/missions/{w.MissionInProgress}/media/{w.ImageInProgress}/mark-clean", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _fx.Client(w.ManagerAId, UserRoles.Manager).PostAsync($"/api/v1/missions/{w.MissionInProgress}/media/{w.ImageInProgress}/mark-clean", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _fx.Client(w.AnalystOtherId, UserRoles.Analyst).PostAsync($"/api/v1/missions/{w.MissionInProgress}/media/{w.ImageInProgress}/mark-clean", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Seed 1 anomaly InReview lên ImageSuspended -> mark-clean phải trả 409 MEDIA_HAS_UNREJECTED_ANOMALIES
        Guid anomalyId;
        await using (var db = _fx.CreateOpsContext())
        {
            var cat = await db.DefectCategories.FirstAsync();
            var anomaly = new DetectedAnomaly
            {
                MediaId = w.ImageSuspended,
                TowerId = w.TowerA,
                TargetAssetType = "Tower",
                CategoryId = cat.Id,
                BoundingBox = "{}",
                ConfidenceScore = 0.88,
                ValidationStatus = "InReview"
            };
            db.DetectedAnomalies.Add(anomaly);
            await db.SaveChangesAsync();
            anomalyId = anomaly.Id;
        }

        var analystClient = _fx.Client(w.AnalystAId, UserRoles.Analyst);
        var blockedResp = await analystClient.PostAsync($"/api/v1/missions/{w.MissionSuspended}/media/{w.ImageSuspended}/mark-clean", null);
        blockedResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await blockedResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be("MEDIA_HAS_UNREJECTED_ANOMALIES");

        // Chuyển anomaly sang Rejected -> mark-clean ở Suspended thành công
        await using (var db = _fx.CreateOpsContext())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "DetectedAnomalies" SET "ValidationStatus" = 'Rejected' WHERE "Id" = {anomalyId}
                """);
        }

        var suspendedClean = await analystClient.PostAsync($"/api/v1/missions/{w.MissionSuspended}/media/{w.ImageSuspended}/mark-clean", null);
        suspendedClean.StatusCode.Should().Be(HttpStatusCode.OK);
        var cleanData = (await suspendedClean.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        cleanData.GetProperty("reviewStatus").GetString().Should().Be("Clean");
        cleanData.GetProperty("reviewedById").GetGuid().Should().Be(w.AnalystAId);

        // Cho phép cả InProgress & Completed; chặn Cancelled (quyết định 7b)
        (await analystClient.PostAsync($"/api/v1/missions/{w.MissionInProgress}/media/{w.ImageInProgress}/mark-clean", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await analystClient.PostAsync($"/api/v1/missions/{w.MissionCompleted}/media/{w.ImageCompleted}/mark-clean", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var cancelledResp = await analystClient.PostAsync($"/api/v1/missions/{w.MissionCancelled}/media/{w.ImageCancelled}/mark-clean", null);
        cancelledResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await cancelledResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be("MISSION_CANCELLED");
    }

    [Fact]
    public async Task FR004_CapturedFrames_VideoParentOnly_ManualFrameSkippedNoFastApi_AndCancelledBlocked()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();
        var analystClient = _fx.Client(w.AnalystAId, UserRoles.Analyst);

        // Q4: Ảnh tĩnh không được dùng làm media cha để cắt frame
        var notVideoResp = await analystClient.PostAsync(
            $"/api/v1/missions/{w.MissionInProgress}/media/{w.ImageInProgress}/captured-frames",
            BuildFrameForm(4.2));
        notVideoResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await notVideoResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be("PARENT_MEDIA_NOT_VIDEO");

        // Video thuộc mission khác -> 404
        (await analystClient.PostAsync(
            $"/api/v1/missions/{w.MissionInProgress}/media/{w.VideoOtherMission}/captured-frames",
            BuildFrameForm(4.2))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Video hợp lệ -> 201 Created, AiProcessingStatus = Skipped, không tạo AIAnalysisRun
        var okResp = await analystClient.PostAsync(
            $"/api/v1/missions/{w.MissionInProgress}/media/{w.VideoInProgress}/captured-frames",
            BuildFrameForm(15.25));
        okResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var frame = (await okResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var frameId = frame.GetProperty("id").GetGuid();
        frame.GetProperty("source").GetString().Should().Be("ManualFrame");
        frame.GetProperty("parentMediaId").GetGuid().Should().Be(w.VideoInProgress);
        frame.GetProperty("timestampSeconds").GetDouble().Should().BeApproximately(15.25, 0.001);
        frame.GetProperty("aiProcessingStatus").GetString().Should().Be("Skipped");
        frame.GetProperty("reviewStatus").GetString().Should().Be("Pending");

        await using var db = _fx.CreateOpsContext();
        (await db.AIAnalysisRuns.CountAsync(r => r.MediaId == frameId)).Should().Be(0);
    }

    [Fact]
    public async Task FR005_ManualAnomalies_CreatesConfirmedAndOpenTicket_BlocksCleanMediaAndCancelled()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();
        var analystClient = _fx.Client(w.AnalystAId, UserRoles.Analyst);

        // 1. Cắt frame từ Video rồi tạo lỗi Manual với mã OTHER gắn Span -> chốt thẳng "Confirmed" & sinh MaintenanceTicket Open
        var frameResp = await analystClient.PostAsync(
            $"/api/v1/missions/{w.MissionInProgress}/media/{w.VideoInProgress}/captured-frames",
            BuildFrameForm(22.5));
        frameResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var frameId = (await frameResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetGuid();

        var manualResp = await analystClient.PostAsJsonAsync(
            $"/api/v1/missions/{w.MissionInProgress}/media/{frameId}/manual-anomalies",
            new
            {
                targetAssetType = "Span",
                spanId = w.SpanA,
                categoryCode = "OTHER",
                severity = "Emergency",
                description = "Vat la mac tren day dan tai vi tri giua khoang cot"
            });
        manualResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await manualResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var anomalyId = created.GetProperty("id").GetGuid();
        var ticketId = Guid.Parse(created.GetProperty("maintenanceTaskId").GetString()!);
        created.GetProperty("validationStatus").GetString().Should().Be("Confirmed");
        created.GetProperty("targetAssetType").GetString().Should().Be("Span");
        created.GetProperty("spanId").GetGuid().Should().Be(w.SpanA);

        await using (var db = _fx.CreateOpsContext())
        {
            var ticket = await db.MaintenanceTickets.SingleAsync(t => t.Id == ticketId);
            ticket.Status.Should().Be(TicketStatus.Open);
            ticket.TechnicianId.Should().BeNull();
            ticket.MissionId.Should().Be(w.MissionInProgress);
            ticket.ProjectId.Should().Be(w.ProjectA);
            (await db.DetectedAnomalies.SingleAsync(a => a.Id == anomalyId)).AnalysisRunId.Should().BeNull();
        }

        // 2. Q3: Đánh dấu Clean rồi tạo manual anomaly -> 409 MEDIA_LOCKED_CLEAN
        (await analystClient.PostAsync($"/api/v1/missions/{w.MissionCompleted}/media/{w.ImageCompleted}/mark-clean", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var lockedResp = await analystClient.PostAsJsonAsync(
            $"/api/v1/missions/{w.MissionCompleted}/media/{w.ImageCompleted}/manual-anomalies",
            new
            {
                targetAssetType = "Tower",
                towerId = w.TowerA,
                categoryCode = "OTHER",
                severity = "Normal",
                description = "Thu tao loi sau khi da xac nhan sach"
            });
        lockedResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await lockedResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString()
            .Should().Be("MEDIA_LOCKED_CLEAN");

        // 3. Mission Cancelled -> 409 MISSION_CANCELLED
        (await analystClient.PostAsJsonAsync(
            $"/api/v1/missions/{w.MissionCancelled}/media/{w.ImageCancelled}/manual-anomalies",
            new
            {
                targetAssetType = "Tower",
                towerId = w.TowerA,
                categoryCode = "OTHER",
                severity = "Normal",
                description = "Khong cho tao loi khi mission da huy"
            })).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }
}

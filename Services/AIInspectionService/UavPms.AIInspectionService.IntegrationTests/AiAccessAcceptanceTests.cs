using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.AIInspectionService.IntegrationTests;

/// <summary>
/// BE-REQ-005 Slice A — Gate 5 qua HTTP + JWT thật và PostgreSQL thật (AC-AI02/03/04/05/07/08/09/10).
/// Mỗi test dựng một "thế giới" dữ liệu riêng (id ngẫu nhiên) trên DB dùng chung của collection; danh sách chỉ so trên id của thế giới đó.
/// </summary>
[Collection(AiPostgresCollection.Name)]
public sealed class AiAccessAcceptanceTests
{
    private const string AnomaliesUrl = "/api/v1/anomalies";
    private readonly AiPostgresApiFixture _fx;

    public AiAccessAcceptanceTests(AiPostgresApiFixture fx) => _fx = fx;

    /// <summary>
    /// Vùng A, vùng B, vùng cha P có vùng con C. Nhiệm vụ A (vùng A, defect không gắn cột), nhiệm vụ B (vùng B, defect gắn cột của vùng A),
    /// nhiệm vụ C (vùng con C). Người dùng ứng với từng ca phân quyền.
    /// </summary>
    private sealed class World
    {
        public Guid RegionA, RegionB, RegionParent, RegionChild;
        public Guid MissionA, MissionB, MissionC, MediaA;
        public Guid AnomalyA, AnomalyBWithTowerA, AnomalyC;
        public Guid Admin, ManagerA, ManagerB, ManagerParentOnly, CreatorWithoutRegion;
        public Guid AnalystAssigned, AnalystAssignedNoRegion, AnalystRegionOnly, InspectorAssigned, TechnicianAssigned;
        public Guid TechnicianAssignedAsAnalyst, ManagerAnalyst;
        public IReadOnlyList<Guid> AllAnomalies => new[] { AnomalyA, AnomalyBWithTowerA, AnomalyC };
    }

    private async Task<World> SeedWorldAsync()
    {
        var w = new World();
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using var db = _fx.CreateOpsContext();

        Region NewRegion(string code, Guid? parentId = null) => new() { Code = $"{code}-{tag}", Name = $"{code} {tag}", Type = "Province", ParentId = parentId };
        var regionA = NewRegion("A");
        var regionB = NewRegion("B");
        var regionParent = NewRegion("P");
        db.Regions.AddRange(regionA, regionB, regionParent);
        await db.SaveChangesAsync();
        var regionChild = NewRegion("C", regionParent.Id);
        db.Regions.Add(regionChild);
        var towerA = new Tower { RegionId = regionA.Id, TowerCode = $"TA-{tag}", Geom = new Point(105.85, 21.03) { SRID = 4326 } };
        db.Towers.Add(towerA);
        (w.RegionA, w.RegionB, w.RegionParent, w.RegionChild) = (regionA.Id, regionB.Id, regionParent.Id, regionChild.Id);

        await db.SaveChangesAsync();

        // Bảng Users có PasswordHash (IdentityService quản) mà entity User của OperationsService không map, nên chèn bằng SQL.
        var users = new Dictionary<string, Guid>();
        foreach (var name in new[] { "Admin", "ManagerA", "ManagerB", "ManagerP", "Creator", "AnAssigned", "AnNoRegion", "AnRegion", "Insp", "Tech", "TechAsAn", "MgrAn" })
        {
            var userId = Guid.NewGuid();
            var email = $"{name.ToLowerInvariant()}-{tag}@gate5.test";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Users" ("Id", "FullName", "Email", "Phone", "Status", "IsEmailVerified", "PasswordHash", "CreatedAt", "IsDeleted")
                VALUES ({userId}, {name + " " + tag}, {email}, '', 'Active', true, 'x', now(), false)
                """);
            users[name] = userId;
        }

        void Grant(string user, Guid regionId) => db.UserGeographicScopes.Add(new UserGeographicScope { UserId = users[user], RegionId = regionId });
        Grant("ManagerA", regionA.Id);
        Grant("ManagerB", regionB.Id);
        Grant("ManagerP", regionParent.Id);
        Grant("AnAssigned", regionA.Id);
        Grant("AnRegion", regionA.Id);
        Grant("Insp", regionA.Id);
        Grant("Tech", regionA.Id);
        Grant("TechAsAn", regionA.Id);
        Grant("MgrAn", regionA.Id);

        var category = new DefectCategory { CategoryCode = $"G5-{tag}", CategoryName = "Gate5", Description = string.Empty, SeverityWeight = 1, IsEmergencyClass = false };
        db.DefectCategories.Add(category);
        await db.SaveChangesAsync();

        Mission NewMission(string code, Guid regionId) => new()
        {
            Id = Guid.NewGuid(), MissionCode = $"MS-{code}-{tag}", Title = code, ManagerId = users["Creator"], RegionId = regionId, Status = MissionStatus.InProgress
        };
        var missionA = NewMission("A", regionA.Id);
        var missionB = NewMission("B", regionB.Id);
        var missionC = NewMission("C", regionChild.Id);
        db.Missions.AddRange(missionA, missionB, missionC);

        void Assign(string user, Mission mission, string role) => db.MissionAssignments.Add(new MissionAssignment
        {
            MissionId = mission.Id, UserId = users[user], AssignmentRole = role, Status = MissionAssignmentStatus.Active,
            AssignedById = users["Creator"]
        });
        Assign("AnAssigned", missionA, MissionAssignment.AnalystRole);
        Assign("AnNoRegion", missionA, MissionAssignment.AnalystRole);
        Assign("Insp", missionA, MissionAssignment.InspectorRole);
        Assign("Tech", missionA, MissionAssignment.TechnicianRole);
        Assign("TechAsAn", missionA, MissionAssignment.AnalystRole);

        (Guid MediaId, Guid AnomalyId) AddDefect(Mission mission, Guid? towerId)
        {
            var media = new InspectionMedia
            {
                Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = towerId, MediaType = "Image", FileUrl = $"uav-media/{tag}-{mission.Title}.jpg",
                ValidationStatus = "Pending", CapturedAt = DateTime.UtcNow
            };
            var anomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = category.Id, TowerId = towerId, BoundingBox = "{}", ConfidenceScore = 0.9,
                ValidationStatus = "Pending", AnalystNotes = string.Empty
            };
            db.AddRange(media, anomaly);
            return (media.Id, anomaly.Id);
        }
        (w.MediaA, w.AnomalyA) = AddDefect(missionA, towerId: null);
        (_, w.AnomalyBWithTowerA) = AddDefect(missionB, towerA.Id);
        (_, w.AnomalyC) = AddDefect(missionC, towerId: null);
        await db.SaveChangesAsync();

        (w.MissionA, w.MissionB, w.MissionC) = (missionA.Id, missionB.Id, missionC.Id);
        (w.Admin, w.ManagerA, w.ManagerB, w.ManagerParentOnly, w.CreatorWithoutRegion) =
            (users["Admin"], users["ManagerA"], users["ManagerB"], users["ManagerP"], users["Creator"]);
        (w.AnalystAssigned, w.AnalystAssignedNoRegion, w.AnalystRegionOnly, w.InspectorAssigned, w.TechnicianAssigned) =
            (users["AnAssigned"], users["AnNoRegion"], users["AnRegion"], users["Insp"], users["Tech"]);
        (w.TechnicianAssignedAsAnalyst, w.ManagerAnalyst) = (users["TechAsAn"], users["MgrAn"]);
        return w;
    }

    private static async Task<IReadOnlyList<Guid>> ListIdsAsync(HttpClient client, World w)
    {
        var response = await client.GetAsync($"{AnomaliesUrl}?pageSize=1000");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
            .Select(item => Guid.Parse(item.GetProperty("id").GetString()!))
            .Where(w.AllAnomalies.Contains)
            .ToList();
    }

    private static async Task<HttpStatusCode> DetailStatusAsync(HttpClient client, Guid anomalyId) =>
        (await client.GetAsync($"{AnomaliesUrl}/{anomalyId}")).StatusCode;

    /// <summary>AC-AI08: danh sách và chi tiết cho cùng một người gọi phải ra đúng một tập id được phép.</summary>
    private async Task AssertListAndDetailAsync(World w, Guid userId, string[] roles, params Guid[] expected)
    {
        var client = _fx.Client(userId, roles);
        (await ListIdsAsync(client, w)).Should().BeEquivalentTo(expected, $"list of {string.Join('+', roles)}");
        foreach (var anomalyId in w.AllAnomalies)
        {
            var expectedStatus = expected.Contains(anomalyId) ? HttpStatusCode.OK : HttpStatusCode.NotFound;
            (await DetailStatusAsync(client, anomalyId)).Should().Be(expectedStatus, $"detail {anomalyId} of {string.Join('+', roles)}");
        }
    }

    [Fact]
    public async Task AdminAndManager_ListAndDetail_FollowExplicitRegionOnly()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();

        // AC-AI01: Admin không cần vùng hay assignment.
        await AssertListAndDetailAsync(w, w.Admin, new[] { UserRoles.SystemAdmin }, w.AnomalyA, w.AnomalyBWithTowerA, w.AnomalyC);
        // AC-AI02 + AC-AI07: Manager A thấy nhiệm vụ A của người khác tạo; nhiệm vụ B dù trỏ tới cột vùng A vẫn bị chặn.
        await AssertListAndDetailAsync(w, w.ManagerA, new[] { UserRoles.Manager }, w.AnomalyA);
        await AssertListAndDetailAsync(w, w.ManagerB, new[] { UserRoles.Manager }, w.AnomalyBWithTowerA);
        // AC-AI02: người tạo nhiệm vụ mà không được gán vùng thì không thấy.
        await AssertListAndDetailAsync(w, w.CreatorWithoutRegion, new[] { UserRoles.Manager });
        // AC-AI03: chỉ có vùng cha thì không thấy nhiệm vụ ở vùng con.
        await AssertListAndDetailAsync(w, w.ManagerParentOnly, new[] { UserRoles.Manager });
    }

    [Fact]
    public async Task FR004_FieldRoles_ReadViaMatchingAssignmentOrExplicitRegion()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();

        // AC-AI04: đủ assignment khớp role + vùng của nhiệm vụ.
        await AssertListAndDetailAsync(w, w.AnalystAssigned, new[] { UserRoles.Analyst }, w.AnomalyA);
        await AssertListAndDetailAsync(w, w.AnalystAssignedNoRegion, new[] { UserRoles.Analyst }, w.AnomalyA);
        await AssertListAndDetailAsync(w, w.AnalystRegionOnly, new[] { UserRoles.Analyst }, w.AnomalyA);
        // AC-AI06: Manager+Analyst thấy theo vùng nhờ role Manager.
        await AssertListAndDetailAsync(w, w.ManagerAnalyst, new[] { UserRoles.Manager, UserRoles.Analyst }, w.AnomalyA);

        await AssertListAndDetailAsync(w, w.InspectorAssigned, new[] { UserRoles.Inspector }, w.AnomalyA);
        await AssertListAndDetailAsync(w, w.TechnicianAssigned, new[] { UserRoles.Technician }, w.AnomalyA);
        await AssertListAndDetailAsync(w, w.TechnicianAssignedAsAnalyst, new[] { UserRoles.Technician }, w.AnomalyA);
        await AssertListAndDetailAsync(w, w.AnalystAssignedNoRegion, new[] { UserRoles.Technician });
    }

    [Fact]
    public async Task ReviewAndRetry_DeniedWithoutAnalystAssignment_AndNothingIsWritten()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();
        var review = new { status = "Confirmed", analystNotes = "gate5" };

        // AC-AI05/AC-AI10: Analyst có vùng nhưng không được giao -> 403 đúng envelope, defect không đổi.
        var regionAnalyst = _fx.Client(w.AnalystRegionOnly, UserRoles.Analyst);
        var denied = await regionAnalyst.PutAsJsonAsync($"{AnomaliesUrl}/{w.AnomalyA}/validate", review);
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using (var body = JsonDocument.Parse(await denied.Content.ReadAsStringAsync()))
        {
            body.RootElement.GetProperty("success").GetBoolean().Should().BeFalse();
            body.RootElement.GetProperty("errorCode").GetString().Should().Be("FORBIDDEN");
        }

        // AC-AI05: Inspector được giao không được duyệt (attribute AdminAnalyst).
        var inspectorReview = await _fx.Client(w.InspectorAssigned, UserRoles.Inspector).PutAsJsonAsync($"{AnomaliesUrl}/{w.AnomalyA}/validate", review);
        inspectorReview.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // AC-AI05/BD-11: chạy lại AI — Manager bị chặn ở role, Analyst không được giao bị chặn ở policy.
        var retryUrl = $"/api/v1/missions/{w.MissionA}/ai-analysis/from-media/{w.MediaA}";
        (await _fx.Client(w.ManagerA, UserRoles.Manager).PostAsync(retryUrl, null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await regionAnalyst.PostAsync(retryUrl, null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await using var db = _fx.CreateOpsContext();
        (await db.DetectedAnomalies.AsNoTracking().SingleAsync(a => a.Id == w.AnomalyA)).ValidationStatus.Should().Be("Pending");
        (await db.AIAnalysisRuns.AsNoTracking().CountAsync(r => r.MediaId == w.MediaA)).Should().Be(0);
    }

    [Fact]
    public async Task FR004_FR005_RevokingEitherGrantDeniesWrite_RevokingBothDeniesRead()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();
        var analyst = _fx.Client(w.AnalystAssigned, UserRoles.Analyst);
        (await DetailStatusAsync(analyst, w.AnomalyA)).Should().Be(HttpStatusCode.OK);

        var retryUrl = $"/api/v1/missions/{w.MissionA}/ai-analysis/from-media/{w.MediaA}";
        await using (var db = _fx.CreateOpsContext())
        {
            var scope = await db.UserGeographicScopes.SingleAsync(s => s.UserId == w.AnalystAssigned);
            db.UserGeographicScopes.Remove(scope);
            await db.SaveChangesAsync();
        }
        (await DetailStatusAsync(analyst, w.AnomalyA)).Should().Be(HttpStatusCode.OK);
        (await analyst.PostAsync(retryUrl, null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Cấp lại vùng, thu hồi phân công: quyền đọc dựa vào vùng.
        await using (var db = _fx.CreateOpsContext())
        {
            db.UserGeographicScopes.Add(new UserGeographicScope { UserId = w.AnalystAssigned, RegionId = w.RegionA });
            var assignment = await db.MissionAssignments.SingleAsync(a => a.UserId == w.AnalystAssigned && a.MissionId == w.MissionA);
            assignment.Status = MissionAssignmentStatus.Revoked;
            await db.SaveChangesAsync();
        }
        (await DetailStatusAsync(analyst, w.AnomalyA)).Should().Be(HttpStatusCode.OK);
        (await DetailStatusAsync(_fx.Client(w.AnalystAssigned, UserRoles.Inspector), w.AnomalyA)).Should().Be(HttpStatusCode.OK);
        (await analyst.PostAsync(retryUrl, null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await using (var db = _fx.CreateOpsContext())
        {
            var scope = await db.UserGeographicScopes.SingleAsync(s => s.UserId == w.AnalystAssigned);
            db.UserGeographicScopes.Remove(scope);
            await db.SaveChangesAsync();
        }
        (await DetailStatusAsync(analyst, w.AnomalyA)).Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task MissingOrInvalidJwt_Returns401()
    {
        if (!_fx.Available) return;
        var w = await SeedWorldAsync();

        // AC-AI10: không có token / token ký sai khóa -> 401, không trả dữ liệu.
        (await _fx.AnonymousClient().GetAsync($"{AnomaliesUrl}/{w.AnomalyA}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var forged = _fx.AnonymousClient();
        forged.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", AiPostgresApiFixture.Token(w.Admin, "wrong-signing-key-0123456789-abcdef-0000", UserRoles.SystemAdmin));
        (await forged.GetAsync(AnomaliesUrl)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}

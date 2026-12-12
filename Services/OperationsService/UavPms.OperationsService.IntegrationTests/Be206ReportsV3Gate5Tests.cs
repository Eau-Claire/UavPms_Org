using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class Be206ReportsV3Gate5Tests(PostgresFixture pg)
{
    private const string Reports = "/api/v1/reports";

    [Fact]
    public async Task OnlyAdminAndScopedManagerCanAccessReports()
    {
        Assert.True(pg.Available);
        var world = await MissionWorld.CreateAsync(pg);
        var outsider = await world.AddUserAsync(UserRoles.Manager, inScope: false);
        var adminId = await world.AddUserAsync(UserRoles.SystemAdmin, inScope: false);
        var parentOnly = await world.AddUserAsync(UserRoles.Manager, inScope: false);
        var parent = new Region { Code = $"PAD-{world.Tag}", Name = "Parent", Type = "Province" };
        var legacy = new Report { Code = $"LEG-{world.Tag}", Title = "Historical report", RegionId = world.RegionId };
        await using (var db = pg.CreateContext())
        {
            db.Regions.Add(parent);
            db.Reports.Add(legacy);
            await db.SaveChangesAsync();
            await db.Regions.Where(r => r.Id == world.RegionId).ExecuteUpdateAsync(s => s.SetProperty(r => r.ParentId, parent.Id));
            db.UserGeographicScopes.Add(new UserGeographicScope { UserId = parentOnly, RegionId = parent.Id });
            await db.SaveChangesAsync();
        }
        using var factory = new ApiFactory(pg.ConnectionString);
        using var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Reports)).StatusCode);
        foreach (var role in new[] { UserRoles.Inspector, UserRoles.Analyst, UserRoles.Technician })
        {
            using var denied = Client(factory, await world.AddUserAsync(role), role);
            await AssertForbiddenActionsAsync(denied, legacy.Id);
        }
        using var inScope = Client(factory, world.ManagerId, UserRoles.Manager, UserRoles.Analyst);
        using var noScope = Client(factory, outsider, UserRoles.Manager);
        using var parentScope = Client(factory, parentOnly, UserRoles.Manager);
        using var admin = Client(factory, adminId, UserRoles.SystemAdmin);
        Assert.Equal(HttpStatusCode.OK, (await inScope.GetAsync($"{Reports}/{legacy.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{Reports}/{legacy.Id}")).StatusCode);
        foreach (var denied in new[] { noScope, parentScope })
        {
            Assert.Equal(HttpStatusCode.OK, (await denied.GetAsync(Reports)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await denied.GetAsync($"{Reports}/statistics")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await denied.GetAsync($"{Reports}/{legacy.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await denied.GetAsync($"{Reports}/{legacy.Id}/download")).StatusCode);
        }
        var invalidLegacyCreate = await inScope.PostAsJsonAsync(Reports, new { type = "defect", title = "Legacy", regionId = world.RegionId });
        Assert.Equal(HttpStatusCode.BadRequest, invalidLegacyCreate.StatusCode);
    }

    [Fact]
    public async Task MissionCompletionFreezesV1AndFirstPdfIsImmutableAfterRestart()
    {
        Assert.True(pg.Available);
        var world = await MissionWorld.CreateAsync(pg);
        var inspector = await world.AddUserAsync(UserRoles.Inspector);
        var outsider = await world.AddUserAsync(UserRoles.Manager, inScope: false);
        var original = "Nhiệm vụ kiểm tra hành lang";
        var mission = new Mission
        {
            MissionCode = $"MS-{world.Tag}", Title = original, ManagerId = world.ManagerId, RegionId = world.RegionId,
            Status = MissionStatus.InProgress, StartedAt = DateTime.UtcNow.AddHours(-1),
            PlannedStart = DateTime.UtcNow.AddHours(-2), PlannedEnd = DateTime.UtcNow.AddHours(2)
        };
        await using (var db = pg.CreateContext())
        {
            db.Missions.Add(mission);
            await db.SaveChangesAsync();
            db.MissionAssignments.Add(new MissionAssignment
            {
                MissionId = mission.Id, UserId = inspector, AssignmentRole = MissionAssignment.InspectorRole,
                Status = MissionAssignmentStatus.Active, ResponseStatus = MissionAssignmentResponse.Accepted, AssignedById = world.ManagerId
            });
            db.MissionTargets.Add(new MissionTarget { MissionId = mission.Id, TowerId = world.TowerIds[0], Sequence = 1,
                InspectionStatus = MissionTargetInspectionStatus.Inspected });
            await db.SaveChangesAsync();
        }
        await world.AddCompletedMediaAsync(mission.Id);

        using var factory = new ApiFactory(pg.ConnectionString);
        using var member = Client(factory, inspector, UserRoles.Inspector);
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);
        using var outside = Client(factory, outsider, UserRoles.Manager);
        Assert.Empty(await SourceReportsAsync(manager, mission.Id));
        Assert.Equal(HttpStatusCode.OK, (await member.PostAsync($"/api/v1/missions/{mission.Id}/complete", null)).StatusCode);
        var first = Assert.Single(await SourceReportsAsync(manager, mission.Id));
        AssertMetadata(first, "missionaudit", 1, false);
        var reportId = first.GetProperty("id").GetGuid();
        await using var dbRead = pg.CreateContext();
        var initialJson = await dbRead.Reports.Where(r => r.Id == reportId).Select(r => r.Snapshot).SingleAsync();
        Assert.Contains(original, Decoded(initialJson));
        var unpublished = await manager.GetAsync($"{Reports}/{reportId}/download?format=pdf");
        Assert.Equal(HttpStatusCode.Conflict, unpublished.StatusCode);
        Assert.Equal("REPORT_PDF_NOT_GENERATED", (await unpublished.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsync($"{Reports}/{reportId}/generate?format=xlsx", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.DeleteAsync($"{Reports}/{reportId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outside.GetAsync($"{Reports}/{reportId}/download?format=pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outside.PostAsJsonAsync(Reports, new { type = "MissionAudit", missionId = mission.Id })).StatusCode);

        var firstPdf = await PdfAsync(await manager.PostAsync($"{Reports}/{reportId}/generate?format=pdf", null));
        await dbRead.Missions.Where(m => m.Id == mission.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Title, "Tên dữ liệu sau lần phát hành"));
        using var restarted = new ApiFactory(pg.ConnectionString);
        using var download = Client(restarted, world.ManagerId, UserRoles.Manager);
        Assert.Equal(firstPdf, await PdfAsync(await download.GetAsync($"{Reports}/{reportId}/download?format=pdf")));
        Assert.Equal(firstPdf, await PdfAsync(await download.PostAsync($"{Reports}/{reportId}/generate?format=pdf", null)));
        Assert.Equal(initialJson, await dbRead.Reports.Where(r => r.Id == reportId).Select(r => r.Snapshot).SingleAsync());
        var another = await download.PostAsJsonAsync(Reports, new { type = "MissionAudit", missionId = mission.Id });
        Assert.Equal(HttpStatusCode.Created, another.StatusCode);
        var versions = await SourceReportsAsync(download, mission.Id);
        Assert.Equal(2, versions.Length);
        var second = Assert.Single(versions.Where(r => r.GetProperty("version").GetInt32() == 2));
        Assert.NotEqual(reportId, second.GetProperty("id").GetGuid());
        Assert.Equal(firstPdf, await PdfAsync(await download.GetAsync($"{Reports}/{reportId}/download?format=pdf")));
        await dbRead.UserGeographicScopes.Where(s => s.UserId == world.ManagerId && s.RegionId == world.RegionId).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await download.GetAsync($"{Reports}/{reportId}/download?format=pdf")).StatusCode);
    }

    [Fact]
    public async Task CloseStandaloneTicketFreezesOnlyOneOfficialReportIncludingProof()
    {
        Assert.True(pg.Available);
        var world = await MissionWorld.CreateAsync(pg);
        var technician = await world.AddUserAsync(UserRoles.Technician);
        var notes = "Đã nghiệm thu ảnh trước và sau khi bảo trì";
        var cause = "Mối nối bị lỏng";
        Guid ticketId;
        await using (var db = pg.CreateContext())
        {
            var category = await db.DefectCategories.SingleAsync(c => c.CategoryCode == "BIRD_NEST");
            var defect = new DetectedAnomaly { CategoryId = category.Id, TowerId = world.TowerIds[0], TargetAssetType = "Tower",
                ValidationStatus = DetectedAnomaly.StatusConfirmed, BoundingBox = "{}", ImageUrl = "uav-media/defect.jpg" };
            db.DetectedAnomalies.Add(defect);
            await db.SaveChangesAsync();
            var ticket = new MaintenanceTicket
            {
                TicketCode = $"BT-{world.Tag}", AnomalyId = defect.Id, ManagerId = world.ManagerId,
                TechnicianId = technician, Status = TicketStatus.PendingVerification, RootCause = cause,
                CorrectiveAction = "Siết lại đầu nối", ExecutionMethod = "PowerCut",
                StartedAt = DateTime.UtcNow.AddHours(-1), ActualCompletedAt = DateTime.UtcNow
            };
            db.MaintenanceTickets.Add(ticket);
            await db.SaveChangesAsync();
            db.MaintenanceProofs.AddRange(new[] { MaintenanceProof.ProofTypeBefore, MaintenanceProof.ProofTypeAfter }
                .Select(type => new MaintenanceProof { TicketId = ticket.Id, UploadedBy = technician, ProofType = type,
                    FileUrl = $"uav-media/isolated-{type}.jpg" }));
            await db.SaveChangesAsync();
            ticketId = ticket.Id;
        }
        using var factory = new ApiFactory(pg.ConnectionString);
        using var manager = Client(factory, world.ManagerId, UserRoles.Manager);
        Assert.Empty(await SourceReportsAsync(manager, ticketId));
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"/api/v1/maintenance/tickets/{ticketId}/close",
            new { verificationNotes = notes })).StatusCode);
        var report = Assert.Single(await SourceReportsAsync(manager, ticketId));
        AssertMetadata(report, "closedticket", 1, false);
        var reportId = report.GetProperty("id").GetGuid();
        await using var dbRead = pg.CreateContext();
        var frozen = Decoded(await dbRead.Reports.Where(r => r.Id == reportId).Select(r => r.Snapshot).SingleAsync());
        Assert.Contains(cause, frozen);
        Assert.Contains(notes, frozen);
        Assert.Contains("Before", frozen);
        Assert.Contains("After", frozen);
        await PdfAsync(await manager.PostAsync($"{Reports}/{reportId}/generate?format=pdf", null));
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync(Reports, new { type = "ClosedTicket", ticketId })).StatusCode);
        Assert.Single(await SourceReportsAsync(manager, ticketId));
    }

    [Fact]
    public async Task FreshSchemaDropsOnlyRetiredTablesAndKeepsReportAndIncidentSchema()
    {
        Assert.True(pg.Available);
        await using var db = pg.CreateContext();
        // BE-REQ-226 FR-009: DroneTelemetry, InspectionProjectTowers, MissionSpans đã bỏ.
        foreach (var table in new[] { "EmergencyAlerts", "AlertEscalations", "InspectionSchedules", "DroneTelemetry", "InspectionProjectTowers", "MissionSpans" })
            Assert.False(await TableExistsAsync(db, table), $"Retired table {table} is still present.");
        foreach (var table in new[] { "IncidentReports", "Reports", "MaterialLogs" })
            Assert.True(await TableExistsAsync(db, table), $"Unrelated table {table} must not be dropped.");
    }

    private static async Task AssertForbiddenActionsAsync(HttpClient client, Guid id)
    {
        var routes = new (HttpMethod method, string route)[]
        {
            (HttpMethod.Get, Reports), (HttpMethod.Get, $"{Reports}/statistics"), (HttpMethod.Get, $"{Reports}/{id}"),
            (HttpMethod.Post, Reports), (HttpMethod.Put, $"{Reports}/{id}"), (HttpMethod.Delete, $"{Reports}/{id}"),
            (HttpMethod.Put, $"{Reports}/{id}/submit"), (HttpMethod.Put, $"{Reports}/{id}/approve"),
            (HttpMethod.Put, $"{Reports}/{id}/reject"), (HttpMethod.Post, $"{Reports}/{id}/generate"),
            (HttpMethod.Get, $"{Reports}/{id}/download")
        };
        foreach (var (method, route) in routes)
        {
            using var request = new HttpRequestMessage(method, route);
            using var response = await client.SendAsync(request);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {route}: expected 403, got {(int)response.StatusCode}.");
        }
    }

    private static async Task<JsonElement[]> SourceReportsAsync(HttpClient client, Guid source)
    {
        using var response = await client.GetAsync($"{Reports}?page=1&pageSize=100");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var items = data.ValueKind == JsonValueKind.Array ? data : data.GetProperty("items");
        return items.EnumerateArray().Where(item => item.TryGetProperty("sourceId", out var sid)
            && sid.ValueKind == JsonValueKind.String && sid.TryGetGuid(out var id) && id == source).ToArray();
    }

    private static void AssertMetadata(JsonElement report, string type, int version, bool pdfReady)
    {
        Assert.Equal(type, report.GetProperty("type").GetString());
        Assert.Equal(version, report.GetProperty("version").GetInt32());
        Assert.Equal(pdfReady, report.GetProperty("pdfReady").GetBoolean());
    }

    private static string Decoded(string? json)
    {
        Assert.False(string.IsNullOrWhiteSpace(json));
        return System.Text.RegularExpressions.Regex.Unescape(json!);
    }

    private static async Task<string> PdfAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.True(bytes.AsSpan().StartsWith("%PDF-"u8));
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        }
    }

    private static async Task<bool> TableExistsAsync(Infrastructure.Persistence.ApplicationDbContext db, string table)
    {
        return await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = {table}) AS "Value"
            """).SingleAsync();
    }

    private static HttpClient Client(ApiFactory factory, Guid user, params string[] roles)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Be101World.Token(user, roles));
        return client;
    }

    private sealed class ApiFactory(string connection) : WebApplicationFactory<DronesController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connection,
                ["Jwt:SecretKey"] = Be101ApiFactory.JwtSecret,
                ["Jwt:Issuer"] = Be101ApiFactory.JwtIssuer,
                ["Jwt:Audience"] = Be101ApiFactory.JwtAudience,
                ["RunMigrations"] = "false",
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }
}
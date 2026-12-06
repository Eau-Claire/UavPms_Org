using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Domain.Entities;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.AIInspectionService.IntegrationTests;

/// <summary>
/// Regression tests cho BE-REQ-203 JUDGE B-02:
/// Kiểm tra vùng/tồn tại/active của tài sản đích trên PUT /anomalies/{id}/tower và PUT /anomalies/{id}/validate,
/// đồng thời đảm bảo MaintenanceTicket.ManagerId dùng Manager vùng của tài sản mới sau khi gắn/đổi trên validate.
/// </summary>
[Collection(AiPostgresCollection.Name)]
public sealed class Be203JudgeFixRegressionTests
{
    private readonly AiPostgresApiFixture _fx;

    public Be203JudgeFixRegressionTests(AiPostgresApiFixture fx) => _fx = fx;

    private static byte[] ValidJpegBytes() =>
        new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0xFF, 0xD9 };

    [Fact]
    public async Task PutAnomalyTowerAndValidate_EnforceAssetExistenceActiveScope_AndFreshManagerId()
    {
        if (!_fx.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        Guid regionAId, regionBId;
        Guid towerAId, towerAInactiveId, towerBId, spanBId;
        Guid inspectorAId, analystAId, analystABId, managerAId, managerBId;

        await using (var db = _fx.CreateOpsContext())
        {
            var rA = new Region { Code = $"JA-{tag}", Name = "Region JA", Type = "Province" };
            var rB = new Region { Code = $"JB-{tag}", Name = "Region JB", Type = "Province" };
            db.Regions.AddRange(rA, rB);
            await db.SaveChangesAsync();
            regionAId = rA.Id;
            regionBId = rB.Id;

            var lineA = new TransmissionLine { RegionId = rA.Id, LineCode = $"JLA-{tag}", Name = "Line JA", VoltageKv = 110, IsActive = true };
            var lineB = new TransmissionLine { RegionId = rB.Id, LineCode = $"JLB-{tag}", Name = "Line JB", VoltageKv = 110, IsActive = true };
            db.TransmissionLines.AddRange(lineA, lineB);
            await db.SaveChangesAsync();

            var tA = new Tower { RegionId = rA.Id, TransmissionLineId = lineA.Id, SequenceOrder = 1, TowerCode = $"JTA-{tag}", IsActive = true, Geom = new Point(106.70, 10.77) { SRID = 4326 } };
            var tAInactive = new Tower { RegionId = rA.Id, TransmissionLineId = lineA.Id, SequenceOrder = 2, TowerCode = $"JTAI-{tag}", IsActive = false, Geom = new Point(106.71, 10.78) { SRID = 4326 } };
            var tB1 = new Tower { RegionId = rB.Id, TransmissionLineId = lineB.Id, SequenceOrder = 1, TowerCode = $"JTB1-{tag}", IsActive = true, Geom = new Point(106.80, 10.80) { SRID = 4326 } };
            var tB2 = new Tower { RegionId = rB.Id, TransmissionLineId = lineB.Id, SequenceOrder = 2, TowerCode = $"JTB2-{tag}", IsActive = true, Geom = new Point(106.81, 10.81) { SRID = 4326 } };
            db.Towers.AddRange(tA, tAInactive, tB1, tB2);
            await db.SaveChangesAsync();

            var sB = new Span
            {
                TransmissionLineId = lineB.Id,
                FromTowerId = tB1.Id,
                ToTowerId = tB2.Id,
                SpanCode = $"{lineB.LineCode}:{tB1.TowerCode}-{tB2.TowerCode}",
                SequenceOrder = 1,
                Geom = new LineString(new[] { new Coordinate(106.80, 10.80), new Coordinate(106.81, 10.81) }) { SRID = 4326 },
                LengthMeters = 1200,
                IsActive = true
            };
            db.Spans.Add(sB);

            foreach (var roleName in new[] { UserRoles.Manager, UserRoles.Inspector, UserRoles.Analyst })
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "Roles" ("RoleName", "Description")
                    VALUES ({roleName}, {roleName})
                    ON CONFLICT ("RoleName") DO NOTHING
                    """);
            }

            async Task<Guid> SeedUserAsync(string key, string role, params Guid[] regionIds)
            {
                var userId = Guid.NewGuid();
                var email = $"{key}-{tag}@judge203.test";
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "Users" ("Id", "FullName", "Email", "Phone", "Status", "IsEmailVerified", "PasswordHash", "CreatedAt", "IsDeleted")
                    VALUES ({userId}, {key}, {email}, '', 'Active', true, 'x', now(), false)
                    """);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "UserRoles" ("UserId", "RoleId", "AssignedAt")
                    SELECT {userId}, r."Id", now() FROM "Roles" r WHERE r."RoleName" = {role}
                    ON CONFLICT DO NOTHING
                    """);
                foreach (var rid in regionIds)
                    db.UserGeographicScopes.Add(new UserGeographicScope { UserId = userId, RegionId = rid });
                return userId;
            }

            inspectorAId = await SeedUserAsync("inspA", UserRoles.Inspector, regionAId);
            analystAId = await SeedUserAsync("anaA", UserRoles.Analyst, regionAId);
            analystABId = await SeedUserAsync("anaAB", UserRoles.Analyst, regionAId, regionBId);
            managerAId = await SeedUserAsync("mgrA", UserRoles.Manager, regionAId);
            managerBId = await SeedUserAsync("mgrB", UserRoles.Manager, regionBId);
            await db.SaveChangesAsync();

            (towerAId, towerAInactiveId, towerBId, spanBId) = (tA.Id, tAInactive.Id, tB1.Id, sB.Id);
        }

        // Tạo 1 field report hợp lệ ở Region A
        var form = new MultipartFormDataContent();
        form.Add(new StringContent("Tower"), "targetAssetType");
        form.Add(new StringContent(towerAId.ToString()), "towerId");
        form.Add(new StringContent("OTHER"), "categoryCode");
        form.Add(new StringContent("Normal"), "severity");
        form.Add(new StringContent("Loi hien truong can kiem tra vung tai san"), "description");
        var img = new ByteArrayContent(ValidJpegBytes());
        img.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(img, "files", "f.jpg");

        var createResp = await _fx.Client(inspectorAId, UserRoles.Inspector).PostAsync("/api/v1/field-reports", form);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdBody = await createResp.Content.ReadFromJsonAsync<JsonElement>();
        var anomalyId = createdBody.GetProperty("data").GetProperty("id").GetGuid();

        var clientAnalystA = _fx.Client(analystAId, UserRoles.Analyst);

        // 1. PUT /tower sang tài sản ở Region B phải trả 403
        var crossTowerResp = await clientAnalystA.PutAsJsonAsync($"/api/v1/anomalies/{anomalyId}/tower", new
        {
            targetAssetType = "Tower",
            towerId = towerBId
        });
        crossTowerResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var crossSpanResp = await clientAnalystA.PutAsJsonAsync($"/api/v1/anomalies/{anomalyId}/tower", new
        {
            targetAssetType = "Span",
            spanId = spanBId
        });
        crossSpanResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. PUT /validate với towerId không tồn tại -> 404 (không được 500)
        var missingValidate = await clientAnalystA.PutAsJsonAsync($"/api/v1/anomalies/{anomalyId}/validate", new
        {
            status = "Confirmed",
            towerId = Guid.NewGuid()
        });
        missingValidate.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 3. PUT /validate với towerId inactive -> 400
        var inactiveValidate = await clientAnalystA.PutAsJsonAsync($"/api/v1/anomalies/{anomalyId}/validate", new
        {
            status = "Confirmed",
            towerId = towerAInactiveId
        });
        inactiveValidate.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. PUT /validate với towerId/spanId ngoài vùng Analyst -> 403
        var crossValidateTower = await clientAnalystA.PutAsJsonAsync($"/api/v1/anomalies/{anomalyId}/validate", new
        {
            status = "Confirmed",
            towerId = towerBId
        });
        crossValidateTower.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var crossValidateSpan = await clientAnalystA.PutAsJsonAsync($"/api/v1/anomalies/{anomalyId}/validate", new
        {
            status = "Confirmed",
            targetAssetType = "Span",
            spanId = spanBId
        });
        crossValidateSpan.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 5. Analyst có cả Region A và Region B đổi sang Span B ngay lúc validate -> Ticket.ManagerId phải là managerBId
        var clientAnalystAB = _fx.Client(analystABId, UserRoles.Analyst);
        var confirmMovedResp = await clientAnalystAB.PutAsJsonAsync($"/api/v1/anomalies/{anomalyId}/validate", new
        {
            status = "Confirmed",
            targetAssetType = "Span",
            spanId = spanBId,
            analystNotes = "Reassigned to Span B"
        });
        confirmMovedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var confirmJson = await confirmMovedResp.Content.ReadFromJsonAsync<JsonElement>();
        var ticketId = Guid.Parse(confirmJson.GetProperty("data").GetProperty("maintenanceTaskId").GetString()!);

        await using var verifyDb = _fx.CreateOpsContext();
        var ticket = await verifyDb.MaintenanceTickets.SingleAsync(t => t.Id == ticketId);
        ticket.ManagerId.Should().Be(managerBId);
        ticket.ManagerId.Should().NotBe(managerAId);
        ticket.ManagerId.Should().NotBe(analystABId);
    }
}

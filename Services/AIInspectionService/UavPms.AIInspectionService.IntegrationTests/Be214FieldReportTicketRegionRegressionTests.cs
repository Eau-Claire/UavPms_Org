using System.Net;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Moq;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.AIInspectionService.IntegrationTests;

[Collection(AiPostgresCollection.Name)]
public sealed class Be214FieldReportTicketRegionRegressionTests(AiPostgresApiFixture fixture)
{
    [Theory]
    [InlineData(true, false, HttpStatusCode.Created, false)]
    [InlineData(false, false, HttpStatusCode.NotFound, false)]
    [InlineData(true, true, HttpStatusCode.NotFound, false)]
    [InlineData(true, false, HttpStatusCode.Created, true)]
    public async Task SourceTicketUsesMissionRegionOnlyWithoutAnAnomalyRegion(
        bool missionInScope, bool sourceTowerOutsideScope, HttpStatusCode expectedStatus, bool mediaInOtherRegion)
    {
        if (!fixture.Available) return;

        var tag = Guid.NewGuid().ToString("N")[..8];
        var technicianId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var ticketId = Guid.NewGuid();
        var regionA = new Region { Id = Guid.NewGuid(), Code = $"JA-{tag}", Name = "Region A", Type = "Province" };
        var regionB = new Region { Id = Guid.NewGuid(), Code = $"JB-{tag}", Name = "Region B", Type = "Province" };
        var lineA = NewLine(regionA.Id, $"L-A-{tag}");
        var lineB = NewLine(regionB.Id, $"L-B-{tag}");
        var target = NewTower(lineA, $"T-A-{tag}");
        var outside = NewTower(lineB, $"T-B-{tag}");
        var mission = new Mission
        {
            Id = Guid.NewGuid(), MissionCode = $"MS-J-{tag}", Title = "Source mission", ManagerId = managerId,
            RegionId = missionInScope ? regionA.Id : regionB.Id, Status = MissionStatus.Completed
        };

        await using (var db = fixture.CreateOpsContext())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Users" ("Id", "FullName", "Email", "Phone", "Status", "IsEmailVerified", "PasswordHash", "CreatedAt", "IsDeleted")
                VALUES ({technicianId}, 'Test Technician', {$"tech-{tag}@be214.test"}, '', 'Active', true, 'x', now(), false),
                       ({managerId}, 'Test Manager', {$"manager-{tag}@be214.test"}, '', 'Active', true, 'x', now(), false)
                """);
            var category = await db.DefectCategories.SingleAsync(c => c.CategoryCode == "BIRD_NEST");
            var anomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(), CategoryId = category.Id, BoundingBox = "{}", ConfidenceScore = 0.9,
                TowerId = sourceTowerOutsideScope ? outside.Id : null,
                TargetAssetType = sourceTowerOutsideScope ? "Tower" : null,
                ValidationStatus = DetectedAnomaly.StatusResolved
            };
            if (mediaInOtherRegion)
            {
                var mediaMission = new Mission
                {
                    Id = Guid.NewGuid(), MissionCode = $"MS-M-{tag}", Title = "Media mission",
                    ManagerId = managerId, RegionId = regionB.Id, Status = MissionStatus.Completed
                };
                anomaly.Media = new InspectionMedia
                {
                    Id = Guid.NewGuid(), Mission = mediaMission, MediaType = "Image",
                    FileUrl = $"fixture/{tag}.jpg", ValidationStatus = "PendingReview"
                };
            }

            var ticket = new MaintenanceTicket
            {
                Id = ticketId, TicketCode = $"TKT-J-{tag}", AnomalyId = anomaly.Id, ManagerId = managerId,
                TechnicianId = technicianId, MissionId = mission.Id,
                Status = mediaInOtherRegion ? TicketStatus.Assigned : TicketStatus.Closed,
                Description = "Phiếu nguồn"
            };
            db.AddRange(regionA, regionB, lineA, lineB, target, outside, mission, anomaly, ticket,
                new UserGeographicScope { UserId = technicianId, RegionId = regionA.Id });
            await db.SaveChangesAsync();
        }

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("Tower"), "targetAssetType");
        form.Add(new StringContent(target.Id.ToString()), "towerId");
        form.Add(new StringContent("BIRD_NEST"), "categoryCode");
        form.Add(new StringContent("Normal"), "severity");
        form.Add(new StringContent("Phát hiện hiện trường liên quan đến phiếu nguồn."), "description");
        form.Add(new StringContent(ticketId.ToString()), "sourceTicketId");
        var photo = new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0xFF, 0xD9]);
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(photo, "files", "field.jpg");

        using var client = fixture.Client(technicianId, UserRoles.Technician);
        using var response = await client.PostAsync("/api/v1/field-reports", form);
        Assert.Equal(expectedStatus, response.StatusCode);

        await using var verify = fixture.CreateOpsContext();
        var reports = await verify.DetectedAnomalies.CountAsync(a => a.SourceTicketId == ticketId);
        Assert.Equal(expectedStatus == HttpStatusCode.Created ? 1 : 0, reports);

        if (mediaInOtherRegion)
        {
            var technician = new Mock<ICurrentUserServices>();
            technician.SetupGet(u => u.UserId).Returns(technicianId);
            technician.SetupGet(u => u.IsAuthenticated).Returns(true);
            technician.SetupGet(u => u.Roles).Returns([UserRoles.Technician]);
            var operations = new MaintenanceTicketService(verify, technician.Object);

            var started = await operations.UpdateTicketStatusAsync(ticketId, nameof(TicketStatus.InProgress));
            Assert.Equal(nameof(TicketStatus.InProgress), started.Status);
        }
    }

    private static TransmissionLine NewLine(Guid regionId, string code) =>
        new() { Id = Guid.NewGuid(), RegionId = regionId, LineCode = code, Name = code, VoltageKv = 110, IsActive = true };

    private static Tower NewTower(TransmissionLine line, string code) =>
        new() { Id = Guid.NewGuid(), RegionId = line.RegionId, TransmissionLineId = line.Id, TowerCode = code,
            SequenceOrder = 1, IsActive = true, Geom = new Point(106.70, 10.77) { SRID = 4326 } };
}

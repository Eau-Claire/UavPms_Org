using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Application.Features.Missions.DTOs;
using UavPms.OperationsService.Infrastructure.Repositories;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-005 trên PostgreSQL thật: báo cáo theo vùng được gán trực tiếp (spec §4, BD-02); defect của nhiệm vụ standalone
/// không vào báo cáo và khi được duyệt không sinh phiếu bảo trì hay cảnh báo vận hành (FR-005/FR-015).
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class Be005ReportScopeTests
{
    private readonly PostgresFixture _pg;

    public Be005ReportScopeTests(PostgresFixture pg) => _pg = pg;

    private static ICurrentUserServices User(Guid userId, string role)
    {
        var current = new Mock<ICurrentUserServices>();
        current.SetupGet(u => u.UserId).Returns(userId);
        current.SetupGet(u => u.IsAuthenticated).Returns(true);
        current.SetupGet(u => u.Roles).Returns(new[] { role });
        return current.Object;
    }

    [Fact]
    public async Task Reports_ListDetailAndManage_FollowExplicitRegion_AndExcludeStandaloneDefects()
    {
        if (!_pg.Available) return;

        Mf01Seed.Site site;
        Guid reportA, reportOther, reportNoRegion, parentOnlyManager, managerWithoutRegion, operationalAnomaly;
        await using (var db = _pg.CreateContext())
        {
            site = await Mf01Seed.SeedSiteAsync(db);
            var parent = new Region { Id = Guid.NewGuid(), Code = $"RP-{site.Tag}", Name = "Parent", Type = "Province" };
            var other = new Region { Id = Guid.NewGuid(), Code = $"RO-{site.Tag}", Name = "Other", Type = "Province" };
            db.Regions.AddRange(parent, other);
            await db.SaveChangesAsync();
            await db.Regions.Where(r => r.Id == site.RegionId).ExecuteUpdateAsync(r => r.SetProperty(x => x.ParentId, parent.Id));

            parentOnlyManager = await Mf01Seed.InsertUserAsync(db, site.Tag, UserRoles.Manager);
            managerWithoutRegion = await Mf01Seed.InsertUserAsync(db, site.Tag, UserRoles.Manager);
            await Mf01Seed.AddScopeAsync(db, parentOnlyManager, parent.Id);

            Report NewReport(string code, Guid? regionId) => new()
            {
                Id = Guid.NewGuid(), Code = $"{code}-{site.Tag}", Title = code, RegionId = regionId, CreatedBy = site.ManagerId
            };
            var a = NewReport("RA", site.RegionId);
            var o = NewReport("RO", other.Id);
            var n = NewReport("RN", null);
            db.Reports.AddRange(a, o, n);

            // Một defect vận hành và một defect standalone, cùng cột của vùng A.
            var category = new DefectCategory { CategoryCode = $"RC-{site.Tag}", CategoryName = "Crack", Description = "", SeverityWeight = 1 };
            db.DefectCategories.Add(category);
            await db.SaveChangesAsync();
            operationalAnomaly = AddDefect(db, site, category.Id, $"MS-OP-{site.Tag}");
            AddDefect(db, site, category.Id, $"{MissionCodes.StandalonePrefix}{site.Tag}");
            await db.SaveChangesAsync();
            (reportA, reportOther, reportNoRegion) = (a.Id, o.Id, n.Id);
        }

        var manager = User(site.ManagerId, UserRoles.Manager);
        await using (var db = _pg.CreateContext(manager))
        {
            var repository = new ReportRepository(db);
            var (items, _) = await repository.GetReportsPagedAsync(1, 100);
            items.Select(r => r.Id).Should().Contain(reportA).And.NotContain(new[] { reportOther, reportNoRegion });
            (await repository.GetReportByIdWithDetailsAsync(reportOther)).Should().BeNull();

            var report = (await repository.GetReportByIdWithDetailsAsync(reportA))!;
            (await repository.CanUserManageReportAsync(site.ManagerId, report)).Should().BeTrue();
            (await repository.CanUserManageReportAsync(managerWithoutRegion, report)).Should().BeFalse("không có vùng thì không còn được quản lý mọi báo cáo");
            (await repository.CanUserManageReportAsync(parentOnlyManager, report)).Should().BeFalse("vùng cha không kéo theo vùng con");

            var anomalies = await repository.GetAnomaliesForReportAsync(report);
            anomalies.Select(x => x.Id).Should().Equal(operationalAnomaly);
        }

        await using (var db = _pg.CreateContext(User(Guid.NewGuid(), UserRoles.SystemAdmin)))
        {
            var (items, _) = await new ReportRepository(db).GetReportsPagedAsync(1, 1000);
            items.Select(r => r.Id).Should().Contain(new[] { reportA, reportOther, reportNoRegion });
        }
    }

    [Fact]
    public async Task ApprovingStandaloneDefect_CreatesNoTicketOrAlert()
    {
        if (!_pg.Available) return;

        Mf01Seed.Site site;
        Guid missionId, anomalyId, adminId;
        await using (var db = _pg.CreateContext())
        {
            site = await Mf01Seed.SeedSiteAsync(db);
            adminId = await Mf01Seed.InsertUserAsync(db, site.Tag, UserRoles.SystemAdmin);
            var category = new DefectCategory { CategoryCode = $"SC-{site.Tag}", CategoryName = "Bird nest", Description = "", SeverityWeight = 5, IsEmergencyClass = true };
            db.DefectCategories.Add(category);
            await db.SaveChangesAsync();
            anomalyId = AddDefect(db, site, category.Id, $"{MissionCodes.StandalonePrefix}{site.Tag}", validationStatus: DetectedAnomaly.StatusPending);
            await db.SaveChangesAsync();
            missionId = await db.DetectedAnomalies.Where(a => a.Id == anomalyId).Select(a => a.Media!.MissionId!.Value).SingleAsync();
        }

        var admin = User(adminId, UserRoles.SystemAdmin);
        await using (var db = _pg.CreateContext(admin))
        {
            await new MissionLifecycleService(db, admin).ReviewDetectionAsync(missionId, anomalyId, new ReviewDetectionRequest("Approved"), CancellationToken.None);
        }

        await using (var db = _pg.CreateContext())
        {
            (await db.DetectedAnomalies.AsNoTracking().SingleAsync(a => a.Id == anomalyId)).ValidationStatus.Should().Be(DetectedAnomaly.StatusConfirmed);
            (await db.MaintenanceTickets.AnyAsync(t => t.AnomalyId == anomalyId)).Should().BeFalse();
            db.Model.GetEntityTypes().Should().NotContain(entity => entity.GetTableName() == "EmergencyAlerts");
        }
    }

    private static Guid AddDefect(Infrastructure.Persistence.ApplicationDbContext db, Mf01Seed.Site site, int categoryId, string missionCode,
        string validationStatus = "Confirmed")
    {
        var mission = new Mission
        {
            Id = Guid.NewGuid(), MissionCode = missionCode, Title = missionCode, ManagerId = site.ManagerId, RegionId = site.RegionId, Status = MissionStatus.Completed
        };
        var media = new InspectionMedia
        {
            Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = site.TowerIds[0], MediaType = "Image", FileUrl = $"uav-media/{missionCode}.jpg",
            ValidationStatus = "Confirmed", CapturedAt = DateTime.UtcNow
        };
        var anomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = categoryId, TowerId = site.TowerIds[0], BoundingBox = "{}",
            ConfidenceScore = 0.9, ValidationStatus = validationStatus, AnalystNotes = ""
        };
        db.AddRange(mission, media, anomaly);
        return anomaly.Id;
    }
}

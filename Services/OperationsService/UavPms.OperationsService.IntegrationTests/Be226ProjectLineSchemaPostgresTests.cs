using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-226 FR-009: PostgreSQL thật (đủ migration) bảo đảm dự án cùng vùng với tuyến qua FK tổ hợp.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Spec", "BE-REQ-226")]
public sealed class Be226ProjectLineSchemaPostgresTests(PostgresFixture pg)
{
    [Fact]
    [Trait("Req", "FR-009")]
    public async Task FR009_ProjectLineMustBelongToProjectRegion_EnforcedByDatabase()
    {
        Assert.True(pg.Available);
        var tag = Guid.NewGuid().ToString("N")[..8];
        Guid regionW, regionX, lineX, managerId;
        await using (var db = pg.CreateContext())
        {
            var parent = new Region { Code = $"P226-{tag}", Name = "Province 226", Type = "Province" };
            var w = new Region { Code = $"W226-{tag}", Name = "Ward W", Type = "Ward", ParentId = parent.Id };
            var x = new Region { Code = $"X226-{tag}", Name = "Ward X", Type = "Ward", ParentId = parent.Id };
            var line = new TransmissionLine { RegionId = x.Id, LineCode = $"LN226-{tag}", Name = "Line X" };
            var manager = new User { PasswordHash = "x", FullName = "Mgr 226", Email = $"mgr226-{tag}@example.test", Phone = string.Empty, Status = "Active", IsEmailVerified = true };
            db.AddRange(parent, w, x, line, manager);
            await db.SaveChangesAsync();
            (regionW, regionX, lineX, managerId) = (w.Id, x.Id, line.Id, manager.Id);
        }

        await using (var db = pg.CreateContext())
        {
            db.InspectionProjects.Add(NewProject($"PRJ226-OK-{tag}", regionX, lineX, managerId));
            await db.SaveChangesAsync();
        }

        await using (var db = pg.CreateContext())
        {
            db.InspectionProjects.Add(NewProject($"PRJ226-BAD-{tag}", regionW, lineX, managerId));
            var act = () => db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>("dự án và tuyến phải cùng vùng (FK tổ hợp)");
        }
    }

    private static InspectionProject NewProject(string code, Guid regionId, Guid lineId, Guid managerId) => new()
    {
        ProjectCode = code,
        Name = code,
        RegionId = regionId,
        TransmissionLineId = lineId,
        ManagerId = managerId,
        Status = InspectionProjectStatus.Draft,
        StartDate = DateTime.UtcNow,
        EndDate = DateTime.UtcNow.AddDays(5)
    };
}

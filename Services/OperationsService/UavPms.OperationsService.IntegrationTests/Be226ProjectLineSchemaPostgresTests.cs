using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// BE-REQ-230 FR-008 (thay BE-REQ-226 FR-009): PostgreSQL thật (đủ migration) lưu tuyến của dự án ở bảng nối
/// InspectionProjectLines: không trùng cặp (dự án, tuyến), xóa dự án xóa dòng nối, không xóa được tuyến đang gắn dự án.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Spec", "BE-REQ-230")]
public sealed class Be226ProjectLineSchemaPostgresTests(PostgresFixture pg)
{
    [Fact]
    [Trait("Req", "FR-008")]
    public async Task FR008_ProjectLinesJoinTable_EnforcesKeysAndForeignKeys()
    {
        Assert.True(pg.Available);
        var tag = Guid.NewGuid().ToString("N")[..8];
        Guid regionW, lineA, lineB, managerId;
        await using (var db = pg.CreateContext())
        {
            var parent = new Region { Code = $"P230-{tag}", Name = "Province 230", Type = "Province" };
            var w = new Region { Code = $"W230-{tag}", Name = "Ward W", Type = "Ward", ParentId = parent.Id };
            var a = new TransmissionLine { RegionId = w.Id, LineCode = $"LN230A-{tag}", Name = "Line A" };
            var b = new TransmissionLine { RegionId = w.Id, LineCode = $"LN230B-{tag}", Name = "Line B" };
            db.AddRange(parent, w, a, b);
            await db.SaveChangesAsync();
            // Ops không map PasswordHash (Identity ghi cột này) nên tạo user bằng SQL như các test Postgres khác.
            managerId = await Mf01Seed.InsertUserAsync(db, tag, "Manager");
            (regionW, lineA, lineB) = (w.Id, a.Id, b.Id);
        }

        Guid projectId;
        await using (var db = pg.CreateContext())
        {
            var project = NewProject($"PRJ230-{tag}", regionW, managerId, lineA, lineB);
            db.InspectionProjects.Add(project);
            await db.SaveChangesAsync();
            projectId = project.Id;
        }

        await using (var db = pg.CreateContext())
        {
            (await db.InspectionProjectLines.CountAsync(l => l.ProjectId == projectId)).Should().Be(2);
            db.InspectionProjectLines.Add(new InspectionProjectLine { ProjectId = projectId, TransmissionLineId = lineA });
            var duplicate = () => db.SaveChangesAsync();
            await duplicate.Should().ThrowAsync<DbUpdateException>("một tuyến chỉ gắn một lần vào một dự án");
        }

        await using (var db = pg.CreateContext())
        {
            var deleteLine = () => db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM "TransmissionLines" WHERE "Id" = {lineB}""");
            await deleteLine.Should().ThrowAsync<Exception>("tuyến đang gắn dự án không được xóa");
        }

        await using (var db = pg.CreateContext())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM "InspectionProjects" WHERE "Id" = {projectId}""");
            (await db.InspectionProjectLines.CountAsync(l => l.ProjectId == projectId)).Should().Be(0);
        }
    }

    private static InspectionProject NewProject(string code, Guid regionId, Guid managerId, params Guid[] lineIds)
    {
        var project = new InspectionProject
        {
            ProjectCode = code,
            Name = code,
            RegionId = regionId,
            ManagerId = managerId,
            Status = InspectionProjectStatus.Draft,
            StartDate = DateTime.UtcNow,
            EndDate = DateTime.UtcNow.AddDays(5)
        };
        foreach (var lineId in lineIds)
            project.Lines.Add(new InspectionProjectLine { TransmissionLineId = lineId });
        return project;
    }
}

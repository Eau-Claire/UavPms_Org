using FluentAssertions;
using UavPms.OperationsService.Application.Features.Assessments;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using static UavPms.OperationsService.IntegrationTests.Mf01Seed;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// Danh sách tiền nhiệm vụ tìm được theo mã hiển thị PMA-XXXXXXXX (8 ký tự đầu của Id), tên vùng và mã cột,
/// lọc trong PostgreSQL thật (Id::text) trước khi giới hạn 100 dòng.
/// </summary>
[Collection(PostgresCollection.Name)]
public class AssessmentSearchTests
{
    private readonly PostgresFixture _pg;

    public AssessmentSearchTests(PostgresFixture pg) => _pg = pg;

    [Fact]
    public async Task Search_ByPmaCode_RegionName_OrTowerCode_FindsTheAssessment()
    {
        if (!_pg.Available) return;

        Site site;
        Guid assessmentId;
        await using (var db = _pg.CreateContext())
        {
            site = await SeedSiteAsync(db);
            var start = DateTime.UtcNow.AddHours(2);
            var assessment = new PreMissionAssessment
            {
                ManagerId = site.ManagerId, RegionId = site.RegionId, PlannedStart = start, PlannedEnd = start.AddHours(2),
                Status = PreMissionAssessmentStatus.Completed, SiteFeasibilityStatus = ReadinessCheckStatus.Passed,
                EvaluationPolicyVersion = "v2.2"
            };
            assessment.Towers = site.TowerIds.Select((t, i) => new PreMissionAssessmentTower { AssessmentId = assessment.Id, TowerId = t, Sequence = i + 1 }).ToList();
            db.PreMissionAssessments.Add(assessment);
            await db.SaveChangesAsync();
            assessmentId = assessment.Id;
        }

        var code = AssessmentMappingExtensions.AssessmentCode(assessmentId);
        var manager = Current(site.ManagerId, UserRoles.Manager);
        await using (var db = _pg.CreateContext(manager))
        {
            var service = new PreMissionAssessmentService(db, manager);

            (await service.ListAsync(null, code, CancellationToken.None)).Select(a => a.Id).Should().Equal(assessmentId);
            (await service.ListAsync(null, code.ToLowerInvariant(), CancellationToken.None)).Select(a => a.Id).Should().Equal(assessmentId);
            (await service.ListAsync(null, $"Region {site.Tag}", CancellationToken.None)).Select(a => a.Id).Should().Contain(assessmentId);
            (await service.ListAsync(null, $"t-{site.Tag}-1", CancellationToken.None)).Select(a => a.Id).Should().Contain(assessmentId);
            (await service.ListAsync("COMPLETED", code, CancellationToken.None)).Should().ContainSingle();
            (await service.ListAsync("READY", code, CancellationToken.None)).Should().BeEmpty();
            (await service.ListAsync(null, "PMA-00000000", CancellationToken.None)).Should().NotContain(a => a.Id == assessmentId);
        }
    }
}

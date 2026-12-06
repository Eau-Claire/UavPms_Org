using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Application.Features.Gis.Infrastructure;
using UavPms.OperationsService.Application.Features.Towers.Commands;
using UavPms.OperationsService.Application.Features.Towers.DTOs;
using UavPms.OperationsService.Application.Features.Towers.Topology;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Tests.Features.Towers;

[Trait("Spec", "BE-REQ-201")]
public class Be201TopologyUnitTests
{
    [Fact]
    [Trait("Req", "FR-002")]
    public void FR002_TowerEntityAndDtos_UseTowerType_NotPoleType()
    {
        typeof(Tower).GetProperty("TowerType").Should().NotBeNull("Tower entity phải đổi PoleType -> TowerType");
        typeof(Tower).GetProperty("PoleType").Should().BeNull("Tower entity không được giữ PoleType");
        typeof(Tower).GetProperty("TransmissionLineId").Should().NotBeNull();
        typeof(Tower).GetProperty("SequenceOrder").Should().NotBeNull();
        typeof(Tower).GetProperty("IsActive").Should().NotBeNull();

        typeof(TowerDto).GetProperty("TowerType").Should().NotBeNull();
        typeof(TowerDto).GetProperty("PoleType").Should().BeNull();
        typeof(TowerDto).GetProperty("TransmissionLineId").Should().NotBeNull();
        typeof(TowerDto).GetProperty("SequenceOrder").Should().NotBeNull();
        typeof(TowerDto).GetProperty("IsActive").Should().NotBeNull();

        typeof(GisTowerDto).GetProperty("TowerType").Should().NotBeNull();
        typeof(GisTowerDto).GetProperty("PoleType").Should().BeNull();

        typeof(PreMissionAssessmentTowerDto).GetProperty("TowerType").Should().NotBeNull();
        typeof(PreMissionAssessmentTowerDto).GetProperty("PoleType").Should().BeNull();

        typeof(CreateTowerCommand).GetProperty("TowerType").Should().NotBeNull();
        typeof(CreateTowerCommand).GetProperty("PoleType").Should().BeNull();
        typeof(CreateTowerCommand).GetProperty("TransmissionLineId").Should().NotBeNull();

        typeof(UpdateTowerCommand).GetProperty("TowerType").Should().NotBeNull();
        typeof(UpdateTowerCommand).GetProperty("PoleType").Should().BeNull();
        typeof(UpdateTowerCommand).GetProperty("TransmissionLineId").Should().NotBeNull();
    }

    [Fact]
    [Trait("Req", "FR-001")]
    [Trait("Req", "FR-002")]
    [Trait("Req", "FR-010")]
    public void FR001_FR002_FR010_ConflictErrorCodes_IncludesBe201Codes()
    {
        ConflictErrorCodes.IsConflict("DUPLICATE_LINE_CODE").Should().BeTrue();
        ConflictErrorCodes.IsConflict("DUPLICATE_TOWER_CODE").Should().BeTrue();
        ConflictErrorCodes.IsConflict("LINE_HAS_TOWERS").Should().BeTrue();
        ConflictErrorCodes.IsConflict(ConflictErrorCodes.ResourceInActiveMission).Should().BeTrue();
    }

    [Fact]
    [Trait("Req", "FR-003")]
    public void FR003_Q5a_BuildSpanCode_FollowsCanonicalFormat()
    {
        var code = LinearSpanTopology.BuildSpanCode("LN-110-01", "T-01", "T-02");

        code.Should().Be("LN-110-01:T-01-T-02");
    }

    [Fact]
    [Trait("Req", "FR-007")]
    public void FR003_FR007_CalculateGeodesicLengthMeters_ReturnsPositiveWgs84Distance()
    {
        var distance = LinearSpanTopology.CalculateGeodesicLengthMeters(10.7769, 106.7009, 10.7796, 106.7009);
        var zeroDistance = LinearSpanTopology.CalculateGeodesicLengthMeters(10.7769, 106.7009, 10.7769, 106.7009);

        distance.Should().BeInRange(280.0, 320.0);
        zeroDistance.Should().Be(0.0);
    }

    [Fact]
    [Trait("Req", "FR-004")]
    public void FR004_Q5b_ComputeReorderDiff_PreservesUnchangedAndDeactivatesBrokenSpans()
    {
        var t1 = new TopologyTowerNode(Guid.NewGuid(), "T1", 10.770, 106.700, 1, true);
        var t2 = new TopologyTowerNode(Guid.NewGuid(), "T2", 10.772, 106.700, 2, true);
        var t3 = new TopologyTowerNode(Guid.NewGuid(), "T3", 10.774, 106.700, 3, true);
        var t4 = new TopologyTowerNode(Guid.NewGuid(), "T4", 10.776, 106.700, 4, true);

        var s12 = new TopologySpanSnapshot(Guid.NewGuid(), t1.TowerId, t2.TowerId, "LN-110-01:T1-T2", 1, true);
        var s23 = new TopologySpanSnapshot(Guid.NewGuid(), t2.TowerId, t3.TowerId, "LN-110-01:T2-T3", 2, true);
        var s34 = new TopologySpanSnapshot(Guid.NewGuid(), t3.TowerId, t4.TowerId, "LN-110-01:T3-T4", 3, true);

        var diff = LinearSpanTopology.ComputeReorderDiff(
            "LN-110-01",
            [t1, t2, t3, t4],
            [s12, s23, s34],
            [t1.TowerId, t2.TowerId, t4.TowerId, t3.TowerId]);

        diff.UnchangedSpanIds.Should().BeEquivalentTo([s12.SpanId]);
        diff.DeactivatedSpanIds.Should().BeEquivalentTo([s23.SpanId, s34.SpanId]);
        diff.CreatedSpans.Should().HaveCount(2);
        diff.CreatedSpans[0].FromTowerId.Should().Be(t2.TowerId);
        diff.CreatedSpans[0].ToTowerId.Should().Be(t4.TowerId);
        diff.CreatedSpans[0].SpanCode.Should().Be("LN-110-01:T2-T4");
        diff.CreatedSpans[0].SequenceOrder.Should().Be(2);
        diff.CreatedSpans[0].LengthMeters.Should().BeGreaterThan(0);
        diff.CreatedSpans[1].FromTowerId.Should().Be(t4.TowerId);
        diff.CreatedSpans[1].ToTowerId.Should().Be(t3.TowerId);
        diff.CreatedSpans[1].SpanCode.Should().Be("LN-110-01:T4-T3");
        diff.CreatedSpans[1].SequenceOrder.Should().Be(3);
        diff.AffectedTowerIds.Should().Contain([t2.TowerId, t3.TowerId, t4.TowerId]);
        diff.AffectedTowerIds.Should().NotContain(t1.TowerId);
    }

    [Fact]
    [Trait("Req", "FR-006")]
    public void FR006_Q4b_ComputeDeactivateAffectedSpanIds_DeactivatesAdjacentWithoutBridging()
    {
        var t1 = Guid.NewGuid();
        var t2 = Guid.NewGuid();
        var t3 = Guid.NewGuid();
        var t4 = Guid.NewGuid();

        var s12 = new TopologySpanSnapshot(Guid.NewGuid(), t1, t2, "LN-110-01:T1-T2", 1, true);
        var s23 = new TopologySpanSnapshot(Guid.NewGuid(), t2, t3, "LN-110-01:T2-T3", 2, true);
        var s34 = new TopologySpanSnapshot(Guid.NewGuid(), t3, t4, "LN-110-01:T3-T4", 3, true);
        var sHist = new TopologySpanSnapshot(Guid.NewGuid(), t2, t4, "LN-110-01:T2-T4", 9, false);

        var affected = LinearSpanTopology.ComputeDeactivateAffectedSpanIds(t2, [s12, s23, s34, sHist]);

        affected.Should().BeEquivalentTo([s12.SpanId, s23.SpanId]);
    }

    [Fact]
    [Trait("Req", "FR-008")]
    public void FR008_GeographicAccessFilter_ExposesLineAndSpanQueryableFilters()
    {
        var filterType = typeof(GeographicAccessFilter);
        var applyLines = filterType.GetMethod("ApplyToTransmissionLines");
        var applySpans = filterType.GetMethod("ApplyToSpans");

        applyLines.Should().NotBeNull("GeographicAccessFilter phải có ApplyToTransmissionLines đẩy lọc xuống IQueryable");
        applySpans.Should().NotBeNull("GeographicAccessFilter phải có ApplyToSpans đẩy lọc xuống IQueryable");
        applyLines!.ReturnType.IsGenericType.Should().BeTrue();
        applyLines.ReturnType.GetGenericTypeDefinition().Should().Be(typeof(IQueryable<>));
        applySpans!.ReturnType.IsGenericType.Should().BeTrue();
        applySpans.ReturnType.GetGenericTypeDefinition().Should().Be(typeof(IQueryable<>));
    }

    [Fact]
    [Trait("Req", "HC-03")]
    public void HC03_DomainEntities_IncludeTransmissionLineAndSpan_And_AiServiceHasNoMigrations()
    {
        var domainAssembly = typeof(Tower).Assembly;
        var lineType = domainAssembly.GetType("UavPms.OperationsService.Domain.Entities.TransmissionLine");
        var spanType = domainAssembly.GetType("UavPms.OperationsService.Domain.Entities.Span");

        lineType.Should().NotBeNull("OperationsService.Domain phải có entity TransmissionLine");
        spanType.Should().NotBeNull("OperationsService.Domain phải có entity Span");

        var repoRoot = FindRepoRoot();
        var aiMigrationsDir = Path.Combine(repoRoot, "Services", "AIInspectionService", "UavPms.AIInspectionService.Infrastructure", "Migrations");
        Directory.Exists(aiMigrationsDir).Should().BeFalse("chỉ OperationsService được sở hữu EF migration");

        var aiTowerPath = Path.Combine(repoRoot, "Services", "AIInspectionService", "UavPms.AIInspectionService.Domain", "Entities", "Tower.cs");
        var aiTowerText = File.ReadAllText(aiTowerPath);
        aiTowerText.Should().Contain("TowerType");
        aiTowerText.Should().NotContain("PoleType");
    }

    [Fact]
    [Trait("Req", "HC-04")]
    public void HC04_Controllers_ExposeLinesAndSpans_WithProducesResponseTypeAttributes()
    {
        var apiAssembly = typeof(TowerController).Assembly;
        var lineController = apiAssembly.GetType("UavPms.OperationsService.API.Controllers.TransmissionLineController");
        var spanController = apiAssembly.GetType("UavPms.OperationsService.API.Controllers.SpanController");

        lineController.Should().NotBeNull();
        spanController.Should().NotBeNull();

        foreach (var controller in new[] { lineController!, spanController!, typeof(TowerController), typeof(GisController) })
        {
            var actions = controller
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName)
                .ToList();

            actions.Should().NotBeEmpty($"{controller.Name} phải có action công khai");
            foreach (var action in actions)
            {
                var statusCodes = action.GetCustomAttributes<ProducesResponseTypeAttribute>()
                    .Select(a => a.StatusCode)
                    .ToHashSet();

                statusCodes.Should().Contain([400, 401, 403, 404],
                    $"{controller.Name}.{action.Name} phải khai báo đủ [ProducesResponseType] 400/401/403/404");
                statusCodes.Should().Contain(code => code == 200 || code == 201,
                    $"{controller.Name}.{action.Name} phải khai báo [ProducesResponseType] 200 hoặc 201");
            }
        }
    }

    [Fact]
    [Trait("Req", "HC-05")]
    public void HC05_ApiGateway_ExposesLinesAndSpansRoutes_InProdAndDevConfigs()
    {
        var repoRoot = FindRepoRoot();
        foreach (var fileName in new[] { "ocelot.json", "ocelot.Development.json" })
        {
            var json = File.ReadAllText(Path.Combine(repoRoot, "UavPms.ApiGateway", fileName));
            using var doc = JsonDocument.Parse(json);
            var upstreams = doc.RootElement.GetProperty("Routes")
                .EnumerateArray()
                .Select(r => r.GetProperty("UpstreamPathTemplate").GetString())
                .Where(s => s is not null)
                .ToHashSet(StringComparer.Ordinal);

            upstreams.Should().Contain("/api/v{version}/lines", $"{fileName} phải route /lines");
            upstreams.Should().Contain("/api/v{version}/lines/{everything}", $"{fileName} phải route /lines/{{everything}}");
            upstreams.Should().Contain("/api/v{version}/spans", $"{fileName} phải route /spans");
            upstreams.Should().Contain("/api/v{version}/spans/{everything}", $"{fileName} phải route /spans/{{everything}}");
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "UavPms.sln")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Không tìm thấy thư mục gốc UavPms.sln.");
    }
}

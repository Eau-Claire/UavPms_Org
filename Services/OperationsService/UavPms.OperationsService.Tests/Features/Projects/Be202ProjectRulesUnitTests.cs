using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Application.Features.Missions.DTOs;
using UavPms.OperationsService.Application.Features.Projects;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Tests.Features.Projects;

[Trait("Spec", "BE-REQ-202")]
public class Be202ProjectRulesUnitTests
{
    [Fact]
    [Trait("Req", "FR-007")]
    public void FR007_CalculateProgressPercent_ComputesExpectedPercentages()
    {
        ProjectRules.CalculateProgressPercent(0, 0).Should().Be(0.0);
        ProjectRules.CalculateProgressPercent(1, 4).Should().Be(25.0);
        ProjectRules.CalculateProgressPercent(2, 3).Should().Be(66.67);
        ProjectRules.CalculateProgressPercent(4, 4).Should().Be(100.0);
    }

    [Theory]
    [Trait("Req", "FR-005")]
    [InlineData(MissionStatus.Draft, false)]
    [InlineData(MissionStatus.PendingAcceptance, true)]
    [InlineData(MissionStatus.Confirmed, true)]
    [InlineData(MissionStatus.Ready, true)]
    [InlineData(MissionStatus.InProgress, true)]
    [InlineData(MissionStatus.Suspended, true)]
    [InlineData(MissionStatus.Postponed, true)]
    [InlineData(MissionStatus.Completed, false)]
    [InlineData(MissionStatus.Cancelled, false)]
    public void FR005_IsDispatchedLockingStatus_MatchesDispatchedStatesOnly(MissionStatus status, bool expectedLocked)
    {
        ProjectRules.IsDispatchedLockingStatus(status).Should().Be(expectedLocked);
    }

    [Fact]
    [Trait("Req", "FR-008")]
    public void FR008_EarlyCloseReason_RequiredBelow100Percent_And_EnforcesLength10To500()
    {
        ProjectRules.IsEarlyCloseReasonRequired(0, 0).Should().BeFalse();
        ProjectRules.IsEarlyCloseReasonRequired(2, 4).Should().BeTrue();
        ProjectRules.IsEarlyCloseReasonRequired(4, 4).Should().BeFalse();

        ProjectRules.IsValidEarlyCloseReason(null).Should().BeFalse();
        ProjectRules.IsValidEarlyCloseReason("   short  ").Should().BeFalse();
        ProjectRules.IsValidEarlyCloseReason(new string('a', 9)).Should().BeFalse();
        ProjectRules.IsValidEarlyCloseReason(new string('a', 10)).Should().BeTrue();
        ProjectRules.IsValidEarlyCloseReason(new string('a', 500)).Should().BeTrue();
        ProjectRules.IsValidEarlyCloseReason(new string('a', 501)).Should().BeFalse();
    }

    [Fact]
    [Trait("Req", "FR-006")]
    public void FR006_SelectAdjacentActiveSpans_PicksOnlyActiveNonDeletedSpansTouchingTargetTowers()
    {
        var t1 = Guid.NewGuid();
        var t2 = Guid.NewGuid();
        var t3 = Guid.NewGuid();
        var t4 = Guid.NewGuid();

        var s12 = new Span { Id = Guid.NewGuid(), FromTowerId = t1, ToTowerId = t2, SpanCode = "L:T1-T2", SequenceOrder = 1, IsActive = true };
        var s23 = new Span { Id = Guid.NewGuid(), FromTowerId = t2, ToTowerId = t3, SpanCode = "L:T2-T3", SequenceOrder = 2, IsActive = true };
        var s34 = new Span { Id = Guid.NewGuid(), FromTowerId = t3, ToTowerId = t4, SpanCode = "L:T3-T4", SequenceOrder = 3, IsActive = true };
        var sInactive = new Span { Id = Guid.NewGuid(), FromTowerId = t1, ToTowerId = t2, SpanCode = "L:T1-T2-OLD", SequenceOrder = 9, IsActive = false };
        var sDeleted = new Span { Id = Guid.NewGuid(), FromTowerId = t2, ToTowerId = t3, SpanCode = "L:T2-T3-DEL", SequenceOrder = 10, IsActive = true, IsDeleted = true };

        var selected = ProjectRules.SelectAdjacentActiveSpans([s12, s23, s34, sInactive, sDeleted], [t2]);

        selected.Select(s => s.Id).Should().BeEquivalentTo([s12.Id, s23.Id]);
    }

    [Fact]
    [Trait("Req", "FR-001")]
    [Trait("Req", "FR-005")]
    [Trait("Req", "FR-008")]
    public void FR001_FR005_FR008_ConflictErrorCodes_IncludesBe202Codes()
    {
        ConflictErrorCodes.IsConflict("DUPLICATE_PROJECT_CODE").Should().BeTrue();
        ConflictErrorCodes.IsConflict("PROJECT_NOT_ACTIVE").Should().BeTrue();
        ConflictErrorCodes.IsConflict("PROJECT_HAS_ACTIVE_MISSIONS").Should().BeTrue();
        ConflictErrorCodes.IsConflict("PROJECT_DATE_RANGE_CONFLICT").Should().BeTrue();
        ConflictErrorCodes.IsConflict("PROJECT_REGION_LOCKED").Should().BeTrue();
        ConflictErrorCodes.IsConflict("INVALID_PROJECT_STATE").Should().BeTrue();
        ConflictErrorCodes.IsConflict("TOWER_LOCKED_IN_PROJECT").Should().BeTrue();
        ConflictErrorCodes.IsConflict("TOWER_HAS_INSPECTION_RESULT").Should().BeTrue();
        ConflictErrorCodes.IsConflict("TOWER_IN_ACTIVE_ASSESSMENT_OR_MISSION").Should().BeTrue();
        ConflictErrorCodes.IsConflict("MISSION_LOCKED_AFTER_DISPATCH").Should().BeTrue();
    }

    [Fact]
    [Trait("Req", "FR-006")]
    [Trait("Req", "FR-009")]
    public void FR006_FR009_Dtos_IncludeReadOnlyProjectMetadata_And_MissionSpans()
    {
        foreach (var dtoType in new[] { typeof(PreMissionAssessmentDto), typeof(MissionDto), typeof(DraftMissionDto) })
        {
            dtoType.GetProperty("ProjectId").Should().NotBeNull($"{dtoType.Name} phải có ProjectId read-only");
            dtoType.GetProperty("ProjectCode").Should().NotBeNull($"{dtoType.Name} phải có ProjectCode read-only");
            dtoType.GetProperty("ProjectName").Should().NotBeNull($"{dtoType.Name} phải có ProjectName read-only");
        }

        typeof(CreateAssessmentRequest).GetProperty("ProjectId").Should().NotBeNull();
        typeof(MissionDto).GetProperty("Spans").Should().NotBeNull("MissionDto phải có Spans snapshot từ MissionSpans");
    }

    [Fact]
    [Trait("Req", "FR-001")]
    public void FR001_GeographicAccessFilter_ExposesApplyToProjects()
    {
        var method = typeof(GeographicAccessFilter).GetMethod("ApplyToProjects");

        method.Should().NotBeNull("GeographicAccessFilter phải có ApplyToProjects đẩy lọc xuống IQueryable");
        method!.ReturnType.IsGenericType.Should().BeTrue();
        method.ReturnType.GetGenericTypeDefinition().Should().Be(typeof(IQueryable<>));
    }

    [Fact]
    [Trait("Req", "HC-03")]
    public void HC03_DomainEntities_IncludeInspectionProjectAndMissionSpan_And_AiServiceHasNoMigrations()
    {
        var domainAssembly = typeof(Tower).Assembly;
        var projectType = domainAssembly.GetType("UavPms.OperationsService.Domain.Entities.InspectionProject");
        var projectTowerType = domainAssembly.GetType("UavPms.OperationsService.Domain.Entities.InspectionProjectTower");
        var missionSpanType = domainAssembly.GetType("UavPms.OperationsService.Domain.Entities.MissionSpan");

        projectType.Should().NotBeNull("OperationsService.Domain phải có entity InspectionProject");
        projectTowerType.Should().NotBeNull("OperationsService.Domain phải có entity InspectionProjectTower");
        missionSpanType.Should().NotBeNull("OperationsService.Domain phải có entity MissionSpan");

        typeof(PreMissionAssessment).GetProperty("ProjectId").Should().NotBeNull();
        typeof(Mission).GetProperty("ProjectId").Should().NotBeNull();

        var repoRoot = FindRepoRoot();
        var aiMigrationsDir = Path.Combine(repoRoot, "Services", "AIInspectionService", "UavPms.AIInspectionService.Infrastructure", "Migrations");
        Directory.Exists(aiMigrationsDir).Should().BeFalse("chỉ OperationsService được sở hữu EF migration");
    }

    [Fact]
    [Trait("Req", "HC-04")]
    public void HC04_InspectionProjectController_ExposesProducesResponseTypeAttributes()
    {
        var apiAssembly = typeof(TowerController).Assembly;
        var controller = apiAssembly.GetType("UavPms.OperationsService.API.Controllers.InspectionProjectController");
        controller.Should().NotBeNull("phải có InspectionProjectController cho nhóm /projects*");

        var actions = controller!
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName)
            .ToList();

        actions.Should().HaveCountGreaterOrEqualTo(9);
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

    [Fact]
    [Trait("Req", "HC-05")]
    public void HC05_ApiGateway_ExposesProjectsRoutes_InProdAndDevConfigs()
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

            upstreams.Should().Contain("/api/v{version}/projects", $"{fileName} phải route /projects");
            upstreams.Should().Contain("/api/v{version}/projects/{everything}", $"{fileName} phải route /projects/{{everything}}");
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

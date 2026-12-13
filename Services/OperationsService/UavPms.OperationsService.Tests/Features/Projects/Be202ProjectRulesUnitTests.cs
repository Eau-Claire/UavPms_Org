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
    public void FR006_FR009_Dtos_IncludeReadOnlyProjectMetadata_And_NoMissionSpans()
    {
        foreach (var dtoType in new[] { typeof(PreMissionAssessmentDto), typeof(MissionDto), typeof(DraftMissionDto) })
        {
            dtoType.GetProperty("ProjectId").Should().NotBeNull($"{dtoType.Name} phải có ProjectId read-only");
            dtoType.GetProperty("ProjectCode").Should().NotBeNull($"{dtoType.Name} phải có ProjectCode read-only");
            dtoType.GetProperty("ProjectName").Should().NotBeNull($"{dtoType.Name} phải có ProjectName read-only");
        }

        typeof(CreateAssessmentRequest).GetProperty("ProjectId").Should().NotBeNull();
        // BE-REQ-226 FR-006: nhiệm vụ không còn khoảng cột (MissionSpans).
        typeof(MissionDto).GetProperty("Spans").Should().BeNull("BE-REQ-226 bỏ MissionSpans khỏi nhiệm vụ");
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
    public void HC03_DomainEntities_IncludeInspectionProject_NoProjectTowerOrMissionSpan_And_AiServiceHasNoMigrations()
    {
        var domainAssembly = typeof(Tower).Assembly;
        var projectType = domainAssembly.GetType("UavPms.OperationsService.Domain.Entities.InspectionProject");
        var projectTowerType = domainAssembly.GetType("UavPms.OperationsService.Domain.Entities.InspectionProjectTower");
        var missionSpanType = domainAssembly.GetType("UavPms.OperationsService.Domain.Entities.MissionSpan");

        projectType.Should().NotBeNull("OperationsService.Domain phải có entity InspectionProject");
        // BE-REQ-226 FR-009: phạm vi dự án = tuyến; bảng phạm vi cột và MissionSpans đã bỏ.
        projectTowerType.Should().BeNull("BE-REQ-226 bỏ InspectionProjectTower");
        missionSpanType.Should().BeNull("BE-REQ-226 bỏ MissionSpan");
        // BE-REQ-230 FR-008: dự án gắn 1..n tuyến qua bảng nối InspectionProjectLine.
        projectType!.GetProperty("Lines").Should().NotBeNull("BE-REQ-230: dự án gồm 1..n tuyến");
        domainAssembly.GetType("UavPms.OperationsService.Domain.Entities.InspectionProjectLine").Should().NotBeNull();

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

        // BE-REQ-226 FR-008 gỡ PUT /projects/{id}/towers và GET /projects/{id}/makeup-towers (9 → 7 action).
        actions.Should().HaveCountGreaterOrEqualTo(7);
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

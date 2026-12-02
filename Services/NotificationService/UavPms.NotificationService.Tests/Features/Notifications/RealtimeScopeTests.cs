using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.NotificationService.API.Hubs;
using UavPms.NotificationService.API.Services;
using UavPms.NotificationService.Domain.Entities;
using UavPms.NotificationService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.NotificationService.Tests.Features.Notifications;

/// <summary>
/// Rà RBAC realtime 02/12 (Human Owner chốt sửa #31, #38):
/// - Nhóm nhiệm vụ mission_{id}: mọi thành viên được giao còn Active (Inspector / Analyst / Technician) và Manager phụ trách.
/// - Hồ sơ đánh giá theo vùng như REST: nhóm chi tiết cần vùng của hồ sơ; danh sách toàn hệ thống "assessments" chỉ
///   SystemAdmin; Manager / Inspector nhận qua assessments_region_{regionId} của vùng được gán. Không phát cho cả role:Manager.
/// </summary>
public class RealtimeScopeTests
{
    private readonly Guid _regionA = Guid.NewGuid();
    private readonly Guid _regionB = Guid.NewGuid();

    [Theory]
    [InlineData(UserRoles.Inspector, MissionAssignmentRole.Inspector)]
    [InlineData(UserRoles.Analyst, MissionAssignmentRole.Analyst)]
    [InlineData(UserRoles.Technician, MissionAssignmentRole.Technician)]
    public async Task AssignedCrew_JoinMissionGroup(string role, string assignmentRole)
    {
        var db = Options();
        var userId = Guid.NewGuid();
        var missionId = await SeedMissionAsync(db, managerId: Guid.NewGuid(), (userId, assignmentRole));

        using var hub = Hub(userId, role, db, out var groups);
        await hub.JoinMissionGroup(missionId.ToString());

        groups.Verify(g => g.AddToGroupAsync("conn", NotificationHub.MissionGroupName(missionId.ToString("D")), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(UserRoles.Analyst)]
    [InlineData(UserRoles.Technician)]
    [InlineData(UserRoles.Manager)]
    public async Task NotAssignedOrNotOwner_CannotJoinMissionGroup(string role)
    {
        var db = Options();
        var missionId = await SeedMissionAsync(db, managerId: Guid.NewGuid(), (Guid.NewGuid(), MissionAssignmentRole.Analyst));

        using var hub = Hub(Guid.NewGuid(), role, db, out var groups);
        await Assert.ThrowsAsync<HubException>(() => hub.JoinMissionGroup(missionId.ToString()));
        groups.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(UserRoles.Manager, true, true)]
    [InlineData(UserRoles.Inspector, true, true)]
    [InlineData(UserRoles.Manager, false, false)]
    [InlineData(UserRoles.Analyst, true, false)]
    public async Task AssessmentDetailGroup_RequiresRegionOfTheAssessment(string role, bool hasRegion, bool allowed)
    {
        var db = Options();
        var userId = Guid.NewGuid();
        var assessmentId = await SeedAssessmentAsync(db, _regionA);
        if (hasRegion)
            await SeedScopesAsync(db, userId, _regionA);

        using var hub = Hub(userId, role, db, out var groups);
        var group = NotificationHub.AssessmentGroupName(assessmentId.ToString("D"));
        if (!allowed)
        {
            await Assert.ThrowsAsync<HubException>(() => hub.JoinAssessmentGroup(assessmentId.ToString()));
            groups.VerifyNoOtherCalls();
            return;
        }

        await hub.JoinAssessmentGroup(assessmentId.ToString());
        groups.Verify(g => g.AddToGroupAsync("conn", group, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AssessmentsList_AdminGetsAll_ManagerGetsOnlyOwnRegions()
    {
        var db = Options();
        var managerId = Guid.NewGuid();
        await SeedScopesAsync(db, managerId, _regionA, _regionB);

        using (var admin = Hub(Guid.NewGuid(), UserRoles.SystemAdmin, db, out var adminGroups))
        {
            await admin.JoinAssessmentsListGroup();
            adminGroups.Verify(g => g.AddToGroupAsync("conn", NotificationHub.AssessmentsListGroupName, It.IsAny<CancellationToken>()), Times.Once);
        }

        using var manager = Hub(managerId, UserRoles.Manager, db, out var managerGroups);
        await manager.JoinAssessmentsListGroup();
        managerGroups.Verify(g => g.AddToGroupAsync("conn", NotificationHub.AssessmentsRegionGroupName(_regionA), It.IsAny<CancellationToken>()), Times.Once);
        managerGroups.Verify(g => g.AddToGroupAsync("conn", NotificationHub.AssessmentsRegionGroupName(_regionB), It.IsAny<CancellationToken>()), Times.Once);
        managerGroups.Verify(g => g.AddToGroupAsync("conn", NotificationHub.AssessmentsListGroupName, It.IsAny<CancellationToken>()), Times.Never);

        using var analyst = Hub(Guid.NewGuid(), UserRoles.Analyst, db, out _);
        await Assert.ThrowsAsync<HubException>(() => analyst.JoinAssessmentsListGroup());
    }

    [Fact]
    public async Task AssessmentEvent_GoesToRegionGroup_NotToEveryManager()
    {
        var queried = new List<string>();
        var registry = new Mock<INotificationConnectionRegistry>();
        registry.Setup(r => r.GetConnections(It.IsAny<string>())).Returns((string g) => { queried.Add(g); return new[] { "c-" + g }; });
        var clients = new Mock<IHubClients>();
        clients.Setup(c => c.Clients(It.IsAny<IReadOnlyList<string>>())).Returns(Mock.Of<IClientProxy>());
        var hubContext = new Mock<IHubContext<NotificationHub>>();
        hubContext.Setup(h => h.Clients).Returns(clients.Object);
        var service = new RealtimeNotificationService(hubContext.Object, registry.Object, Mock.Of<ILogger<RealtimeNotificationService>>());
        var assessmentId = Guid.NewGuid();

        await service.SendAssessmentEventAsync(new AssessmentRealtimeEventDto
        {
            AssessmentId = assessmentId.ToString(), RegionId = _regionA.ToString(), Type = "ASSESSMENT_EVALUATED"
        });

        queried.Should().BeEquivalentTo(
            NotificationHub.AssessmentGroupName(assessmentId.ToString()),
            NotificationHub.AssessmentsListGroupName,
            NotificationHub.AssessmentsRegionGroupName(_regionA));
    }

    private static class MissionAssignmentRole
    {
        public const string Inspector = "INSPECTOR";
        public const string Analyst = "ANALYST";
        public const string Technician = "TECHNICIAN";
    }

    private static DbContextOptions<ApplicationDbContext> Options() =>
        new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    private static async Task<Guid> SeedMissionAsync(DbContextOptions<ApplicationDbContext> options, Guid managerId, params (Guid UserId, string Role)[] crew)
    {
        await using var db = new ApplicationDbContext(options, null);
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "MS-RT", Title = "Realtime", ManagerId = managerId, Status = "InProgress" };
        foreach (var (userId, role) in crew)
            mission.Assignments.Add(new MissionAssignment { Id = Guid.NewGuid(), MissionId = mission.Id, UserId = userId, AssignmentRole = role, Status = "Active" });
        db.Missions.Add(mission);
        await db.SaveChangesAsync();
        return mission.Id;
    }

    private static async Task<Guid> SeedAssessmentAsync(DbContextOptions<ApplicationDbContext> options, Guid regionId)
    {
        await using var db = new ApplicationDbContext(options, null);
        var assessment = new PreMissionAssessment { Id = Guid.NewGuid(), RegionId = regionId };
        db.PreMissionAssessments.Add(assessment);
        await db.SaveChangesAsync();
        return assessment.Id;
    }

    private static async Task SeedScopesAsync(DbContextOptions<ApplicationDbContext> options, Guid userId, params Guid[] regionIds)
    {
        await using var db = new ApplicationDbContext(options, null);
        foreach (var regionId in regionIds)
            db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = userId, RegionId = regionId });
        await db.SaveChangesAsync();
    }

    private static NotificationHub Hub(Guid userId, string role, DbContextOptions<ApplicationDbContext> options, out Mock<IGroupManager> groups)
    {
        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(ApplicationDbContext))).Returns(() => new ApplicationDbContext(options, null));
        var scope = new Mock<IServiceScope>();
        scope.Setup(s => s.ServiceProvider).Returns(provider.Object);
        var factory = new Mock<IServiceScopeFactory>();
        factory.Setup(f => f.CreateScope()).Returns(scope.Object);

        var claims = new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString("D")), new Claim(ClaimTypes.Role, role) };
        var context = new Mock<HubCallerContext>();
        context.SetupGet(c => c.ConnectionId).Returns("conn");
        context.SetupGet(c => c.User).Returns(new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth")));
        groups = new Mock<IGroupManager>();
        return new NotificationHub(Mock.Of<ILogger<NotificationHub>>(), new NotificationConnectionRegistry(), factory.Object)
        {
            Context = context.Object,
            Groups = groups.Object
        };
    }
}

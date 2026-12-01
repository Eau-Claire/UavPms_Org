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
/// P1-3: tiến độ phiếu bảo trì đẩy realtime một sự kiện MaintenanceTicketEvent tới màn chi tiết phiếu
/// (maintenance_{ticketId}), danh sách của SystemAdmin (maintenance), Manager + Technician của phiếu và nhóm nhiệm vụ.
/// Chỉ bên liên quan của phiếu (hoặc SystemAdmin) được vào nhóm chi tiết phiếu.
/// </summary>
public class MaintenanceTicketRealtimeTests
{
    [Fact]
    public async Task TicketEvent_GoesOnceToTicketListPartiesAndMissionGroups()
    {
        var groupsQueried = new List<string>();
        var registry = new Mock<INotificationConnectionRegistry>();
        registry.Setup(r => r.GetConnections(It.IsAny<string>()))
            .Returns((string group) => { groupsQueried.Add(group); return new[] { "conn-" + group }; });
        var proxy = new Mock<IClientProxy>();
        var clients = new Mock<IHubClients>();
        clients.Setup(c => c.Clients(It.IsAny<IReadOnlyList<string>>())).Returns(proxy.Object);
        var hubContext = new Mock<IHubContext<NotificationHub>>();
        hubContext.Setup(h => h.Clients).Returns(clients.Object);
        var service = new RealtimeNotificationService(hubContext.Object, registry.Object, Mock.Of<ILogger<RealtimeNotificationService>>());

        var evt = new MaintenanceTicketRealtimeEvent
        {
            TicketId = Guid.NewGuid(), TicketCode = "TKT-1", Type = MaintenanceTicketRealtimeEvent.StatusChanged,
            Status = "PendingVerification", MissionId = Guid.NewGuid(), ManagerId = Guid.NewGuid(), TechnicianId = Guid.NewGuid()
        };

        await service.SendMaintenanceTicketEventAsync(evt);

        groupsQueried.Should().BeEquivalentTo(
            NotificationHub.MaintenanceGroupName(evt.TicketId.ToString("D")),
            NotificationHub.MaintenanceListGroupName,
            NotificationHub.UserGroupName(evt.ManagerId),
            NotificationHub.UserGroupName(evt.TechnicianId!.Value),
            NotificationHub.MissionGroupName(evt.MissionId!.Value.ToString()));
        proxy.Verify(p => p.SendCoreAsync("MaintenanceTicketEvent", It.Is<object[]>(a => a[0] == evt), It.IsAny<CancellationToken>()), Times.Once);
        proxy.Verify(p => p.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task JoinTicketGroup_OnlyTicketPartiesOrAdmin()
    {
        var managerId = Guid.NewGuid();
        var technicianId = Guid.NewGuid();
        var ticketId = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using (var db = new ApplicationDbContext(options, null))
        {
            db.MaintenanceTickets.Add(new MaintenanceTicket { Id = ticketId, ManagerId = managerId, TechnicianId = technicianId });
            await db.SaveChangesAsync();
        }
        var scopeFactory = ScopeFactory(options);
        var group = NotificationHub.MaintenanceGroupName(ticketId.ToString("D"));

        foreach (var (userId, role) in new[] { (technicianId, UserRoles.Technician), (managerId, UserRoles.Manager), (Guid.NewGuid(), UserRoles.SystemAdmin) })
        {
            using var hub = CreateHub(userId, role, scopeFactory, out var groups);
            await hub.JoinMaintenanceGroup(ticketId.ToString());
            groups.Verify(g => g.AddToGroupAsync("test-connection", group, It.IsAny<CancellationToken>()), Times.Once);
        }

        foreach (var role in new[] { UserRoles.Technician, UserRoles.Manager, UserRoles.Inspector })
        {
            using var outsider = CreateHub(Guid.NewGuid(), role, scopeFactory, out var groups);
            await Assert.ThrowsAsync<HubException>(() => outsider.JoinMaintenanceGroup(ticketId.ToString()));
            groups.VerifyNoOtherCalls();
        }
    }

    [Fact]
    public async Task JoinTicketListGroup_IsSystemAdminOnly()
    {
        var scopeFactory = ScopeFactory(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        using var admin = CreateHub(Guid.NewGuid(), UserRoles.SystemAdmin, scopeFactory, out var adminGroups);
        await admin.JoinMaintenanceListGroup();
        adminGroups.Verify(g => g.AddToGroupAsync("test-connection", NotificationHub.MaintenanceListGroupName, It.IsAny<CancellationToken>()), Times.Once);

        // Danh sách mang mã phiếu mọi vùng; Manager / Technician nhận cập nhật phiếu của mình qua nhóm user:{id}.
        using var manager = CreateHub(Guid.NewGuid(), UserRoles.Manager, scopeFactory, out var managerGroups);
        await Assert.ThrowsAsync<HubException>(() => manager.JoinMaintenanceListGroup());
        managerGroups.VerifyNoOtherCalls();
    }

    private static IServiceScopeFactory ScopeFactory(DbContextOptions<ApplicationDbContext> options)
    {
        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(ApplicationDbContext))).Returns(() => new ApplicationDbContext(options, null));
        var scope = new Mock<IServiceScope>();
        scope.Setup(s => s.ServiceProvider).Returns(provider.Object);
        var factory = new Mock<IServiceScopeFactory>();
        factory.Setup(f => f.CreateScope()).Returns(scope.Object);
        return factory.Object;
    }

    private static NotificationHub CreateHub(Guid userId, string role, IServiceScopeFactory scopeFactory, out Mock<IGroupManager> groups)
    {
        var claims = new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString("D")), new Claim(ClaimTypes.Role, role) };
        var context = new Mock<HubCallerContext>();
        context.SetupGet(c => c.ConnectionId).Returns("test-connection");
        context.SetupGet(c => c.User).Returns(new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth")));
        groups = new Mock<IGroupManager>();
        return new NotificationHub(Mock.Of<ILogger<NotificationHub>>(), new NotificationConnectionRegistry(), scopeFactory)
        {
            Context = context.Object,
            Groups = groups.Object
        };
    }
}

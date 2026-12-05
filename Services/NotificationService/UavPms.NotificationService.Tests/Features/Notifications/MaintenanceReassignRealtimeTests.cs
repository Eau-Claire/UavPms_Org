using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.NotificationService.API.Hubs;
using UavPms.NotificationService.API.Services;
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.NotificationService.Tests.Features.Notifications;

/// <summary>Giao lại phiếu: Technician cũ cũng nhận sự kiện để màn của họ tải lại và mất phiếu ngay.</summary>
public class MaintenanceReassignRealtimeTests
{
    [Fact]
    public async Task ReassignEvent_AlsoReachesPreviousTechnician_Once()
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
            TicketId = Guid.NewGuid(), TicketCode = "TKT-2", Type = MaintenanceTicketRealtimeEvent.Assigned, Status = "Assigned",
            ManagerId = Guid.NewGuid(), TechnicianId = Guid.NewGuid(), PreviousTechnicianId = Guid.NewGuid()
        };

        await service.SendMaintenanceTicketEventAsync(evt);

        groupsQueried.Should().Contain(NotificationHub.UserGroupName(evt.PreviousTechnicianId!.Value));
        groupsQueried.Should().Contain(NotificationHub.UserGroupName(evt.TechnicianId!.Value));
        proxy.Verify(p => p.SendCoreAsync(It.IsAny<string>(), It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}

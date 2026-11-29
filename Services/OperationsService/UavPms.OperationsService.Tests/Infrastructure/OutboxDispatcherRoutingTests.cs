using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Messaging;
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.OperationsService.Tests.Infrastructure;

/// <summary>
/// Thông báo nhắc hạn đi qua outbox dưới dạng NotificationPushEvent; phải được publish đúng kiểu (routing key
/// identity.event.notificationpushevent mà NotificationPushConsumer lắng nghe), không rơi vào nhánh Dictionary mặc định.
/// </summary>
public sealed class OutboxDispatcherRoutingTests
{
    [Fact]
    public async Task NotificationPushEvent_IsPublishedAsTypedEvent()
    {
        var publisher = new Mock<IEventPublisher>();
        var pushEvent = new NotificationPushEvent { UserId = System.Guid.NewGuid(), NotificationId = System.Guid.NewGuid(), Type = "MAINTENANCE_OVERDUE" };
        var publish = typeof(OutboxDispatcher).GetMethod("PublishAsync", BindingFlags.NonPublic | BindingFlags.Static)!;

        await (Task)publish.Invoke(null, new object[] { publisher.Object, nameof(NotificationPushEvent), JsonSerializer.Serialize(pushEvent) })!;

        publisher.Verify(p => p.PublishAsync(It.Is<NotificationPushEvent>(e =>
            e.NotificationId == pushEvent.NotificationId && e.UserId == pushEvent.UserId)), Times.Once);
    }
}

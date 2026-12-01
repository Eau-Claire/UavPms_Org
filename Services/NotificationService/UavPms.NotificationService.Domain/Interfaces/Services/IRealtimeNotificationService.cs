using UavPms.NotificationService.Domain.Entities;
using UavPms.NotificationService.Domain.Contracts;

namespace UavPms.NotificationService.Domain.Interfaces.Services;

public interface IRealtimeNotificationService
{
    Task SendToUserAsync(Guid userId, Notification notification, CancellationToken cancellationToken = default);
    Task SendToUsersAsync(IEnumerable<Guid> userIds, Notification notification, CancellationToken cancellationToken = default);
    Task SendToRoleAsync(string roleName, Notification notification, CancellationToken cancellationToken = default);
    Task SendAiAnalysisStatusToUserAsync(Guid userId, AIAnalysisStatusChangedEvent statusChanged, CancellationToken cancellationToken = default);
    Task SendMissionEventAsync(UavPms.Shared.Contracts.Events.MissionLifecycleEventDto evt, CancellationToken cancellationToken = default);
    Task SendAssessmentEventAsync(UavPms.Shared.Contracts.Events.AssessmentRealtimeEventDto evt, CancellationToken cancellationToken = default);
    Task SendMaintenanceTicketEventAsync(UavPms.Shared.Contracts.Events.MaintenanceTicketRealtimeEvent evt, CancellationToken cancellationToken = default);
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ReviewMissionAiDetection;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Tests.Common;
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// BRL-09 (luồng duyệt qua AIInspectionService): thông báo phiếu tự sinh cho Manager kèm NotificationPushEvent trỏ đúng bản
/// ghi để chuông nhảy ngay; OperationsService dispatch sự kiện này từ outbox chung.
/// </summary>
public class AutoTicketManagerBellTests
{
    [Fact]
    public async Task ConfirmingDefect_PushesManagerNotificationRealtime()
    {
        var missionId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        var anomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = mediaId, TowerId = Guid.NewGuid(),
            Media = new InspectionMedia { Id = mediaId, MissionId = missionId, TowerId = Guid.NewGuid() },
            ValidationStatus = DetectedAnomaly.StatusInReview,
            Category = new DefectCategory { Id = 1, CategoryCode = "BN", CategoryName = "Tổ chim", SeverityWeight = 2 }
        };
        anomaly.Media.TowerId = anomaly.TowerId;
        var anomalyRepo = new Mock<IAnomalyRepository>();
        anomalyRepo.Setup(r => r.GetByIdWithDetailAsync(anomaly.Id)).ReturnsAsync(anomaly);
        var missionRepo = new Mock<IGenericRepository<Mission>>();
        missionRepo.Setup(r => r.GetByIdAsync(missionId, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Mission { Id = missionId, ManagerId = managerId });
        var notifications = new List<Notification>();
        var outbox = new List<OutboxMessage>();
        var currentUser = new Mock<ICurrentUserServices>();
        currentUser.Setup(c => c.UserId).Returns(Guid.NewGuid());

        var handler = new ReviewMissionAiDetectionCommandHandler(
            anomalyRepo.Object, Mock.Of<IUnitOfWork>(), currentUser.Object, AccessPolicyStub.AllowAll(),
            Collecting(outbox).Object, Mock.Of<IEventPublisher>(),
            ticketRepository: Collecting(new List<MaintenanceTicket>()).Object,
            missionRepository: missionRepo.Object,
            notificationRepository: Collecting(notifications).Object);

        await handler.Handle(new ReviewMissionAiDetectionCommand { MissionId = missionId, DetectionId = anomaly.Id, Decision = "Confirmed" }, CancellationToken.None);

        var notification = notifications.Should().ContainSingle(n => n.UserId == managerId).Subject;
        var pushes = outbox.Where(m => m.MessageType == nameof(NotificationPushEvent))
            .Select(m => JsonSerializer.Deserialize<NotificationPushEvent>(m.Payload)!)
            .ToList();
        pushes.Should().ContainSingle(p => p.UserId == managerId).Which.NotificationId.Should().Be(notification.Id);
    }

    private static Mock<IGenericRepository<T>> Collecting<T>(List<T> store) where T : class
    {
        var repo = new Mock<IGenericRepository<T>>();
        repo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<T, bool>>>(), It.IsAny<bool>()))
            .ReturnsAsync((Expression<Func<T, bool>> pred, bool _) => store.Where(pred.Compile()).ToList());
        repo.Setup(r => r.AddAsync(It.IsAny<T>())).Callback<T>(store.Add).ReturnsAsync((T item) => item);
        return repo;
    }
}

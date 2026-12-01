using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ReviewMissionAiDetection;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Tests.Common;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// Luồng duyệt qua AIInspectionService: phiếu tự sinh luôn Open và chỉ báo Manager của nhiệm vụ để giao (BRL-09, Human Owner
/// chốt 01/12); phiếu Emergency mang loại khẩn để NotificationService gửi thêm email.
/// </summary>
public class ReviewTicketNotificationTests
{
    private static Mock<IGenericRepository<T>> CollectingRepo<T>(List<T> store) where T : class
    {
        var repo = new Mock<IGenericRepository<T>>();
        repo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<T, bool>>>(), It.IsAny<bool>()))
            .ReturnsAsync((Expression<Func<T, bool>> pred, bool _) => store.Where(pred.Compile()).ToList());
        repo.Setup(r => r.AddAsync(It.IsAny<T>()))
            .Callback<T>(store.Add)
            .ReturnsAsync((T item) => item);
        return repo;
    }

    [Fact]
    public async Task ConfirmEmergency_NotifiesOnlyManager_WithEmergencyType_TicketOpen()
    {
        var missionId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = Guid.NewGuid() };
        var anomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(),
            MediaId = mediaId,
            Media = new InspectionMedia { Id = mediaId, MissionId = missionId, TowerId = tower.Id },
            Tower = tower,
            TowerId = tower.Id,
            ValidationStatus = DetectedAnomaly.StatusInReview,
            Category = new DefectCategory { Id = 1, CategoryCode = "WF", CategoryName = "Wildfire", IsEmergencyClass = true, SeverityWeight = 5 }
        };
        var anomalyRepo = new Mock<IAnomalyRepository>();
        anomalyRepo.Setup(r => r.GetByIdWithDetailAsync(anomaly.Id)).ReturnsAsync(anomaly);

        var missionRepo = new Mock<IGenericRepository<Mission>>();
        missionRepo.Setup(r => r.GetByIdAsync(missionId, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Mission { Id = missionId, ManagerId = managerId });

        var tickets = new List<MaintenanceTicket>();
        var notifications = new List<Notification>();
        var outbox = new List<OutboxMessage>();

        var currentUser = new Mock<ICurrentUserServices>();
        currentUser.Setup(c => c.UserId).Returns(Guid.NewGuid());

        var handler = new ReviewMissionAiDetectionCommandHandler(
            anomalyRepo.Object,
            Mock.Of<IUnitOfWork>(),
            currentUser.Object,
            AccessPolicyStub.AllowAll(),
            CollectingRepo(outbox).Object,
            Mock.Of<IEventPublisher>(),
            ticketRepository: CollectingRepo(tickets).Object,
            missionRepository: missionRepo.Object,
            notificationRepository: CollectingRepo(notifications).Object);

        await handler.Handle(new ReviewMissionAiDetectionCommand
        {
            MissionId = missionId,
            DetectionId = anomaly.Id,
            Decision = "Confirmed",
            OverrideSeverity = "Critical"
        }, CancellationToken.None);

        var ticket = tickets.Should().ContainSingle().Subject;
        ticket.Status.Should().Be(MaintenanceTicket.StatusOpen);
        ticket.TechnicianId.Should().BeNull();
        notifications.Should().ContainSingle(n => n.UserId == managerId &&
            n.Type == NotificationTypes.WithUrgency(NotificationTypes.MaintenanceTicketCreated, true));
        notifications.Should().OnlyContain(n => n.ReferenceId == ticket.Id && n.ReferenceType == NotificationTypes.MaintenanceTicketReference);
        outbox.Should().NotContain(m => m.MessageType == nameof(MaintenanceTicketAssignedEvent));
    }
}

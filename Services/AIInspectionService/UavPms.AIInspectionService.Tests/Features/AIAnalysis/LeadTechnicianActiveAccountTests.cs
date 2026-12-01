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
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// FR-013 (luồng duyệt qua AIInspectionService) cùng luật với OperationsService: phiếu tự sinh giao cho Technician đầu tiên
/// theo thứ tự phân công nhưng bỏ qua tài khoản không Active; không còn ai thì phiếu để Open cho Manager giao.
/// </summary>
public class LeadTechnicianActiveAccountTests
{
    [Fact]
    public async Task InactiveFirstTechnician_IsSkipped_TicketGoesToNextActiveOne()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        var ticket = await ApproveAsync(
            (first, "Inactive", DateTime.UtcNow.AddHours(-2)),
            (second, "Active", DateTime.UtcNow.AddHours(-1)));

        ticket.TechnicianId.Should().Be(second);
        ticket.Status.Should().Be(MaintenanceTicket.StatusAssigned);
    }

    [Fact]
    public async Task NoActiveTechnician_LeavesTicketOpen()
    {
        var ticket = await ApproveAsync((Guid.NewGuid(), "Suspended", DateTime.UtcNow.AddHours(-1)));

        ticket.TechnicianId.Should().BeNull();
        ticket.Status.Should().Be(MaintenanceTicket.StatusOpen);
    }

    [Fact]
    public async Task ActiveTechnicianOutsideTicketRegion_IsSkipped()
    {
        var outside = Guid.NewGuid();
        var inside = Guid.NewGuid();
        var ticket = await ApproveAsync(
            (outside, "Active", DateTime.UtcNow.AddHours(-2), false),
            (inside, "Active", DateTime.UtcNow.AddHours(-1), true));

        ticket.TechnicianId.Should().Be(inside);
    }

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

    private static Task<MaintenanceTicket> ApproveAsync(params (Guid Id, string Status, DateTime AssignedAt)[] technicians) =>
        ApproveAsync(technicians.Select(t => (t.Id, t.Status, t.AssignedAt, true)).ToArray());

    private static async Task<MaintenanceTicket> ApproveAsync(params (Guid Id, string Status, DateTime AssignedAt, bool InRegion)[] technicians)
    {
        var missionId = Guid.NewGuid();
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
            Category = new DefectCategory { Id = 1, CategoryCode = "BN", CategoryName = "Tổ chim", SeverityWeight = 2 }
        };
        var anomalyRepo = new Mock<IAnomalyRepository>();
        anomalyRepo.Setup(r => r.GetByIdWithDetailAsync(anomaly.Id)).ReturnsAsync(anomaly);
        var missionRepo = new Mock<IGenericRepository<Mission>>();
        missionRepo.Setup(r => r.GetByIdAsync(missionId, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Mission { Id = missionId, ManagerId = Guid.NewGuid() });

        var assignments = technicians.Select(t => new MissionAssignment
        {
            MissionId = missionId, UserId = t.Id, AssignmentRole = MissionAssignment.TechnicianRole, AssignedAt = t.AssignedAt
        }).ToList();
        var users = technicians.Select(t => new User { Id = t.Id, FullName = "Technician", Status = t.Status }).ToList();
        var scopes = technicians.Where(t => t.InRegion)
            .Select(t => new UserGeographicScope { UserId = t.Id, RegionId = tower.RegionId }).ToList();
        var tickets = new List<MaintenanceTicket>();
        var currentUser = new Mock<ICurrentUserServices>();
        currentUser.Setup(c => c.UserId).Returns(Guid.NewGuid());

        var handler = new ReviewMissionAiDetectionCommandHandler(
            anomalyRepo.Object,
            Mock.Of<IUnitOfWork>(),
            currentUser.Object,
            AccessPolicyStub.AllowAll(),
            CollectingRepo(new List<OutboxMessage>()).Object,
            Mock.Of<IEventPublisher>(),
            ticketRepository: CollectingRepo(tickets).Object,
            missionRepository: missionRepo.Object,
            assignmentRepository: CollectingRepo(assignments).Object,
            notificationRepository: CollectingRepo(new List<Notification>()).Object,
            userRepository: CollectingRepo(users).Object,
            userScopeRepository: CollectingRepo(scopes).Object);

        await handler.Handle(new ReviewMissionAiDetectionCommand
        {
            MissionId = missionId, DetectionId = anomaly.Id, Decision = "Confirmed"
        }, CancellationToken.None);

        return tickets.Should().ContainSingle().Subject;
    }
}

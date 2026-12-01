using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Queries.GetMissionAiDetections;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Interfaces;

namespace UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ReviewMissionAiDetection;

public class ReviewMissionAiDetectionCommandHandler
    : IRequestHandler<ReviewMissionAiDetectionCommand, MissionAiDetectionDto>
{
    private readonly IAnomalyRepository _anomalyRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserServices _currentUser;
    private readonly IMissionAccessPolicy _accessPolicy;
    private readonly IGenericRepository<OutboxMessage>? _outboxRepository;
    private readonly IEventPublisher? _eventPublisher;
    private readonly IGenericRepository<EmergencyAlert>? _alertRepository;
    private readonly IGenericRepository<MaintenanceTicket>? _ticketRepository;
    private readonly IGenericRepository<Mission>? _missionRepository;
    private readonly ISystemSettingService? _systemSettingService;
    private readonly IGenericRepository<MissionAssignment>? _assignmentRepository;
    private readonly IGenericRepository<Notification>? _notificationRepository;
    private readonly IGenericRepository<User>? _userRepository;
    private readonly IGenericRepository<UserGeographicScope>? _userScopeRepository;
    private readonly IGenericRepository<Tower>? _towerRepository;

    [ActivatorUtilitiesConstructor]
    public ReviewMissionAiDetectionCommandHandler(
        IAnomalyRepository anomalyRepository,
        IUnitOfWork unitOfWork,
        ICurrentUserServices currentUser,
        IMissionAccessPolicy accessPolicy,
        IGenericRepository<OutboxMessage> outboxRepository,
        IEventPublisher eventPublisher,
        IGenericRepository<EmergencyAlert>? alertRepository = null,
        IGenericRepository<MaintenanceTicket>? ticketRepository = null,
        IGenericRepository<Mission>? missionRepository = null,
        ISystemSettingService? systemSettingService = null,
        IGenericRepository<MissionAssignment>? assignmentRepository = null,
        IGenericRepository<Notification>? notificationRepository = null,
        IGenericRepository<User>? userRepository = null, IGenericRepository<UserGeographicScope>? userScopeRepository = null,
        IGenericRepository<Tower>? towerRepository = null)
    {
        _anomalyRepository = anomalyRepository;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _accessPolicy = accessPolicy;
        _outboxRepository = outboxRepository;
        _eventPublisher = eventPublisher;
        _alertRepository = alertRepository;
        _ticketRepository = ticketRepository;
        _missionRepository = missionRepository;
        _systemSettingService = systemSettingService;
        _assignmentRepository = assignmentRepository;
        _notificationRepository = notificationRepository;
        _userRepository = userRepository;
        _userScopeRepository = userScopeRepository;
        _towerRepository = towerRepository;
    }

    public ReviewMissionAiDetectionCommandHandler(
        IAnomalyRepository anomalyRepository,
        IUnitOfWork unitOfWork,
        ICurrentUserServices currentUser,
        IMissionAccessPolicy accessPolicy)
        : this(anomalyRepository, unitOfWork, currentUser, accessPolicy, null!, null!, null, null, null) { }

    public async Task<MissionAiDetectionDto> Handle(
        ReviewMissionAiDetectionCommand request,
        CancellationToken cancellationToken)
    {
        var anomaly = await _anomalyRepository.GetByIdWithDetailAsync(request.DetectionId);
        if (anomaly == null)
        {
            throw new KeyNotFoundException($"Detected anomaly with ID '{request.DetectionId}' was not found.");
        }

        if (request.MissionId != Guid.Empty && (anomaly.Media == null || anomaly.Media.MissionId != request.MissionId))
        {
            throw new KeyNotFoundException($"Detected anomaly with ID '{request.DetectionId}' was not found in mission '{request.MissionId}'.");
        }

        // Duyệt defect: SystemAdmin, Analyst được giao hoặc Analyst của vùng nhiệm vụ (spec §4).
        if (!await _accessPolicy.CanReviewAsync(anomaly.Media?.Mission))
        {
            throw new ForbiddenException("DEFECT_REVIEW_DENIED");
        }

        if (anomaly.SupersededById.HasValue)
        {
            throw new BusinessRuleException("ANOMALY_SUPERSEDED",
                "Superseded detections cannot be reviewed.");
        }

        if (!anomaly.IsAwaitingReview)
        {
            throw new BusinessRuleException("ANOMALY_NOT_IN_REVIEW",
                $"Detection is '{anomaly.ValidationStatus}'; only detections in review can be confirmed or rejected.");
        }

        if (!DetectedAnomaly.TryParseReviewDecision(request.Decision, out var isApproved))
        {
            throw new BusinessRuleException("INVALID_REVIEW_STATUS",
                "Decision must be either 'Confirmed' ('Accepted'/'Approved') or 'Rejected'.");
        }

        var publishConfirmed = isApproved && anomaly.ValidationStatus != DetectedAnomaly.StatusConfirmed;
        string? createdTaskId = null;

        if (isApproved)
        {
            // ERD v2.2: an anomaly must be linked to a tower before it can be Confirmed.
            anomaly.TowerId ??= request.TowerId ?? anomaly.Media?.TowerId;
            if (anomaly.TowerId == null)
                throw new BusinessRuleException("TOWER_REQUIRED", "The detection must be linked to a tower before it can be confirmed.");

            anomaly.Confirm(_currentUser.UserId, request.Notes, request.AnalystFeedbackJson);

            var isEmergency = anomaly.IsEmergencySeverity(request.OverrideSeverity);
            var now = DateTime.UtcNow;

            // FR-005: defect của nhiệm vụ standalone không sinh cảnh báo hay phiếu bảo trì vận hành.
            var isOperational = !MissionCodes.IsStandalone(anomaly.Media?.Mission?.MissionCode);

            // Spec §2 / FR-013: không sinh EmergencyAlert legacy; mức khẩn là thuộc tính của defect và phiếu bảo trì.

            // Ensure Open MaintenanceTicket exists (unassigned technician; Manager assigns later in MF04)
            if (isOperational && _ticketRepository != null)
            {
                var existingTickets = await _ticketRepository.FindAsync(
                    t => t.AnomalyId == anomaly.Id && !t.IsDeleted);
                var existingTicket = existingTickets?.FirstOrDefault();
                if (existingTicket == null)
                {
                    var missionId = request.MissionId != Guid.Empty
                        ? request.MissionId
                        : (anomaly.Media?.MissionId ?? Guid.Empty);
                    var mission = (_missionRepository != null && missionId != Guid.Empty)
                        ? await _missionRepository.GetByIdAsync(missionId, false, cancellationToken)
                        : null;
                    var managerId = mission?.ManagerId ?? _currentUser.UserId;

                    var priority = isEmergency
                        ? MaintenanceTicket.PriorityEmergency
                        : (string.Equals(request.OverrideSeverity, "Low", StringComparison.OrdinalIgnoreCase)
                            ? MaintenanceTicket.PriorityLow
                            : MaintenanceTicket.PriorityHigh);

                    var defaultSlaDays = isEmergency ? 1 : 7;
                    var slaSettingKey = isEmergency
                        ? SettingKeys.MaintenanceEmergencySlaDays
                        : SettingKeys.MaintenanceStandardSlaDays;
                    var configuredSlaDays = _systemSettingService != null
                        ? await _systemSettingService.GetIntAsync(slaSettingKey, defaultSlaDays, cancellationToken)
                        : defaultSlaDays;
                    var slaDays = configuredSlaDays > 0 ? configuredSlaDays : defaultSlaDays;

                    // FR-013: giao ngay cho Technician hợp lệ đầu tiên của nhiệm vụ; không có thì để Open cho Manager giao.
                    var tower = anomaly.Tower;
                    if (tower == null && anomaly.TowerId is Guid towerId && _towerRepository != null)
                        tower = await _towerRepository.GetByIdAsync(towerId, false, cancellationToken);
                    var ticketRegionId = tower?.RegionId;
                    var leadTechnicianId = await LeadTechnicianIdAsync(missionId, ticketRegionId);
                    var ticket = new MaintenanceTicket
                    {
                        Id = Guid.NewGuid(),
                        TicketCode = $"TKT-{now:yyyyMMdd}-{RandomNumberGenerator.GetInt32(1000, 10000)}",
                        AnomalyId = anomaly.Id,
                        ManagerId = managerId,
                        TechnicianId = leadTechnicianId,
                        AssignedAt = leadTechnicianId.HasValue ? now : null,
                        Status = leadTechnicianId.HasValue ? MaintenanceTicket.StatusAssigned : MaintenanceTicket.StatusOpen,
                        Priority = priority,
                        Description = MaintenanceTicketDescription.FromDefectName(anomaly.Category?.CategoryName),
                        DueDate = now.AddDays(slaDays),
                        CreatedAt = now
                    };
                    await _ticketRepository.AddAsync(ticket);
                    await NotifyTicketCreatedAsync(ticket, anomaly.TowerId, now);
                    createdTaskId = ticket.Id.ToString();
                }
                else
                {
                    createdTaskId = existingTicket.Id.ToString();
                }
            }

            if (publishConfirmed && _outboxRepository != null)
            {
                var confirmedEvent = CreateConfirmedEvent(anomaly);
                await _outboxRepository.AddAsync(new OutboxMessage
                {
                    Id = Guid.NewGuid(),
                    MessageType = nameof(DefectDetectedEvent),
                    Payload = JsonSerializer.Serialize(confirmedEvent),
                    OccurredAt = now
                });
            }
        }
        else
        {
            // FR-011: từ chối phải có lý do để kết quả duyệt bất biến còn truy vết được.
            if (string.IsNullOrWhiteSpace(request.Notes))
                throw new BusinessRuleException("REJECT_REASON_REQUIRED", "A reason is required to reject an anomaly.");
            anomaly.Reject(_currentUser.UserId, request.Notes, request.AnalystFeedbackJson);

            // Resolve any Open EmergencyAlert for a rejected false-positive anomaly
            if (_alertRepository != null)
            {
                var activeAlerts = await _alertRepository.FindAsync(
                    a => a.AnomalyId == anomaly.Id && a.Status == "Open" && !a.IsDeleted, track: true);
                if (activeAlerts != null)
                {
                    var now = DateTime.UtcNow;
                    foreach (var activeAlert in activeAlerts)
                    {
                        activeAlert.Status = "Resolved";
                        activeAlert.ResolvedAt = now;
                        activeAlert.ReviewedById = _currentUser.UserId;
                        if (!string.IsNullOrWhiteSpace(request.Notes))
                        {
                            activeAlert.Notes = request.Notes;
                        }
                        activeAlert.UpdatedAt = now;
                        await _alertRepository.UpdateAsync(activeAlert);
                    }
                }
            }
        }

        await _anomalyRepository.UpdateAsync(anomaly);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (publishConfirmed && _outboxRepository == null && _eventPublisher != null)
            await _eventPublisher.PublishAsync(CreateConfirmedEvent(anomaly));

        var dto = MissionAiDetectionMapper.MapDetection(anomaly);
        dto.MaintenanceTaskId = createdTaskId;
        return dto;
    }

    private static DefectDetectedEvent CreateConfirmedEvent(DetectedAnomaly anomaly) => new()
    {
        InspectionId = anomaly.Media?.MissionId ?? Guid.Empty,
        RecordId = anomaly.Id,
        MissionId = anomaly.Media?.MissionId ?? Guid.Empty,
        ImageUrl = anomaly.ImageUrl ?? anomaly.Media?.FileUrl ?? string.Empty,
        IsDefect = true,
        DefectType = anomaly.Category?.CategoryName ?? anomaly.CategoryId.ToString(),
        DetectedAt = anomaly.ValidatedAt ?? DateTime.UtcNow
    };

    /// <summary>
    /// FR-013 (BRL-09): Technician đầu tiên của nhiệm vụ theo thứ tự phân công bất biến (AssignedAt, rồi Id),
    /// chỉ xét assignment Active vai trò TECHNICIAN. Cùng luật với OperationsService.
    /// </summary>
    /// <summary>
    /// Spec Luồng 5 mục 3: phiếu tự sinh khi duyệt defect báo Technician được gán và Manager của nhiệm vụ, cùng transaction
    /// với phiếu. Sự kiện outbox của Technician do OperationsService dispatch để NotificationService đẩy SignalR cho đúng
    /// thông báo này (giống luồng duyệt phía Operations).
    /// </summary>
    private async Task NotifyTicketCreatedAsync(MaintenanceTicket ticket, Guid? towerId, DateTime now)
    {
        if (_notificationRepository == null)
            return;

        var isEmergency = ticket.Priority == MaintenanceTicket.PriorityEmergency;
        if (ticket.TechnicianId is Guid technicianId)
        {
            await _notificationRepository.AddAsync(new Notification
            {
                UserId = technicianId,
                Title = "Phiếu bảo trì mới",
                Body = $"Bạn được giao phiếu bảo trì {ticket.TicketCode}.",
                Type = NotificationTypes.WithUrgency(NotificationTypes.MaintenanceAssigned, isEmergency),
                ReferenceType = NotificationTypes.MaintenanceTicketReference,
                ReferenceId = ticket.Id
            });

            if (_outboxRepository != null)
            {
                var assignedEvent = new MaintenanceTicketAssignedEvent
                {
                    EventId = Guid.NewGuid(),
                    TicketId = ticket.Id,
                    TicketCode = ticket.TicketCode,
                    Title = $"Phiếu bảo trì {ticket.TicketCode}",
                    TowerId = towerId ?? Guid.Empty,
                    AssignedToUserId = technicianId,
                    Priority = ticket.Priority,
                    AnomalyDescription = ticket.Description,
                    AssignedAt = now
                };
                await _outboxRepository.AddAsync(assignedEvent.ToOutboxMessage());
            }
        }

        // Không có nhiệm vụ thì ManagerId rơi về người duyệt; không tự báo cho chính người vừa thao tác.
        if (ticket.ManagerId == _currentUser.UserId)
            return;

        var assignment = ticket.TechnicianId.HasValue
            ? "đã tự giao cho kỹ thuật viên của nhiệm vụ"
            : "chưa có kỹ thuật viên, cần giao phiếu";
        await _notificationRepository.AddAsync(new Notification
        {
            UserId = ticket.ManagerId,
            Title = "Phiếu bảo trì tự sinh",
            Body = $"Phiếu bảo trì {ticket.TicketCode} được tạo từ khuyết tật đã duyệt, {assignment}.",
            Type = NotificationTypes.WithUrgency(NotificationTypes.MaintenanceTicketCreated, isEmergency),
            ReferenceType = NotificationTypes.MaintenanceTicketReference,
            ReferenceId = ticket.Id
        });
    }

    private async Task<Guid?> LeadTechnicianIdAsync(Guid missionId, Guid? ticketRegionId)
    {
        if (_assignmentRepository == null || _userScopeRepository == null || _userRepository == null ||
            missionId == Guid.Empty || ticketRegionId is not Guid regionId)
            return null;

        var technicians = await _assignmentRepository.FindAsync(a =>
            a.MissionId == missionId &&
            a.Status == MissionAssignment.ActiveStatus &&
            a.AssignmentRole.ToUpper() == MissionAssignment.TechnicianRole);
        // Cùng luật với OperationsService: bỏ qua tài khoản bị khóa / không Active để phiếu không treo ở người không làm được.
        var technicianIds = technicians.Select(a => a.UserId).ToList();
        var users = await _userRepository.FindAsync(u => technicianIds.Contains(u.Id) && (u.Status == "Active" || u.Status == "Enabled"));
        var activeUserIds = users.Select(u => u.Id).ToHashSet();
        var scopes = await _userScopeRepository.FindAsync(s => s.RegionId == regionId && technicianIds.Contains(s.UserId));
        var scopedUsers = scopes.Select(s => s.UserId).ToHashSet();
        return technicians
            .Where(a => scopedUsers.Contains(a.UserId) && activeUserIds.Contains(a.UserId))
            .OrderBy(a => a.AssignedAt)
            .ThenBy(a => a.Id)
            .Select(a => (Guid?)a.UserId)
            .FirstOrDefault();
    }

}

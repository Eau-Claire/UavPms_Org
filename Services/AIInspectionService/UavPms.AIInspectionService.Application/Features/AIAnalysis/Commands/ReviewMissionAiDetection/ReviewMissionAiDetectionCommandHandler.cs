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
using UavPms.AIInspectionService.Application.Features.FieldReports;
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
    private readonly IGenericRepository<Notification>? _notificationRepository;
    private readonly IGenericRepository<Span>? _spanRepository;
    private readonly IUserRepository? _userRepository;
    private readonly IGenericRepository<Tower>? _towerRepository;
    private readonly IGenericRepository<TransmissionLine>? _lineRepository;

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
        IGenericRepository<Notification>? notificationRepository = null,
        IGenericRepository<Span>? spanRepository = null,
        IUserRepository? userRepository = null,
        IGenericRepository<Tower>? towerRepository = null,
        IGenericRepository<TransmissionLine>? lineRepository = null)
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
        _notificationRepository = notificationRepository;
        _spanRepository = spanRepository;
        _userRepository = userRepository;
        _towerRepository = towerRepository;
        _lineRepository = lineRepository;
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

        // Duyệt defect: hỗ trợ cả defect Mission (Analyst được giao + vùng) và báo lỗi hiện trường (Analyst vùng trực tiếp).
        if (!await _accessPolicy.CanAccessAnomalyAsync(anomaly, requireReviewPermission: true))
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
            var resolvedRegionId = await ApplyAndValidateAssetXorAsync(anomaly, request, cancellationToken);
            anomaly.Confirm(_currentUser.UserId, request.Notes, request.AnalystFeedbackJson);

            var isEmergency = anomaly.IsEmergencySeverity(request.OverrideSeverity);
            var now = DateTime.UtcNow;

            // FR-005: defect của nhiệm vụ standalone không sinh phiếu bảo trì; báo lỗi hiện trường luôn vận hành.
            var isOperational = anomaly.Media?.Mission != null
                ? !MissionCodes.IsStandalone(anomaly.Media.Mission.MissionCode)
                : anomaly.ReportedById.HasValue || request.MissionId != Guid.Empty;

            if (isOperational && _ticketRepository != null)
            {
                createdTaskId = await EnsureOpenMaintenanceTicketAsync(anomaly, request, isEmergency, resolvedRegionId, now, cancellationToken);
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
            if (string.IsNullOrWhiteSpace(request.Notes))
                throw new BusinessRuleException("REJECT_REASON_REQUIRED", "A reason is required to reject an anomaly.");
            anomaly.Reject(_currentUser.UserId, request.Notes, request.AnalystFeedbackJson);
            await ResolveLegacyAlertsAsync(anomaly.Id);
        }

        await _anomalyRepository.UpdateAsync(anomaly);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (publishConfirmed && _outboxRepository == null && _eventPublisher != null)
            await _eventPublisher.PublishAsync(CreateConfirmedEvent(anomaly));

        var dto = MissionAiDetectionMapper.MapDetection(anomaly);
        dto.MaintenanceTaskId = createdTaskId;
        return dto;
    }

    private async Task<Guid?> ApplyAndValidateAssetXorAsync(
        DetectedAnomaly anomaly,
        ReviewMissionAiDetectionCommand request,
        CancellationToken ct)
    {
        if (request.TowerId.HasValue && request.SpanId.HasValue)
            throw new BusinessRuleException("ASSET_XOR_REQUIRED", "Specify either towerId or spanId, not both.");

        if (request.SpanId.HasValue)
        {
            var regionId = await ValidateSpanAssetAsync(anomaly, request.SpanId.Value, ct);
            anomaly.SpanId = request.SpanId;
            anomaly.TowerId = null;
            anomaly.TargetAssetType = DetectedAnomaly.AssetTypeSpan;
            return regionId;
        }

        if (request.TowerId.HasValue)
        {
            var regionId = await ValidateTowerAssetAsync(anomaly, request.TowerId.Value, ct);
            anomaly.TowerId = request.TowerId;
            anomaly.SpanId = null;
            anomaly.TargetAssetType = DetectedAnomaly.AssetTypeTower;
            return regionId;
        }

        if (!anomaly.TowerId.HasValue && !anomaly.SpanId.HasValue)
        {
            if (anomaly.Media?.TowerId.HasValue == true)
            {
                anomaly.TowerId = anomaly.Media.TowerId;
                anomaly.TargetAssetType = DetectedAnomaly.AssetTypeTower;
                return await ValidateTowerAssetAsync(anomaly, anomaly.TowerId.Value, ct);
            }

            throw new BusinessRuleException("TOWER_REQUIRED", "The detection must be linked to a tower or span before it can be confirmed.");
        }

        if (anomaly.TowerId.HasValue && anomaly.SpanId.HasValue)
            throw new BusinessRuleException("ASSET_XOR_REQUIRED", "An anomaly cannot link to both a tower and a span.");

        anomaly.TargetAssetType = anomaly.TowerId.HasValue ? DetectedAnomaly.AssetTypeTower : DetectedAnomaly.AssetTypeSpan;
        return anomaly.TowerId.HasValue
            ? anomaly.Tower?.RegionId ?? await ResolveTowerRegionAsync(anomaly.TowerId.Value, ct)
            : anomaly.Span?.TransmissionLine?.RegionId ?? await ResolveSpanRegionAsync(anomaly.SpanId!.Value, ct);
    }

    private async Task<Guid?> ValidateTowerAssetAsync(DetectedAnomaly anomaly, Guid towerId, CancellationToken ct)
    {
        if (_towerRepository == null)
            return anomaly.Tower?.Id == towerId ? anomaly.Tower.RegionId : null;

        var tower = await _towerRepository.GetByIdAsync(towerId, false, ct);
        if (tower == null || tower.IsDeleted)
            throw new KeyNotFoundException($"Tower '{towerId}' was not found.");
        if (!tower.IsActive)
            throw new BusinessRuleException("ASSET_INACTIVE", "Target tower is inactive.");

        await EnsureTargetRegionAllowedAsync(anomaly, tower.RegionId);
        return tower.RegionId;
    }

    private async Task<Guid?> ValidateSpanAssetAsync(DetectedAnomaly anomaly, Guid spanId, CancellationToken ct)
    {
        if (_spanRepository == null)
            return anomaly.Span?.Id == spanId ? anomaly.Span.TransmissionLine?.RegionId : null;

        var span = await _spanRepository.GetByIdAsync(spanId, false, ct);
        if (span == null || span.IsDeleted)
            throw new KeyNotFoundException($"Span '{spanId}' was not found.");
        if (!span.IsActive)
            throw new BusinessRuleException("ASSET_INACTIVE", "Target span is inactive.");

        var regionId = span.TransmissionLine?.RegionId ?? await ResolveSpanRegionAsync(span.Id, ct, span.TransmissionLineId);
        if (regionId.HasValue)
            await EnsureTargetRegionAllowedAsync(anomaly, regionId.Value);

        return regionId;
    }

    private async Task EnsureTargetRegionAllowedAsync(DetectedAnomaly anomaly, Guid targetRegionId)
    {
        if (!await _accessPolicy.IsInDirectRegionAsync(targetRegionId))
            throw new ForbiddenException("REGION_OUTSIDE_SCOPE");

        if (anomaly.Media?.Mission?.RegionId is Guid missionRegionId &&
            missionRegionId != Guid.Empty &&
            targetRegionId != missionRegionId)
        {
            throw new BusinessRuleException("ASSET_REGION_MISMATCH", "Target asset must belong to the mission's region.");
        }
    }

    private async Task<Guid?> ResolveTowerRegionAsync(Guid towerId, CancellationToken ct) =>
        _towerRepository == null ? null : (await _towerRepository.GetByIdAsync(towerId, false, ct))?.RegionId;

    private async Task<Guid?> ResolveSpanRegionAsync(Guid spanId, CancellationToken ct, Guid? knownLineId = null)
    {
        if (_lineRepository == null)
            return null;

        var lineId = knownLineId;
        if (!lineId.HasValue && _spanRepository != null)
            lineId = (await _spanRepository.GetByIdAsync(spanId, false, ct))?.TransmissionLineId;
        if (!lineId.HasValue)
            return null;

        var line = await _lineRepository.GetByIdAsync(lineId.Value, false, ct);
        if (line == null || line.IsDeleted)
            throw new KeyNotFoundException($"TransmissionLine '{lineId}' was not found.");
        return line.RegionId;
    }

    private async Task<string> EnsureOpenMaintenanceTicketAsync(
        DetectedAnomaly anomaly,
        ReviewMissionAiDetectionCommand request,
        bool isEmergency,
        Guid? resolvedRegionId,
        DateTime now,
        CancellationToken ct)
    {
        var existingTickets = await _ticketRepository!.FindAsync(
            t => t.AnomalyId == anomaly.Id && !t.IsDeleted);
        var existingTicket = existingTickets?.FirstOrDefault();
        if (existingTicket != null)
            return existingTicket.Id.ToString();

        var missionId = request.MissionId != Guid.Empty
            ? request.MissionId
            : (anomaly.Media?.MissionId ?? Guid.Empty);
        var mission = (_missionRepository != null && missionId != Guid.Empty)
            ? await _missionRepository.GetByIdAsync(missionId, false, ct)
            : null;

        var managerId = await ResolveTicketManagerIdAsync(mission, anomaly, resolvedRegionId, ct);
        var priority = ResolveTicketPriority(anomaly, request.OverrideSeverity, isEmergency);

        var defaultSlaDays = isEmergency ? FieldReportRules.DefaultEmergencySlaDays : FieldReportRules.DefaultStandardSlaDays;
        var slaSettingKey = isEmergency
            ? SettingKeys.MaintenanceEmergencySlaDays
            : SettingKeys.MaintenanceStandardSlaDays;
        var configuredSlaDays = _systemSettingService != null
            ? await _systemSettingService.GetIntAsync(slaSettingKey, defaultSlaDays, ct)
            : defaultSlaDays;
        var slaDays = configuredSlaDays > 0 ? configuredSlaDays : defaultSlaDays;

        // BRL-09 & BE-REQ-203 (supersede FR-013): phiếu tự sinh luôn Open, TechnicianId = null.
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(),
            TicketCode = $"TKT-{now:yyyyMMdd}-{RandomNumberGenerator.GetInt32(1000, 10000)}",
            AnomalyId = anomaly.Id,
            MissionId = mission?.Id,
            ProjectId = mission?.ProjectId,
            ManagerId = managerId,
            TechnicianId = null,
            Status = MaintenanceTicket.StatusOpen,
            Priority = priority,
            Description = MaintenanceTicketDescription.FromDefectName(anomaly.Category?.CategoryName),
            DueDate = now.AddDays(slaDays),
            CreatedAt = now
        };
        await _ticketRepository.AddAsync(ticket);
        await NotifyManagerTicketCreatedAsync(ticket);
        return ticket.Id.ToString();
    }

    private async Task<Guid> ResolveTicketManagerIdAsync(Mission? mission, DetectedAnomaly anomaly, Guid? resolvedRegionId, CancellationToken ct)
    {
        if (mission != null)
            return mission.ManagerId;

        var regionId = resolvedRegionId ?? anomaly.Tower?.RegionId ?? anomaly.Span?.TransmissionLine?.RegionId;
        if (regionId.HasValue && _userRepository != null)
        {
            var managers = await _userRepository.GetActiveUserIdsByRoleInRegionAsync(regionId.Value, UserRoles.Manager, ct);
            if (managers.Count > 0)
                return managers[0];
        }

        return _currentUser.UserId;
    }

    private static string ResolveTicketPriority(DetectedAnomaly anomaly, string? overrideSeverity, bool isEmergency)
    {
        if (isEmergency)
            return MaintenanceTicket.PriorityEmergency;
        if (string.Equals(overrideSeverity, "Low", StringComparison.OrdinalIgnoreCase))
            return MaintenanceTicket.PriorityLow;
        if (string.Equals(anomaly.Severity, DetectedAnomaly.SeverityNormal, StringComparison.OrdinalIgnoreCase))
            return MaintenanceTicket.PriorityMedium;
        return MaintenanceTicket.PriorityHigh;
    }

    private async Task ResolveLegacyAlertsAsync(Guid anomalyId)
    {
        if (_alertRepository == null)
            return;

        var activeAlerts = await _alertRepository.FindAsync(
            a => a.AnomalyId == anomalyId && a.Status == "Open" && !a.IsDeleted, track: true);
        if (activeAlerts == null)
            return;

        var now = DateTime.UtcNow;
        foreach (var activeAlert in activeAlerts)
        {
            activeAlert.Status = "Resolved";
            activeAlert.ResolvedAt = now;
            activeAlert.ReviewedById = _currentUser.UserId;
            activeAlert.UpdatedAt = now;
            await _alertRepository.UpdateAsync(activeAlert);
        }
    }

    private static DefectDetectedEvent CreateConfirmedEvent(DetectedAnomaly anomaly) => new()
    {
        InspectionId = anomaly.Media?.MissionId ?? Guid.Empty,
        RecordId = anomaly.Id,
        MissionId = anomaly.Media?.MissionId ?? Guid.Empty,
        ImageUrl = anomaly.ImageUrl
            ?? anomaly.Media?.FileUrl
            ?? anomaly.AnomalyMedia.OrderBy(x => x.DisplayOrder).Select(x => x.Media?.FileUrl).FirstOrDefault()
            ?? string.Empty,
        IsDefect = true,
        DefectType = anomaly.Category?.CategoryName ?? anomaly.CategoryId.ToString(),
        DetectedAt = anomaly.ValidatedAt ?? DateTime.UtcNow
    };

    private async Task NotifyManagerTicketCreatedAsync(MaintenanceTicket ticket)
    {
        if (_notificationRepository == null || ticket.ManagerId == _currentUser.UserId)
            return;

        var isEmergency = ticket.Priority == MaintenanceTicket.PriorityEmergency;
        var notification = new Notification
        {
            UserId = ticket.ManagerId,
            Title = "Phiếu bảo trì tự sinh",
            Body = $"Phiếu bảo trì {ticket.TicketCode} được tạo từ khuyết tật đã duyệt, cần giao kỹ thuật viên.",
            Type = NotificationTypes.WithUrgency(NotificationTypes.MaintenanceTicketCreated, isEmergency),
            ReferenceType = NotificationTypes.MaintenanceTicketReference,
            ReferenceId = ticket.Id
        };
        await _notificationRepository.AddAsync(notification);
        if (_outboxRepository == null)
            return;

        var pushEvent = new NotificationPushEvent
        {
            UserId = notification.UserId,
            NotificationId = notification.Id,
            Type = notification.Type,
            Title = notification.Title,
            Body = notification.Body,
            ReferenceType = notification.ReferenceType,
            ReferenceId = notification.ReferenceId,
            SentAt = DateTime.UtcNow
        };
        await _outboxRepository.AddAsync(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            MessageType = nameof(NotificationPushEvent),
            Payload = JsonSerializer.Serialize(pushEvent),
            OccurredAt = DateTime.UtcNow
        });
    }
}

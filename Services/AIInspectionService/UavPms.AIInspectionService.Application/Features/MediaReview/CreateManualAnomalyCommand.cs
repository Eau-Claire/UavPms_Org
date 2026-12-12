using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Common;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Queries.GetMissionAiDetections;
using UavPms.AIInspectionService.Application.Features.FieldReports;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Media;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.AIInspectionService.Application.Features.MediaReview;

/// <summary>Analyst tạo lỗi thủ công trên media/frame cắt, chốt thẳng Confirmed và sinh phiếu bảo trì Open (BE-REQ-205 FR-005).</summary>
public sealed record CreateManualAnomalyCommand(
    Guid MissionId,
    Guid MediaId,
    string? TargetAssetType,
    Guid? TowerId,
    Guid? SpanId,
    string? CategoryCode,
    string? Severity,
    string? Description,
    string? BoundingBox = null) : IRequest<MissionAiDetectionDto>;

public sealed class CreateManualAnomalyCommandHandler : IRequestHandler<CreateManualAnomalyCommand, MissionAiDetectionDto>
{
    private readonly IGenericRepository<Mission> _missionRepo;
    private readonly IGenericRepository<InspectionMedia> _mediaRepo;
    private readonly IAnomalyRepository _anomalyRepo;
    private readonly IGenericRepository<Tower> _towerRepo;
    private readonly IGenericRepository<Span> _spanRepo;
    private readonly IGenericRepository<TransmissionLine> _lineRepo;
    private readonly IGenericRepository<DefectCategory> _categoryRepo;
    private readonly IGenericRepository<MaintenanceTicket> _ticketRepo;
    private readonly IUserRepository _userRepo;
    private readonly IGenericRepository<Notification> _notificationRepo;
    private readonly IGenericRepository<OutboxMessage> _outboxRepo;
    private readonly ICurrentUserServices _currentUser;
    private readonly IMissionAccessPolicy _accessPolicy;
    private readonly ISystemSettingService _settings;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMediaUrlSigner _urlSigner;

    public CreateManualAnomalyCommandHandler(
        IGenericRepository<Mission> missionRepo,
        IGenericRepository<InspectionMedia> mediaRepo,
        IAnomalyRepository anomalyRepo,
        IGenericRepository<Tower> towerRepo,
        IGenericRepository<Span> spanRepo,
        IGenericRepository<TransmissionLine> lineRepo,
        IGenericRepository<DefectCategory> categoryRepo,
        IGenericRepository<MaintenanceTicket> ticketRepo,
        IUserRepository userRepo,
        IGenericRepository<Notification> notificationRepo,
        IGenericRepository<OutboxMessage> outboxRepo,
        ICurrentUserServices currentUser,
        IMissionAccessPolicy accessPolicy,
        ISystemSettingService settings,
        IUnitOfWork unitOfWork,
        IMediaUrlSigner? urlSigner = null)
    {
        _urlSigner = urlSigner ?? NoOpMediaUrlSigner.Instance;
        _missionRepo = missionRepo;
        _mediaRepo = mediaRepo;
        _anomalyRepo = anomalyRepo;
        _towerRepo = towerRepo;
        _spanRepo = spanRepo;
        _lineRepo = lineRepo;
        _categoryRepo = categoryRepo;
        _ticketRepo = ticketRepo;
        _userRepo = userRepo;
        _notificationRepo = notificationRepo;
        _outboxRepo = outboxRepo;
        _currentUser = currentUser;
        _accessPolicy = accessPolicy;
        _settings = settings;
        _unitOfWork = unitOfWork;
    }

    public async Task<MissionAiDetectionDto> Handle(CreateManualAnomalyCommand request, CancellationToken cancellationToken)
    {
        var (mission, media) = await AnalystMediaAccessGuard.LoadAndAuthorizeAsync(
            request.MissionId, request.MediaId, _missionRepo, _mediaRepo, _accessPolicy, cancellationToken);

        // Q3: Media đã Xác nhận sạch thì khóa cứng không cho tạo lỗi mới.
        if (string.Equals(media.ReviewStatus, InspectionMediaStates.ReviewClean, StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException(
                ConflictErrorCodes.MediaLockedClean,
                "Media đã được xác nhận sạch, không thể tạo thêm khuyết tật thủ công.");
        }

        var (assetType, assetId) = FieldReportRules.ValidateAssetXor(request.TargetAssetType, request.TowerId, request.SpanId);
        var description = FieldReportRules.ValidateDescription(request.Description);
        var severity = FieldReportRules.ValidateSeverity(request.Severity);
        var boundingBox = NormalizeBoundingBox(request.BoundingBox);

        var (regionId, tower, span) = await ResolveMissionAssetAsync(mission, assetType, assetId, cancellationToken);
        var category = await ResolveCategoryAsync(request.CategoryCode);
        var riskScore = await FieldReportRules.ResolveManualRiskScoreAsync(
            category.CategoryCode, category.SeverityWeight, severity, _settings, cancellationToken);

        var now = DateTime.UtcNow;
        var anomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(),
            MediaId = media.Id,
            AnalysisRunId = null,
            TargetAssetType = assetType,
            TowerId = tower?.Id,
            SpanId = span?.Id,
            ReportedById = _currentUser.UserId == Guid.Empty ? null : _currentUser.UserId,
            Severity = severity,
            Description = description,
            CategoryId = category.Id,
            BoundingBox = boundingBox,
            ConfidenceScore = riskScore,
            FrameTimeSeconds = media.TimestampSeconds,
            ImageUrl = media.FileUrl,
            CreatedAt = now
        };
        anomaly.Confirm(_currentUser.UserId, description);
        await _anomalyRepo.AddAsync(anomaly);

        media.ReviewStatus = InspectionMediaStates.ReviewHasAnomalies;
        media.ReviewedById = _currentUser.UserId == Guid.Empty ? null : _currentUser.UserId;
        media.ReviewedAt = now;
        media.ValidationStatus = InspectionMediaStates.SyncLegacyValidationStatus(
            media.AiProcessingStatus, media.ReviewStatus);
        media.UpdatedAt = now;
        await _mediaRepo.UpdateAsync(media);

        string? createdTicketId = null;
        if (!MissionCodes.IsStandalone(mission.MissionCode))
        {
            var isEmergency = AnomalySeverityRules.IsEmergency(category.IsEmergencyClass, severity);
            var priority = isEmergency ? MaintenanceTicket.PriorityEmergency : MaintenanceTicket.PriorityMedium;
            createdTicketId = await ConfirmedAnomalySideEffects.EnsureOpenTicketAndNotifyAsync(
                anomaly, mission, regionId, priority, isEmergency, _currentUser.UserId, now,
                _ticketRepo, _userRepo, _notificationRepo, _outboxRepo, _settings, cancellationToken);
            await ConfirmedAnomalySideEffects.QueueConfirmedEventAsync(anomaly, now, _outboxRepo);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        // Chỉ gắn navigation sau SaveChangesAsync để EF Core không INSERT lại thực thể AsNoTracking.
        anomaly.Category = category;
        anomaly.Media = media;
        anomaly.Tower = tower;
        anomaly.Span = span;

        var dto = MissionAiDetectionMapper.MapDetection(anomaly, _urlSigner);
        dto.MaintenanceTaskId = createdTicketId;
        return dto;
    }

    private async Task<(Guid RegionId, Tower? Tower, Span? Span)> ResolveMissionAssetAsync(
        Mission mission, string assetType, Guid assetId, CancellationToken ct)
    {
        Guid regionId;
        Tower? tower = null;
        Span? span = null;

        if (assetType == FieldReportRules.AssetTypeTower)
        {
            tower = await _towerRepo.GetByIdAsync(assetId, false, ct);
            if (tower == null || tower.IsDeleted) throw new NotFoundException(nameof(Tower), assetId);
            if (!tower.IsActive) throw new BusinessRuleException("ASSET_INACTIVE", "Target tower is inactive.");
            regionId = tower.RegionId;
        }
        else
        {
            span = await _spanRepo.GetByIdAsync(assetId, false, ct);
            if (span == null || span.IsDeleted) throw new NotFoundException(nameof(Span), assetId);
            if (!span.IsActive) throw new BusinessRuleException("ASSET_INACTIVE", "Target span is inactive.");
            var line = await _lineRepo.GetByIdAsync(span.TransmissionLineId, false, ct);
            if (line == null || line.IsDeleted) throw new NotFoundException(nameof(TransmissionLine), span.TransmissionLineId);
            regionId = line.RegionId;
        }

        if (mission.RegionId is Guid missionRegion && missionRegion != Guid.Empty && regionId != missionRegion)
            throw new BusinessRuleException("ASSET_REGION_MISMATCH", "Target asset must belong to the mission's region.");
        if (!await _accessPolicy.IsInDirectRegionAsync(regionId))
            throw new ForbiddenException("REGION_OUTSIDE_SCOPE");

        return (regionId, tower, span);
    }

    private async Task<DefectCategory> ResolveCategoryAsync(string? categoryCode)
    {
        if (string.IsNullOrWhiteSpace(categoryCode))
            throw new BusinessRuleException("INVALID_CATEGORY", "CategoryCode is required.");

        var normalized = categoryCode.Trim();
        var matches = await _categoryRepo.FindAsync(c => c.CategoryCode.ToUpper() == normalized.ToUpper(), track: false);
        return matches?.FirstOrDefault()
            ?? throw new BusinessRuleException("INVALID_CATEGORY", $"Defect category '{normalized}' was not found.");
    }

    private static string NormalizeBoundingBox(string? rawBoundingBox)
    {
        if (string.IsNullOrWhiteSpace(rawBoundingBox))
            return "{}";
        try
        {
            using var _ = JsonDocument.Parse(rawBoundingBox);
            return rawBoundingBox.Trim();
        }
        catch (JsonException)
        {
            throw new BusinessRuleException("INVALID_BOUNDING_BOX", "BoundingBox must be valid JSON.");
        }
    }
}

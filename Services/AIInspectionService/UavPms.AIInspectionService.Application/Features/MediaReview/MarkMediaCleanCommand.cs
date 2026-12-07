using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Media;

namespace UavPms.AIInspectionService.Application.Features.MediaReview;

/// <summary>Đánh dấu media không có lỗi sau khi Analyst kiểm tra độc lập (BE-REQ-205 FR-003).</summary>
public sealed record MarkMediaCleanCommand(Guid MissionId, Guid MediaId) : IRequest<MediaReviewStatusDto>;

public sealed class MarkMediaCleanCommandHandler : IRequestHandler<MarkMediaCleanCommand, MediaReviewStatusDto>
{
    private readonly IGenericRepository<Mission> _missionRepo;
    private readonly IGenericRepository<InspectionMedia> _mediaRepo;
    private readonly IGenericRepository<DetectedAnomaly> _anomalyRepo;
    private readonly IGenericRepository<AuditLog> _auditLogRepo;
    private readonly ICurrentUserServices _currentUser;
    private readonly IMissionAccessPolicy _accessPolicy;
    private readonly IUnitOfWork _unitOfWork;

    public MarkMediaCleanCommandHandler(
        IGenericRepository<Mission> missionRepo,
        IGenericRepository<InspectionMedia> mediaRepo,
        IGenericRepository<DetectedAnomaly> anomalyRepo,
        IGenericRepository<AuditLog> auditLogRepo,
        ICurrentUserServices currentUser,
        IMissionAccessPolicy accessPolicy,
        IUnitOfWork unitOfWork)
    {
        _missionRepo = missionRepo;
        _mediaRepo = mediaRepo;
        _anomalyRepo = anomalyRepo;
        _auditLogRepo = auditLogRepo;
        _currentUser = currentUser;
        _accessPolicy = accessPolicy;
        _unitOfWork = unitOfWork;
    }

    public async Task<MediaReviewStatusDto> Handle(MarkMediaCleanCommand request, CancellationToken cancellationToken)
    {
        var (_, media) = await AnalystMediaAccessGuard.LoadAndAuthorizeAsync(
            request.MissionId, request.MediaId, _missionRepo, _mediaRepo, _accessPolicy, cancellationToken);

        // Q3: Còn bất kỳ khuyết tật chưa bị bác bỏ (Rejected) -> chặn 409.
        var unrejected = await _anomalyRepo.FindAsync(
            a => a.MediaId == media.Id && !a.IsDeleted && a.ValidationStatus != DetectedAnomaly.StatusRejected,
            track: false);
        if (unrejected.Count > 0)
        {
            throw new BusinessRuleException(
                ConflictErrorCodes.MediaHasUnrejectedAnomalies,
                "Media còn khuyết tật chưa bị bác bỏ nên không thể xác nhận sạch.");
        }

        var now = DateTime.UtcNow;
        var previousReview = media.ReviewStatus;
        var actorId = _currentUser.UserId == Guid.Empty ? (Guid?)null : _currentUser.UserId;

        media.ReviewStatus = InspectionMediaStates.ReviewClean;
        media.ReviewedById = actorId;
        media.ReviewedAt = now;
        media.ValidationStatus = InspectionMediaStates.SyncLegacyValidationStatus(
            media.AiProcessingStatus, media.ReviewStatus);
        media.UpdatedAt = now;
        await _mediaRepo.UpdateAsync(media);

        await _auditLogRepo.AddAsync(new AuditLog
        {
            Id = Guid.NewGuid(),
            UserId = actorId,
            TableName = nameof(InspectionMedia),
            RecordId = media.Id,
            ActionType = "MEDIA_MARKED_CLEAN",
            OldValues = JsonSerializer.Serialize(new { reviewStatus = previousReview }),
            NewValues = JsonSerializer.Serialize(new { reviewStatus = media.ReviewStatus, reviewedAt = now }),
            CreatedAt = now
        });

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new MediaReviewStatusDto(
            media.Id,
            media.MissionId ?? request.MissionId,
            media.Source,
            media.AiProcessingStatus,
            media.ReviewStatus,
            media.ValidationStatus,
            media.ReviewedById,
            media.ReviewedAt);
    }
}

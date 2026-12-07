using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Domain.Contracts;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Enums;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Media;
using System.Text.Json;

using UavPms.AIInspectionService.Application.Common.Security;

namespace UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.AnalyzeExistingMedia;

public class AnalyzeExistingMediaCommandHandler
    : IRequestHandler<AnalyzeExistingMediaCommand, AIAnalysisReanalysisResult>
{
    private readonly IGenericRepository<Mission> _missionRepository;
    private readonly IGenericRepository<InspectionMedia> _mediaRepository;
    private readonly IGenericRepository<AIAnalysisRun> _runRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEventPublisher _eventPublisher;
    private readonly ICurrentUserServices _currentUser;
    private readonly IMissionAccessPolicy _accessPolicy;
    private readonly ILogger<AnalyzeExistingMediaCommandHandler> _logger;
    private readonly IGenericRepository<OutboxMessage>? _outboxRepository;

    [ActivatorUtilitiesConstructor]
    public AnalyzeExistingMediaCommandHandler(
        IGenericRepository<Mission> missionRepository,
        IGenericRepository<InspectionMedia> mediaRepository,
        IGenericRepository<AIAnalysisRun> runRepository,
        IUnitOfWork unitOfWork,
        IEventPublisher eventPublisher,
        ICurrentUserServices currentUser,
        IMissionAccessPolicy accessPolicy,
        IGenericRepository<OutboxMessage> outboxRepository,
        ILogger<AnalyzeExistingMediaCommandHandler> logger)
    {
        _missionRepository = missionRepository;
        _mediaRepository = mediaRepository;
        _runRepository = runRepository;
        _unitOfWork = unitOfWork;
        _eventPublisher = eventPublisher;
        _currentUser = currentUser;
        _accessPolicy = accessPolicy;
        _outboxRepository = outboxRepository;
        _logger = logger;
    }

    public AnalyzeExistingMediaCommandHandler(
        IGenericRepository<Mission> missionRepository,
        IGenericRepository<InspectionMedia> mediaRepository,
        IGenericRepository<AIAnalysisRun> runRepository,
        IUnitOfWork unitOfWork,
        IEventPublisher eventPublisher,
        ICurrentUserServices currentUser,
        IMissionAccessPolicy accessPolicy,
        ILogger<AnalyzeExistingMediaCommandHandler> logger)
        : this(missionRepository, mediaRepository, runRepository, unitOfWork, eventPublisher,
            currentUser, accessPolicy, null!, logger) { }

    public async Task<AIAnalysisReanalysisResult> Handle(
        AnalyzeExistingMediaCommand request,
        CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.UserId;

        // 1. Kiểm tra Mission tồn tại
        var mission = await _missionRepository.GetByIdAsync(request.MissionId, track: false, cancellationToken);
        if (mission == null)
        {
            throw new KeyNotFoundException($"Mission with ID '{request.MissionId}' was not found.");
        }

        // Chạy lại AI là thao tác giám định: cùng quyền duyệt defect (SystemAdmin hoặc Analyst được giao trong nhiệm vụ).
        if (!await _accessPolicy.CanReviewAsync(mission))
        {
            throw new ForbiddenException("DEFECT_REVIEW_DENIED");
        }

        // 2. Kiểm tra InspectionMedia tồn tại (ưu tiên track: true để tránh đụng bản thể đang được EF theo dõi; fallback track: false cho Moq setup cũ).
        var media = await _mediaRepository.GetByIdAsync(request.MediaId, track: true, cancellationToken)
            ?? await _mediaRepository.GetByIdAsync(request.MediaId, track: false, cancellationToken);
        if (media == null)
        {
            throw new KeyNotFoundException($"InspectionMedia with ID '{request.MediaId}' was not found.");
        }

        // 3. Kiểm tra xem media có thuộc đúng mission hay không
        if (media.MissionId != request.MissionId)
        {
            throw new BusinessRuleException("The specified inspection media does not belong to the selected mission.");
        }

        // 4. FR-011: chỉ chạy lại khi lượt gần nhất thất bại; không chồng lên lượt đang chạy, không chạy lại lượt đã xong.
        var previousRuns = await _runRepository.FindAsync(r => r.MediaId == media.Id);
        if (previousRuns.Any(r => r.Status is AIAnalysisStatus.Queued or AIAnalysisStatus.Processing))
        {
            throw new BusinessRuleException("AI_RUN_ACTIVE", "An AI analysis for this media is still running.");
        }
        var latestRun = previousRuns.OrderByDescending(r => r.CreatedAt).FirstOrDefault();
        if (latestRun != null && latestRun.Status != AIAnalysisStatus.Failed)
        {
            throw new BusinessRuleException("AI_RETRY_ONLY_FAILED", "Only a failed AI analysis can be retried.");
        }

        // 5. Đồng bộ trạng thái AI trên InspectionMedia về Queued và tạo bản ghi AIAnalysisRun (Cloud).
        media.AiProcessingStatus = InspectionMediaStates.AiQueued;
        media.ValidationStatus = InspectionMediaStates.SyncLegacyValidationStatus(
            media.AiProcessingStatus, media.ReviewStatus);
        media.UpdatedAt = DateTime.UtcNow;
        await _mediaRepository.UpdateAsync(media);

        var run = new AIAnalysisRun
        {
            Id = Guid.NewGuid(),
            MediaId = media.Id,
            ExecutionLocation = AIAnalysisRun.Cloud,
            RequestedBy = currentUserId == Guid.Empty ? null : currentUserId,
            ModelName = string.IsNullOrWhiteSpace(request.PreferredModel) ? "SERVER" : request.PreferredModel.Trim(),
            AnalysisType = request.AnalysisType,
            Status = AIAnalysisStatus.Queued,
            CreatedBy = currentUserId == Guid.Empty ? null : currentUserId
        };
        await _runRepository.AddAsync(run);

        var workerEvent = new AIAnalysisRequestedEvent
        {
            RequestId = run.Id, FileUrl = media.FileUrl, MediaType = media.MediaType,
            AnalysisType = run.AnalysisType.ToString(), Notes = request.Notes,
            UploadedBy = currentUserId, RequestedAt = run.CreatedAt, MediaId = media.Id,
            MissionId = media.MissionId, AssetId = media.TowerId, TowerId = media.TowerId,
            PreferredModel = run.ModelName
        };
        if (_outboxRepository != null)
        {
            await _outboxRepository.AddAsync(new OutboxMessage
            {
                Id = Guid.NewGuid(), MessageType = nameof(AIAnalysisRequestedEvent),
                Payload = JsonSerializer.Serialize(workerEvent), OccurredAt = DateTime.UtcNow
            });
        }

        // 5. Lưu xuống DB
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Created AI analysis run for existing media: RunId={RunId}, MediaId={MediaId}, MissionId={MissionId}",
            run.Id, media.Id, request.MissionId);

        // 6. Phát sự kiện AIAnalysisRequestedEvent lên RabbitMQ để Python consumer xử lý
        if (_outboxRepository == null)
            await _eventPublisher.PublishAsync(workerEvent);

        return new AIAnalysisReanalysisResult
        {
            Id = run.Id,
            MediaId = media.Id,
            MissionId = media.MissionId ?? request.MissionId,
            TowerId = media.TowerId,
            ExecutionLocation = run.ExecutionLocation,
            FileUrl = media.FileUrl,
            MediaType = media.MediaType,
            AnalysisType = run.AnalysisType,
            Status = run.Status,
            CreatedAt = run.CreatedAt
        };
    }
}

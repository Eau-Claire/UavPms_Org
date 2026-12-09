using System.Text.Json;
using MediatR;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Media;
using UavPms.AIInspectionService.Application.Common.Utilities;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Features.FieldReports;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Enums;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;

namespace UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ProcessCallbackResults;

/// <summary>
/// Cloud AI callback lifecycle for an <see cref="AIAnalysisRun"/>:
/// Pending → Processing (StartedAt) → Completed/Failed (CompletedAt, ErrorMessage).
/// </summary>
public class ProcessAiAnalysisResultCommandHandler
    : IRequestHandler<ProcessAiAnalysisResultCommand, AiAnalysisCallbackResponseDto>
{
    private const int Wgs84Srid = 4326;
    private static readonly GeometryFactory Wgs84Factory = new(new PrecisionModel(), Wgs84Srid);
    private static readonly JsonSerializerOptions CamelCase = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly IGenericRepository<AIAnalysisRun> _runRepo;
    private readonly IInspectionMediaRepository _mediaRepo;
    private readonly IGenericRepository<DefectCategory> _defectCategoryRepo;
    private readonly IAnomalyRepository _anomalyRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IInspectionEvaluationClient _inspectionEvaluationClient;
    private readonly IEventPublisher _eventPublisher;
    private readonly IGenericRepository<OutboxMessage> _outboxRepository;
    private readonly ILogger<ProcessAiAnalysisResultCommandHandler> _logger;
    private readonly ISystemSettingService _systemSettingService;
    private readonly IGenericRepository<EmergencyAlert>? _alertRepo;
    private readonly IMissionTowerLocator? _towerLocator;
    private readonly IFrameGpsReader? _frameGpsReader;

    /// <summary>SystemSettings key prefix mapping a raw model label to a DefectCategory code, e.g. "AiLabel:bird_nest".</summary>
    public const string ModelLabelSettingPrefix = "AiLabel:";

    public ProcessAiAnalysisResultCommandHandler(
        IGenericRepository<AIAnalysisRun> runRepo,
        IInspectionMediaRepository mediaRepo,
        IGenericRepository<DefectCategory> defectCategoryRepo,
        IAnomalyRepository anomalyRepo,
        IUnitOfWork unitOfWork,
        IInspectionEvaluationClient inspectionEvaluationClient,
        IEventPublisher eventPublisher,
        IGenericRepository<OutboxMessage> outboxRepository,
        ILogger<ProcessAiAnalysisResultCommandHandler> logger,
        ISystemSettingService systemSettingService,
        IGenericRepository<EmergencyAlert>? alertRepo = null,
        IMissionTowerLocator? towerLocator = null,
        IFrameGpsReader? frameGpsReader = null)
    {
        _systemSettingService = systemSettingService;
        _runRepo = runRepo;
        _mediaRepo = mediaRepo;
        _defectCategoryRepo = defectCategoryRepo;
        _anomalyRepo = anomalyRepo;
        _unitOfWork = unitOfWork;
        _inspectionEvaluationClient = inspectionEvaluationClient;
        _eventPublisher = eventPublisher;
        _outboxRepository = outboxRepository;
        _logger = logger;
        _alertRepo = alertRepo;
        _towerLocator = towerLocator;
        _frameGpsReader = frameGpsReader;
    }

    public async Task<AiAnalysisCallbackResponseDto> Handle(
        ProcessAiAnalysisResultCommand request,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation("Processing AI analysis result for RunId={RunId}, Status={Status}",
            request.RequestId, request.Status);

        // 1. Check the AIAnalysisRun exists
        var run = await _runRepo.GetByIdAsync(request.RequestId, track: true, cancellationToken);
        if (run == null)
        {
            _logger.LogWarning("AIAnalysisRun not found: RunId={RunId}", request.RequestId);
            throw new NotFoundException(nameof(AIAnalysisRun), request.RequestId);
        }

        // Idempotent check
        if (run.Status is AIAnalysisStatus.Completed or AIAnalysisStatus.Failed)
        {
            _logger.LogInformation("AIAnalysisRun {RunId} is already in terminal state {Status}. Skipping duplicate processing.",
                request.RequestId, run.Status);
            return new AiAnalysisCallbackResponseDto
            {
                RequestId = run.Id,
                Status = run.Status.ToString(),
                SavedDetections = 0,
                CreatedAlerts = 0,
                ProcessedAt = DateTime.UtcNow
            };
        }

        if (run.MediaId != request.MediaId)
            throw new BusinessRuleException("AI callback identifiers do not match the stored analysis run.");

        var media = await _mediaRepo.GetByIdWithDetailsAsync(run.MediaId)
            ?? throw new NotFoundException(nameof(InspectionMedia), run.MediaId);
        if (request.MissionId.HasValue && media.MissionId != request.MissionId)
            throw new BusinessRuleException("AI callback identifiers do not match the stored inspection media.");

        if ("Processing".Equals(request.Status, StringComparison.OrdinalIgnoreCase))
        {
            if (run.Status == AIAnalysisStatus.Queued)
            {
                run.Status = AIAnalysisStatus.Processing;
                run.StartedAt ??= DateTime.UtcNow;
                run.UpdatedAt = DateTime.UtcNow;
                await _runRepo.UpdateAsync(run);
            }

            if (!string.Equals(media.AiProcessingStatus, InspectionMediaStates.AiProcessing, StringComparison.Ordinal))
            {
                media.AiProcessingStatus = InspectionMediaStates.AiProcessing;
                media.ValidationStatus = InspectionMediaStates.SyncLegacyValidationStatus(
                    media.AiProcessingStatus, media.ReviewStatus);
                media.UpdatedAt = DateTime.UtcNow;
                await _mediaRepo.UpdateAsync(media);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return new AiAnalysisCallbackResponseDto
            {
                RequestId = run.Id,
                Status = run.Status.ToString(),
                ProcessedAt = DateTime.UtcNow
            };
        }

        // The server bridge reports only terminal states, so Queued may complete directly.
        if (run.Status is not (AIAnalysisStatus.Queued or AIAnalysisStatus.Processing))
            throw new BusinessRuleException("AI analysis must be Queued or Processing before reaching a terminal state.");

        var savedDetections = 0;
        var eventsToPublish = new List<object>();

        try
        {
            if ("Completed".Equals(request.Status, StringComparison.OrdinalIgnoreCase))
            {
                var detections = request.Detections ?? [];

                // Earlier active results on the same media from a previous Cloud run that this run may match.
                var priorCandidates = detections.Count == 0
                    ? new List<DetectedAnomaly>()
                    : (await _anomalyRepo.FindAsync(a =>
                          a.MediaId == media.Id &&
                          a.SupersededById == null &&
                          a.AnalysisRunId != null &&
                          a.AnalysisRunId != run.Id, track: true)
                       ?? Array.Empty<DetectedAnomaly>()).ToList();

                var labelMap = detections.Count == 0
                    ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    : await LoadModelLabelMapAsync(cancellationToken);
                var frameGpsByUrl = new Dictionary<string, FrameGps?>(StringComparer.Ordinal);

                foreach (var detection in detections)
                {
                    var categoryCode = detection.CategoryCode.Trim();
                    if (labelMap.TryGetValue(categoryCode, out var mappedCode))
                    {
                        if (string.IsNullOrWhiteSpace(mappedCode) || mappedCode.Equals("NONE", StringComparison.OrdinalIgnoreCase))
                        {
                            _logger.LogInformation("Model label {Label} is configured as non-defect; detection {DetectionId} skipped.",
                                categoryCode, detection.Id);
                            continue;
                        }
                        categoryCode = mappedCode.Trim();
                    }

                    var categoryList = await _defectCategoryRepo.FindAsync(c => c.CategoryCode == categoryCode);
                    var category = categoryList?.FirstOrDefault();
                    if (category == null)
                    {
                        _logger.LogWarning(
                            "DefectCategory not found for CategoryCode={CategoryCode} (model label {Label}); detection {DetectionId} skipped.",
                            categoryCode, detection.CategoryCode, detection.Id);
                        continue;
                    }

                    var bboxJson = JsonSerializer.Serialize(new
                    {
                        x = detection.BoundingBox.X,
                        y = detection.BoundingBox.Y,
                        width = detection.BoundingBox.Width,
                        height = detection.BoundingBox.Height
                    }, CamelCase);

                    var frameTime = detection.Timestamp
                        ?? (detection.TimestampMs.HasValue
                            ? Math.Round(detection.TimestampMs.Value / 1000d, 3)
                            : null);

                    // Lỗi không kèm GPS: video tra lộ trình GPS (phụ đề DJI) theo thời điểm frame, ảnh lấy vị trí chụp của ảnh
                    // (EXIF / vị trí gửi kèm lúc upload); rồi gắn cột mục tiêu gần nhất nếu ảnh chưa có cột.
                    var location = ToPoint(detection.Gps)
                        ?? FrameLocation(media.GpsTrackJson, frameTime)
                        ?? ImageLocation(media);
                    if (location == null && media.MediaType == "Video" &&
                        !string.IsNullOrWhiteSpace(detection.ImageUrl) && _frameGpsReader != null)
                    {
                        if (!frameGpsByUrl.TryGetValue(detection.ImageUrl, out var frameGps))
                        {
                            frameGps = await _frameGpsReader.ReadAsync(detection.ImageUrl, cancellationToken);
                            frameGpsByUrl[detection.ImageUrl] = frameGps;
                        }
                        if (frameGps != null && double.IsFinite(frameGps.Latitude) && double.IsFinite(frameGps.Longitude) &&
                            Math.Abs(frameGps.Latitude) <= 90 && Math.Abs(frameGps.Longitude) <= 180)
                        {
                            location = Wgs84Factory.CreatePoint(new Coordinate(frameGps.Longitude, frameGps.Latitude));
                        }
                    }
                    var towerId = ResolveTowerId(detection.TowerId, media.TowerId)
                        ?? (media.MissionId.HasValue
                            ? await NearestMissionTowerAsync(media.MissionId.Value, location, cancellationToken)
                            : null);

                    var anomaly = new DetectedAnomaly
                    {
                        Id = Guid.NewGuid(),
                        MediaId = media.Id,
                        AnalysisRunId = run.Id,
                        CategoryId = category.Id,
                        BoundingBox = bboxJson,
                        AiDetectionId = string.IsNullOrWhiteSpace(detection.Id) ? null : detection.Id.Trim(),
                        FrameIndex = detection.FrameIndex,
                        FrameTimeSeconds = frameTime,
                        ImageUrl = string.IsNullOrWhiteSpace(detection.ImageUrl)
                            ? media.FileUrl
                            : detection.ImageUrl.Trim(),
                        CropUrl = string.IsNullOrWhiteSpace(detection.CropUrl)
                            ? null
                            : detection.CropUrl.Trim(),
                        Location = location,
                        TowerId = towerId,
                        ConfidenceScore = Math.Round(detection.Confidence, 3),
                        ValidationStatus = DetectedAnomaly.StatusInReview,
                        AnalystNotes = string.Empty,
                        ValidatedAt = null,
                        CreatedAt = DateTime.UtcNow
                    };

                    var matchingPriors = priorCandidates
                        .Where(p => p.CategoryId == category.Id &&
                                    DetectionMatcher.IsSameDefect(p, anomaly, media.WidthPx, media.HeightPx))
                        .ToList();

                    // If an analyst already reviewed (Confirmed/Rejected/Resolved) this defect on an earlier run,
                    // keep the reviewed record intact and do not create a duplicate detection or second alert.
                    var alreadyReviewed = matchingPriors.FirstOrDefault(p => !p.IsAwaitingReview);
                    if (alreadyReviewed != null)
                    {
                        priorCandidates.Remove(alreadyReviewed);
                        _logger.LogInformation(
                            "Skipping re-detected anomaly for MediaId={MediaId}, Category={CategoryCode} because matching anomaly {ExistingAnomalyId} is already {Status}.",
                            media.Id, category.CategoryCode, alreadyReviewed.Id, alreadyReviewed.ValidationStatus);
                        continue;
                    }

                    await _anomalyRepo.AddAsync(anomaly);
                    savedDetections++;

                    // Cloud result replaces awaiting-review results from earlier runs of the same defect:
                    // same media and category, nearby frame and overlapping box (IoU >= 0.5), see DetectionMatcher.
                    // Chỉ chuyển một cảnh báo legacy đang Open sang defect mới để không nhân bản cảnh báo cũ.
                    var movedOpenAlert = false;
                    foreach (var prior in matchingPriors)
                    {
                        prior.SupersededById = anomaly.Id;
                        prior.UpdatedAt = DateTime.UtcNow;
                        if (!anomaly.TowerId.HasValue && prior.TowerId.HasValue)
                        {
                            anomaly.TowerId = prior.TowerId;
                        }
                        await _anomalyRepo.UpdateAsync(prior);
                        priorCandidates.Remove(prior);

                        if (_alertRepo != null)
                        {
                            var priorAlerts = await _alertRepo.FindAsync(
                                a => a.AnomalyId == prior.Id && !a.IsDeleted, track: true);
                            if (priorAlerts != null)
                            {
                                foreach (var priorAlert in priorAlerts)
                                {
                                    if (!movedOpenAlert && priorAlert.Status == "Open")
                                    {
                                        priorAlert.AnomalyId = anomaly.Id;
                                        priorAlert.UpdatedAt = DateTime.UtcNow;
                                        await _alertRepo.UpdateAsync(priorAlert);
                                        movedOpenAlert = true;
                                    }
                                }
                            }
                        }
                    }

                    DetectionEvaluationResult? evaluation = null;
                    if (FieldReportRules.RequiresDetectionEvaluation(category.CategoryCode))
                    {
                        evaluation = await _inspectionEvaluationClient.EvaluateAsync(
                            new DetectionEvaluationRequest(
                                category.CategoryCode,
                                category.CategoryName,
                                detection.Confidence,
                                category.IsEmergencyClass,
                                media.MissionId,
                                media.Id,
                                detection.Id),
                            cancellationToken);
                    }

                    anomaly.AnalystNotes = string.IsNullOrWhiteSpace(evaluation?.Reason)
                        ? anomaly.AnalystNotes
                        : $"AI evaluation: severity={evaluation.Severity}, risk={evaluation.RiskLevel}, score={evaluation.PriorityScore}. {evaluation.Reason}";

                    // BE-REQ-210: mức khẩn của lỗi AI xác định duy nhất theo DefectCategory.IsEmergencyClass (không dùng Critical/RequiresImmediateAlert từ bộ chấm điểm).
                    var isEmergency = AnomalySeverityRules.IsEmergency(category.IsEmergencyClass, anomaly.Severity);
                    var resolvedSeverity = isEmergency
                        ? AnomalySeverityRules.SeverityEmergency
                        : AnomalySeverityRules.SeverityNormal;

                    // Spec §2 / FR-013: không sinh EmergencyAlert legacy mới; cảnh báo cũ (nếu có) đã được chuyển sang defect mới ở trên.

                    await QueueEventAsync(new AiDetectionCompletedEvent
                    {
                        EventId = Guid.NewGuid(),
                        RequestId = run.Id,
                        InspectionId = media.MissionId ?? Guid.Empty,
                        MissionId = media.MissionId ?? Guid.Empty,
                        MediaId = media.Id,
                        TowerId = anomaly.TowerId,
                        AnomalyId = anomaly.Id,
                        CategoryCode = category.CategoryCode,
                        DefectType = category.CategoryName,
                        Confidence = Math.Round(detection.Confidence, 3),
                        Severity = resolvedSeverity,
                        IsEmergencyClass = isEmergency,
                        IsDefect = true,
                        ImageUrl = anomaly.ImageUrl ?? media.FileUrl,
                        CropUrl = anomaly.CropUrl,
                        DetectedAt = anomaly.CreatedAt
                    }, eventsToPublish);
                }

                // Update InspectionMedia: tách AiProcessingStatus vs ReviewStatus và đồng bộ ValidationStatus qua 1 hàm (Q2).
                media.AiProcessingStatus = InspectionMediaStates.AiCompleted;
                media.ValidationStatus = InspectionMediaStates.SyncLegacyValidationStatus(
                    media.AiProcessingStatus, media.ReviewStatus);
                if (request.VideoMetadata != null)
                {
                    media.DurationSeconds = request.VideoMetadata.Duration ?? media.DurationSeconds;
                    media.Fps = request.VideoMetadata.Fps ?? media.Fps;
                    media.WidthPx = request.VideoMetadata.Width ?? media.WidthPx;
                    media.HeightPx = request.VideoMetadata.Height ?? media.HeightPx;
                }
                media.UpdatedAt = DateTime.UtcNow;
                await _mediaRepo.UpdateAsync(media);

                run.Status = AIAnalysisStatus.Completed;
                run.ErrorMessage = null;
                if (!string.IsNullOrWhiteSpace(request.ModelName))
                    run.ModelName = Truncate(request.ModelName.Trim(), 100);
                if (!string.IsNullOrWhiteSpace(request.ModelVersion))
                    run.ModelVersion = Truncate(request.ModelVersion.Trim(), 50);
            }
            else // Failed
            {
                media.AiProcessingStatus = InspectionMediaStates.AiFailed;
                media.ValidationStatus = InspectionMediaStates.SyncLegacyValidationStatus(
                    media.AiProcessingStatus, media.ReviewStatus);
                media.UpdatedAt = DateTime.UtcNow;
                await _mediaRepo.UpdateAsync(media);

                run.Status = AIAnalysisStatus.Failed;
                run.ErrorMessage = string.IsNullOrWhiteSpace(request.ErrorCode)
                    ? request.ErrorMessage
                    : $"[{request.ErrorCode}] {request.ErrorMessage}";
            }

            run.StartedAt ??= DateTime.UtcNow;
            // Workers send ISO timestamps with an offset, which deserialize as Local; Npgsql requires UTC.
            run.CompletedAt = request.CompletedAt.Kind switch
            {
                DateTimeKind.Utc => request.CompletedAt,
                DateTimeKind.Local => request.CompletedAt.ToUniversalTime(),
                _ => DateTime.SpecifyKind(request.CompletedAt, DateTimeKind.Utc)
            };
            run.UpdatedAt = DateTime.UtcNow;
            await _runRepo.UpdateAsync(run);

            if (run.RequestedBy.HasValue && run.RequestedBy.Value != Guid.Empty)
            {
                await QueueEventAsync(new AIAnalysisStatusChangedEvent
                {
                    UserId = run.RequestedBy.Value,
                    RequestId = run.Id,
                    BatchId = run.BatchId,
                    MissionId = media.MissionId ?? Guid.Empty,
                    MediaId = run.MediaId,
                    MediaType = media.MediaType,
                    Status = run.Status.ToString(),
                    SavedDetections = savedDetections,
                    CreatedAlerts = 0, // cảnh báo legacy không còn được tạo (FR-013); giữ trường cho tương thích hợp đồng
                    ErrorCode = request.ErrorCode,
                    ErrorMessage = request.ErrorMessage,
                    CreatedAt = run.CreatedAt,
                    CompletedAt = run.CompletedAt
                }, eventsToPublish);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed while processing AI analysis result.");
            throw;
        }

        _logger.LogInformation("Successfully processed AI analysis result. RunId={RunId}, Status={Status}",
            request.RequestId, run.Status.ToString());

        return new AiAnalysisCallbackResponseDto
        {
            RequestId = request.RequestId,
            Status = run.Status.ToString(),
            SavedDetections = savedDetections,
            CreatedAlerts = 0, // cảnh báo legacy không còn được tạo (FR-013); giữ trường cho tương thích hợp đồng
            ProcessedAt = DateTime.UtcNow
        };
    }

    /// <summary>Detection gps → geometry(Point,4326) (X = longitude, Y = latitude).</summary>
    internal static Point? ToPoint(GpsDto? gps)
    {
        if (gps?.Lat is not double lat || gps.Lng is not double lng) return null;
        return Wgs84Factory.CreatePoint(new Coordinate(lng, lat));
    }

    /// <summary>Vị trí của frame trong lộ trình GPS video; null khi không có lộ trình hoặc frame xa mọi điểm GPS.</summary>
    private static Point? FrameLocation(string? gpsTrackJson, double? frameSeconds)
    {
        if (frameSeconds is not double seconds
            || !VideoGpsTrack.TryLocate(gpsTrackJson, seconds, out var latitude, out var longitude))
            return null;
        return Wgs84Factory.CreatePoint(new Coordinate(longitude, latitude));
    }

    /// <summary>Vị trí chụp của ảnh (video đi qua nhiều cột nên không dùng một điểm cho cả video).</summary>
    private static Point? ImageLocation(InspectionMedia media)
    {
        if (media.MediaType == "Video" || media.CaptureLocation is not { IsEmpty: false } capture)
            return null;
        var point = capture as Point ?? capture.Centroid;
        return Wgs84Factory.CreatePoint(new Coordinate(point.X, point.Y));
    }

    /// <summary>Cột mục tiêu gần nhất của nhiệm vụ theo vị trí lỗi (cùng quy tắc với ảnh EXIF); không có vị trí thì để Analyst gắn tay.</summary>
    private async Task<Guid?> NearestMissionTowerAsync(Guid missionId, Point? location, CancellationToken cancellationToken)
    {
        if (location == null || _towerLocator == null)
            return null;
        return await _towerLocator.NearestTowerAsync(missionId, location.Y, location.X, cancellationToken);
    }

    /// <summary>The worker may report a tower id; it must be a Guid, otherwise fall back to the media tower.</summary>
    private static Guid? ResolveTowerId(string? detectionTowerId, Guid? mediaTowerId)
        => !string.IsNullOrWhiteSpace(detectionTowerId) && Guid.TryParse(detectionTowerId.Trim(), out var parsed)
            ? parsed
            : mediaTowerId;

    private async Task<Dictionary<string, string>> LoadModelLabelMapAsync(CancellationToken cancellationToken)
    {
        var settings = await _systemSettingService.GetAllAsync(ct: cancellationToken);
        return settings
            .Where(s => s.Key.StartsWith(ModelLabelSettingPrefix, StringComparison.OrdinalIgnoreCase)
                        && s.Key.Length > ModelLabelSettingPrefix.Length)
            .GroupBy(s => s.Key[ModelLabelSettingPrefix.Length..].Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];

    private async Task QueueEventAsync(object integrationEvent, ICollection<object> fallback)
    {
        await _outboxRepository.AddAsync(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            MessageType = integrationEvent.GetType().Name,
            Payload = JsonSerializer.Serialize(integrationEvent, integrationEvent.GetType()),
            OccurredAt = DateTime.UtcNow
        });
    }
}

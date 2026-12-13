using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Application.Common.Utilities;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Queries.GetMissionAiDetections;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Enums;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Media;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.UploadStandaloneAnalysis;

public sealed class UploadStandaloneAnalysisCommandHandler
    : IRequestHandler<UploadStandaloneAnalysisCommand, UploadStandaloneAnalysisResult>
{
    private static readonly string[] VideoExtensions = [".mp4", ".avi", ".mov", ".webm"];

    private readonly IGenericRepository<Mission> _missionRepository;
    private readonly IGenericRepository<Tower> _towerRepository;
    private readonly IGenericRepository<InspectionMedia> _mediaRepository;
    private readonly IGenericRepository<AIAnalysisRun> _runRepository;
    private readonly IFileStorageService _fileStorageService;
    private readonly ICurrentUserServices _currentUser;
    private readonly IMissionAccessPolicy _accessPolicy;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IOriginalMediaWriteGate? _originalMediaWriteGate;
    private readonly ILogger<UploadStandaloneAnalysisCommandHandler> _logger;
    private readonly IMediaUrlSigner _urlSigner;
    private readonly ISystemSettingService? _settings;
    private readonly IConfiguration? _configuration;

    [ActivatorUtilitiesConstructor]
    public UploadStandaloneAnalysisCommandHandler(
        IGenericRepository<Mission> missionRepository,
        IGenericRepository<Tower> towerRepository,
        IGenericRepository<InspectionMedia> mediaRepository,
        IGenericRepository<AIAnalysisRun> runRepository,
        IFileStorageService fileStorageService,
        IEventPublisher eventPublisher,
        ICurrentUserServices currentUser,
        IMissionAccessPolicy accessPolicy,
        IUnitOfWork unitOfWork,
        ILogger<UploadStandaloneAnalysisCommandHandler> logger,
        IGenericRepository<OutboxMessage>? outboxRepository = null,
        IOriginalMediaWriteGate? originalMediaWriteGate = null,
        IMediaUrlSigner? urlSigner = null,
        ISystemSettingService? settings = null,
        IConfiguration? configuration = null)
    {
        _settings = settings;
        _configuration = configuration;
        _urlSigner = urlSigner ?? NoOpMediaUrlSigner.Instance;
        _missionRepository = missionRepository;
        _towerRepository = towerRepository;
        _mediaRepository = mediaRepository;
        _runRepository = runRepository;
        _fileStorageService = fileStorageService;
        _currentUser = currentUser;
        _accessPolicy = accessPolicy;
        _unitOfWork = unitOfWork;
        _originalMediaWriteGate = originalMediaWriteGate;
        _logger = logger;
    }

    public async Task<UploadStandaloneAnalysisResult> Handle(
        UploadStandaloneAnalysisCommand request,
        CancellationToken cancellationToken)
    {
        // Standalone upload đã bỏ (FE gỡ màn hình): mọi ảnh/video phải thuộc một nhiệm vụ, không tạo nhiệm vụ STD- thay thế.
        if (!request.MissionId.HasValue || request.MissionId.Value == Guid.Empty)
        {
            throw new BusinessRuleException("MISSION_REQUIRED", "A valid missionId is required to upload inspection media.");
        }

        var validFiles = (request.Files ?? Array.Empty<UploadedFileInput>())
            .Where(f => f != null && f.Stream != null && f.Length > 0 && !string.IsNullOrWhiteSpace(f.FileName))
            .ToList();

        if (validFiles.Count == 0)
        {
            throw new BusinessRuleException("FILES_REQUIRED", "At least one non-empty media file is required for AI analysis.");
        }

        if (request.TowerId.HasValue && request.TowerId.Value != Guid.Empty)
        {
            var tower = await _towerRepository.GetByIdAsync(request.TowerId.Value, false, cancellationToken);
            if (tower == null || tower.IsDeleted)
            {
                throw new NotFoundException(nameof(Tower), request.TowerId.Value);
            }
        }

        var currentUserId = _currentUser.UserId;
        var mission = await _missionRepository.GetByIdAsync(request.MissionId.Value, false, cancellationToken);
        if (mission == null || mission.IsDeleted)
        {
            throw new NotFoundException(nameof(Mission), request.MissionId.Value);
        }

        // Inspector/Analyst được giao + có vùng, hoặc SystemAdmin; Manager không upload.
        if (!await _accessPolicy.CanUploadAsync(mission))
        {
            throw new ForbiddenException("UPLOAD_NOT_ALLOWED");
        }

        // BE-REQ-218 FR-001: kiểm quyền trước khi chặn nhiệm vụ Completed, tránh tạo file hoặc lượt AI thừa.
        if (string.Equals(mission.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException(
                ConflictErrorCodes.MissionOriginalMediaClosed,
                "Cannot upload original media after the mission has completed.");
        }

        // Cùng luật dung lượng với upload qua Operations/field report: Media:MaxUploadSizeMb, không chỉ trần Gateway.
        var maxBytes = await MediaUploadSizeLimit.ResolveMaxBytesAsync(_settings, _configuration, cancellationToken);
        if (validFiles.Any(f => f.Length > maxBytes))
        {
            throw new BusinessRuleException("FILE_TOO_LARGE", $"Media file exceeds the maximum allowed size ({maxBytes} bytes).");
        }

        var parsedAnalysisType = Enum.TryParse<AnalysisType>(request.AnalysisType, true, out var parsed)
            ? parsed
            : AnalysisType.DefectDetection;
        var modelName = string.IsNullOrWhiteSpace(request.PreferredModel)
            ? "SERVER"
            : request.PreferredModel.Trim();

        var batchId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var createdRuns = new List<UploadedMediaRunItemDto>(validFiles.Count);
        var pendingMedia = new List<InspectionMedia>();
        var pendingRuns = new List<AIAnalysisRun>();
        var newlyUploadedUrls = new List<string>();
        var batchMediaByChecksum = new Dictionary<string, InspectionMedia>(StringComparer.Ordinal);

        try
        {
            foreach (var file in validFiles)
            {
                string? checksum = null;
                if (file.Stream.CanSeek)
                {
                    file.Stream.Position = 0;
                    var hashBytes = await SHA256.HashDataAsync(file.Stream, cancellationToken);
                    checksum = Convert.ToHexStringLower(hashBytes);
                    file.Stream.Position = 0;
                }

                InspectionMedia? media = null;
                if (!string.IsNullOrWhiteSpace(checksum))
                {
                    batchMediaByChecksum.TryGetValue(checksum, out media);
                    if (media == null)
                    {
                        var existingMedia = await _mediaRepository.FindAsync(m => m.Checksum == checksum && !m.IsDeleted);
                        media = existingMedia?.FirstOrDefault();
                    }
                }

                if (media == null)
                {
                    var metadata = MediaMetadataExtractor.Extract(file.Stream, file.ContentType, file.FileName);
                    var fileUrl = await _fileStorageService.SaveImageAsync(file.Stream, file.FileName);
                    newlyUploadedUrls.Add(fileUrl);
                    var mediaType = DetermineMediaType(file.ContentType, file.FileName);

                    media = new InspectionMedia
                    {
                        Id = Guid.NewGuid(),
                        MissionId = mission.Id,
                        TowerId = request.TowerId,
                        UploadedBy = currentUserId == Guid.Empty ? null : currentUserId,
                        MediaType = mediaType,
                        FileUrl = fileUrl,
                        Checksum = checksum,
                        FileSizeBytes = file.Length,
                        WidthPx = metadata.WidthPx,
                        HeightPx = metadata.HeightPx,
                        DurationSeconds = metadata.DurationSeconds,
                        Fps = metadata.Fps,
                        AiProcessingStatus = InspectionMediaStates.AiQueued,
                        ReviewStatus = InspectionMediaStates.ReviewPending,
                        ValidationStatus = InspectionMediaStates.SyncLegacyValidationStatus(
                            InspectionMediaStates.AiQueued, InspectionMediaStates.ReviewPending),
                        CapturedAt = now,
                        CreatedAt = now,
                        CreatedBy = currentUserId == Guid.Empty ? null : currentUserId
                    };

                    pendingMedia.Add(media);
                    if (!string.IsNullOrWhiteSpace(checksum))
                    {
                        batchMediaByChecksum[checksum] = media;
                    }
                }

                var activeDuplicate = (await _runRepository.FindAsync(r =>
                    r.MediaId == media.Id &&
                    r.AnalysisType == parsedAnalysisType &&
                    r.ModelName == modelName &&
                    (r.Status == AIAnalysisStatus.Queued || r.Status == AIAnalysisStatus.Processing), false))?.FirstOrDefault();

                var run = activeDuplicate ?? pendingRuns.FirstOrDefault(r =>
                    r.MediaId == media.Id && r.AnalysisType == parsedAnalysisType && r.ModelName == modelName);
                if (run == null)
                {
                    run = new AIAnalysisRun
                    {
                        Id = Guid.NewGuid(),
                        BatchId = batchId,
                        MediaId = media.Id,
                        ExecutionLocation = AIAnalysisRun.Cloud,
                        RequestedBy = currentUserId == Guid.Empty ? null : currentUserId,
                        AnalysisType = parsedAnalysisType,
                        ModelName = modelName,
                        Status = AIAnalysisStatus.Queued,
                        CreatedAt = now,
                        CreatedBy = currentUserId == Guid.Empty ? null : currentUserId
                    };

                    pendingRuns.Add(run);
                }

                createdRuns.Add(new UploadedMediaRunItemDto
                {
                    RunId = run.Id,
                    MediaId = media.Id,
                    FileName = file.FileName,
                    FileUrl = media.FileUrl,
                    MediaType = media.MediaType,
                    Status = run.Status.ToString()
                });
            }

            if (_originalMediaWriteGate != null)
            {
                await _originalMediaWriteGate.ExecuteAsync(
                    mission.Id,
                    ct => PersistBatchAsync(pendingMedia, pendingRuns, ct),
                    cancellationToken);
            }
            else
            {
                await PersistBatchAsync(pendingMedia, pendingRuns, cancellationToken);
            }
        }
        catch
        {
            await CleanupUploadedObjectsAsync(newlyUploadedUrls);
            throw;
        }

        foreach (var item in createdRuns)
        {
            item.FileUrl = _urlSigner.Sign(item.FileUrl) ?? item.FileUrl;
        }

        _logger.LogInformation(
            "Uploaded {FileCount} file(s) to MinIO and queued AI analysis batch {BatchId} under mission {MissionId}",
            createdRuns.Count, batchId, mission.Id);

        return new UploadStandaloneAnalysisResult
        {
            Id = batchId.ToString(),
            BatchId = batchId,
            MissionId = mission.Id,
            TowerId = request.TowerId,
            Status = AIAnalysisStatus.Queued.ToString(),
            AnalysisType = parsedAnalysisType.ToString(),
            ModelName = modelName,
            Notes = request.Notes ?? string.Empty,
            CreatedAt = now.ToString("o"),
            FilesCount = createdRuns.Count,
            Runs = createdRuns,
            Detections = Array.Empty<MissionAiDetectionDto>()
        };
    }

    private async Task PersistBatchAsync(
        IReadOnlyCollection<InspectionMedia> pendingMedia,
        IReadOnlyCollection<AIAnalysisRun> pendingRuns,
        CancellationToken cancellationToken)
    {
        foreach (var media in pendingMedia)
        {
            await _mediaRepository.AddAsync(media);
        }
        foreach (var run in pendingRuns)
        {
            await _runRepository.AddAsync(run);
        }
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task CleanupUploadedObjectsAsync(IReadOnlyCollection<string> uploadedUrls)
    {
        foreach (var url in uploadedUrls)
        {
            try
            {
                await _fileStorageService.DeleteImageAsync(url);
            }
            catch (Exception ex)
            {
                // Không log file URL hoặc đường dẫn để tránh rò rỉ thông tin media (HC-01 / C-03).
                _logger.LogWarning(ex, "ORPHAN_MEDIA_CLEANUP_FAILED");
            }
        }
    }

    private static string DetermineMediaType(string? contentType, string fileName)
    {
        if (!string.IsNullOrWhiteSpace(contentType) &&
            contentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
        {
            return "Video";
        }

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return VideoExtensions.Contains(ext) ? "Video" : "Image";
    }
}

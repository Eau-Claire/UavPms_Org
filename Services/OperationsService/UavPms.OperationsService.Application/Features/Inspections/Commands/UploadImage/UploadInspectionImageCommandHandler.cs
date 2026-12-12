using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;
using UavPms.OperationsService.Domain.Contracts;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Events;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.Interfaces;
using UavPms.OperationsService.Application.Common.Utilities;
using UavPms.OperationsService.Domain.Enums;
using System.Text.Json;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Settings;
using InspectionMediaStates = UavPms.Shared.Contracts.Media.InspectionMediaStates;
using VideoGpsTrack = UavPms.Shared.Contracts.Media.VideoGpsTrack;

using UavPms.OperationsService.Application.Features.Assessments.Policies;

namespace UavPms.OperationsService.Application.Features.Inspections.Commands.UploadImage;

public class UploadInspectionImageCommandHandler
    : IRequestHandler<UploadInspectionImageCommand, UploadInspectionImageResult>
{
    private readonly IGenericRepository<Mission> _missionRepository;
    private readonly IGenericRepository<Tower> _towerRepository;
    private readonly IGenericRepository<InspectionMedia> _mediaRepository;
    private readonly IGenericRepository<MissionTarget> _missionTargetRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IFileStorageService _fileStorageService;
    private readonly IGenericRepository<OutboxMessage> _outboxRepository;
    private readonly IGenericRepository<MissionAssignment> _assignmentRepository;
    private readonly IGenericRepository<UserGeographicScope> _scopeRepository;
    private readonly ICurrentUserServices _currentUser;
    private readonly IMissionRealtimeNotifier? _notifier;
    private readonly IOriginalMediaWriteGate? _originalMediaWriteGate;
    private readonly ILogger<UploadInspectionImageCommandHandler> _logger;
    private readonly IMediaUrlSigner _urlSigner;

    public UploadInspectionImageCommandHandler(
        IGenericRepository<Mission> missionRepository,
        IGenericRepository<Tower> towerRepository,
        IGenericRepository<InspectionMedia> mediaRepository,
        IGenericRepository<MissionTarget> missionTargetRepository,
        IUnitOfWork unitOfWork,
        IFileStorageService fileStorageService,
        IGenericRepository<OutboxMessage> outboxRepository,
        ICurrentUserServices currentUser,
        ILogger<UploadInspectionImageCommandHandler> logger,
        IGenericRepository<MissionAssignment> assignmentRepository,
        IGenericRepository<UserGeographicScope> scopeRepository,
        IMissionRealtimeNotifier? notifier = null,
        IOriginalMediaWriteGate? originalMediaWriteGate = null,
        IMediaUrlSigner? urlSigner = null)
    {
        _missionRepository = missionRepository;
        _towerRepository = towerRepository;
        _mediaRepository = mediaRepository;
        _missionTargetRepository = missionTargetRepository;
        _unitOfWork = unitOfWork;
        _fileStorageService = fileStorageService;
        _outboxRepository = outboxRepository;
        _assignmentRepository = assignmentRepository;
        _scopeRepository = scopeRepository;
        _currentUser = currentUser;
        _notifier = notifier;
        _originalMediaWriteGate = originalMediaWriteGate;
        _logger = logger;
        _urlSigner = urlSigner ?? NoOpMediaUrlSigner.Instance;
    }

    /// <summary>
    /// Quyền upload ảnh/video vào nhiệm vụ (FR-002): SystemAdmin; Inspector hoặc Analyst được giao trong nhiệm vụ
    /// (vai trò phân công khớp role tài khoản) VÀ có vùng của nhiệm vụ. Manager, Technician không upload.
    /// </summary>
    private async Task<bool> CanUploadAsync(Mission mission, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId;
        var roles = _currentUser.Roles ?? Array.Empty<string>();
        bool HasRole(string role) => roles.Contains(role, StringComparer.OrdinalIgnoreCase);

        if (HasRole(UserRoles.SystemAdmin))
        {
            return true;
        }

        var isInspector = HasRole(UserRoles.Inspector);
        var isAnalyst = HasRole(UserRoles.Analyst);
        if (!isInspector && !isAnalyst)
        {
            return false;
        }

        // Nhiệm vụ không có vùng: chỉ SystemAdmin (FR-001).
        if (!mission.RegionId.HasValue)
        {
            return false;
        }

        var assignments = await _assignmentRepository.FindAsync(
            a => a.MissionId == mission.Id && a.UserId == userId && a.Status == MissionAssignmentStatus.Active,
            track: false);
        var hasMatchingAssignment = assignments.Any(a => (isInspector && a.HasRole(MissionAssignment.InspectorRole))
                                                         || (isAnalyst && a.HasRole(MissionAssignment.AnalystRole)));
        if (!hasMatchingAssignment)
        {
            return false;
        }

        var regionScopes = await _scopeRepository.FindAsync(
            s => s.UserId == userId && s.RegionId == mission.RegionId.Value,
            track: false);
        return regionScopes.Count > 0;
    }

    public async Task<UploadInspectionImageResult> Handle(
        UploadInspectionImageCommand request,
        CancellationToken cancellationToken)
    {
        // 1. Kiểm tra Mission tồn tại
        var mission = await _missionRepository.GetByIdAsync(request.MissionId, track: false);
        if (mission == null)
        {
            throw new KeyNotFoundException($"Mission with ID '{request.MissionId}' was not found.");
        }

        // 1b. State Machine Guard: chỉ nhận media khi đã bay hoặc bay xong. Completed vẫn cho vì video DJI thường
        // chỉ chép ra sau khi hạ cánh; trước khi bay (kể cả Confirmed / Ready / Postponed) chưa có gì để nạp.
        if (mission.Status is MissionStatus.Draft or MissionStatus.PendingAcceptance
            or MissionStatus.Confirmed or MissionStatus.Ready or MissionStatus.Postponed)
        {
            throw new BusinessRuleException("MISSION_NOT_EXECUTING_OR_COMPLETED", "Cannot upload inspection media before the mission is executing or completed.");
        }

        if (mission.Status == MissionStatus.Cancelled)
        {
            throw new BusinessRuleException("MISSION_CANCELLED", "Cannot upload inspection media for cancelled mission.");
        }

        // 2. Quyền upload: xem CanUploadAsync (spec §4). Kiểm quyền trước khi trả trạng thái Completed (BE-REQ-218 FR-001).
        if (!await CanUploadAsync(mission, cancellationToken))
        {
            throw new ForbiddenException("You are not assigned to this mission.");
        }

        if (mission.Status == MissionStatus.Completed)
        {
            throw new BusinessRuleException(
                ConflictErrorCodes.MissionOriginalMediaClosed,
                "Cannot upload original media after the mission has completed.");
        }
        var currentUserId = _currentUser.UserId;

        // 2a. Checksum: the same file uploaded twice (e.g. an edge sync retry) returns the existing media.
        var hasContent = request.FileStream is { CanSeek: true } && request.FileStream.Length > 0;
        var checksum = hasContent ? MediaMetadataExtractor.ComputeSha256(request.FileStream) : null;
        if (checksum != null)
        {
            var duplicate = await FindByChecksumAsync(checksum, request.MissionId);
            if (duplicate != null)
            {
                _logger.LogInformation("Duplicate inspection media upload: Checksum={Checksum}, MediaId={MediaId}", checksum, duplicate.Id);
                return SignResult(UploadInspectionImageResult.From(duplicate, isDuplicate: true));
            }
        }

        // 2b. GPS trong EXIF là nơi chụp ảnh nên luôn ưu tiên; latitude/longitude FE gửi (vị trí thiết bị lúc upload)
        // chỉ dùng khi ảnh không có EXIF GPS. Giờ chụp: FE gửi thì dùng, không thì lấy EXIF, cuối cùng là giờ hiện tại.
        var exif = UavPms.OperationsService.Application.Common.Utilities.ExifMetadataExtractor.Extract(request.FileStream);
        var hasExifGps = exif.Latitude.HasValue && exif.Longitude.HasValue;
        double? effectiveLat = hasExifGps ? exif.Latitude : request.Latitude;
        double? effectiveLng = hasExifGps ? exif.Longitude : request.Longitude;
        DateTime effectiveCapturedAt = request.CapturedAt;
        if (effectiveCapturedAt == default && exif.CapturedAt.HasValue)
        {
            effectiveCapturedAt = exif.CapturedAt.Value;
        }
        if (effectiveCapturedAt == default) effectiveCapturedAt = DateTime.UtcNow;

        // 2c. FR-012: cột do BE quyết, FE không gửi cột. Có GPS (EXIF hoặc vị trí thiết bị) thì gắn cột mục tiêu gần nhất
        // (kể cả lỗi giữa khoảng cột); không có GPS thì để trống để Analyst gắn khi duyệt lỗi.
        var towerId = await NearestMissionTowerIdAsync(request.MissionId, effectiveLat, effectiveLng);

        // 3. Lưu file ảnh vào hệ thống
        string fileUrl;
        try
        {
            fileUrl = await _fileStorageService.SaveImageAsync(request.FileStream, request.FileName, cancellationToken);
        }
        catch (Exception ex)
        {
            throw new InfrastructureOperationException("STORAGE_FAILURE", "Failed to store inspection media.", ex);
        }

        // 4. Xác định loại media từ content type
        var mediaType = request.ContentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase)
            ? "Video"
            : "Image";
        var metadata = MediaMetadataExtractor.Extract(request.FileStream, request.ContentType);
        // Video DJI ghi GPS từng frame vào luồng phụ đề: lưu lộ trình để AI service gắn cột cho từng lỗi theo FrameTimeSeconds.
        var gpsTrackJson = mediaType == "Video"
            ? VideoGpsTrack.Serialize(VideoGpsTrack.Extract(request.FileStream))
            : null;

        // 5. Tạo bản ghi InspectionMedia
        var media = new InspectionMedia
        {
            Id = Guid.NewGuid(),
            MissionId = request.MissionId,
            TowerId = towerId,
            UploadedBy = currentUserId,
            CaptureLocation = effectiveLat.HasValue && effectiveLng.HasValue
                ? new Point(effectiveLng.Value, effectiveLat.Value) { SRID = 4326 }
                : null,
            MediaType = mediaType,
            FileUrl = fileUrl,
            AiProcessingStatus = InspectionMediaStates.AiQueued,
            ReviewStatus = InspectionMediaStates.ReviewPending,
            ValidationStatus = InspectionMediaStates.SyncLegacyValidationStatus(
                InspectionMediaStates.AiQueued, InspectionMediaStates.ReviewPending),
            CapturedAt = effectiveCapturedAt,
            CreatedBy = currentUserId,
            Checksum = checksum,
            FileSizeBytes = hasContent ? request.FileStream.Length : null,
            WidthPx = metadata.WidthPx,
            HeightPx = metadata.HeightPx,
            DurationSeconds = metadata.DurationSeconds,
            Fps = metadata.Fps,
            GpsTrackJson = gpsTrackJson
        };

        var integrationEvent = new InspectionMediaUploadedEvent
        {
            EventId = Guid.NewGuid(),
            MediaId = media.Id,
            MissionId = media.MissionId ?? Guid.Empty,
            TowerId = towerId,
            FileUrl = media.FileUrl,
            MediaType = media.MediaType,
            UploadedBy = currentUserId,
            CapturedAt = media.CapturedAt,
            Latitude = effectiveLat,
            Longitude = effectiveLng
        };

        var outboxMessage = new OutboxMessage
        {
            Id = integrationEvent.EventId,
            MessageType = nameof(InspectionMediaUploadedEvent),
            Payload = JsonSerializer.Serialize(integrationEvent),
            OccurredAt = integrationEvent.OccurredAt
        };

        try
        {
            if (_originalMediaWriteGate != null)
            {
                await _originalMediaWriteGate.ExecuteAsync(
                    request.MissionId,
                    ct => PersistMediaAsync(media, outboxMessage, ct),
                    cancellationToken);
            }
            else
            {
                await PersistMediaAsync(media, outboxMessage, cancellationToken);
            }
        }
        catch (BusinessRuleException)
        {
            await TryDeleteOrphanAsync(fileUrl, cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            // A concurrent upload of the same file won the unique checksum index: clean up orphan and return existing media.
            var concurrent = checksum != null ? await FindByChecksumAsync(checksum, request.MissionId) : null;
            await TryDeleteOrphanAsync(fileUrl, cancellationToken);
            if (concurrent != null)
            {
                return SignResult(UploadInspectionImageResult.From(concurrent, isDuplicate: true));
            }
            throw new InfrastructureOperationException("DATABASE_FAILURE", "Failed to persist inspection media.", ex);
        }

        if (_notifier != null)
        {
            try
            {
                await _notifier.NotifyAsync(new MissionLifecycleEventDto
                {
                    MissionId = request.MissionId.ToString(),
                    Type = "MEDIA_UPLOADED",
                    Status = media.MediaType,
                    Reason = media.FileUrl,
                    Timestamp = DateTime.UtcNow
                }, cancellationToken);
            }
            catch
            {
                // Non-blocking realtime event
            }
        }

        _logger.LogInformation(
            "Inspection image uploaded: MediaId={MediaId}, MissionId={MissionId}",
            media.Id, media.MissionId);

        return SignResult(UploadInspectionImageResult.From(media));
    }

    private UploadInspectionImageResult SignResult(UploadInspectionImageResult result)
    {
        result.FileUrl = _urlSigner.Sign(result.FileUrl) ?? result.FileUrl;
        return result;
    }

    private async Task PersistMediaAsync(InspectionMedia media, OutboxMessage outboxMessage, CancellationToken cancellationToken)
    {
        await _mediaRepository.AddAsync(media);
        // Sự kiện đi qua outbox trong cùng transaction với media để không mất / không phát khi lưu lỗi.
        await _outboxRepository.AddAsync(outboxMessage);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task TryDeleteOrphanAsync(string fileUrl, CancellationToken cancellationToken)
    {
        try
        {
            await _fileStorageService.DeleteImageAsync(fileUrl, cancellationToken);
        }
        catch (Exception ex)
        {
            // Không ghi file URL vào log để giữ bảo mật media (HC-01 / C-03).
            _logger.LogWarning(ex, "ORPHAN_MEDIA_CLEANUP_FAILED");
        }
    }

    /// <summary>
    /// Existing media with this checksum in the current mission.
    /// Checksum uniqueness is scoped to each mission, allowing the same media file to be inspected across multiple missions.
    /// </summary>
    private async Task<InspectionMedia?> FindByChecksumAsync(string checksum, Guid missionId)
    {
        var existing = (await _mediaRepository.FindAsync(m => m.Checksum == checksum && m.MissionId == missionId, track: false))?.FirstOrDefault();
        return existing;
    }

    /// <summary>
    /// FR-012: cột mục tiêu gần nhất của nhiệm vụ theo khoảng cách Haversine, hòa thì lấy sequence nhỏ hơn; không giới hạn
    /// bán kính (lỗi trên dây giữa hai cột vẫn gắn cột gần nhất). GPS thiếu / không hợp lệ hoặc cột thiếu tọa độ thì trả null
    /// để Analyst gắn tay khi duyệt.
    /// </summary>
    private async Task<Guid?> NearestMissionTowerIdAsync(Guid missionId, double? latitude, double? longitude)
    {
        if (latitude is not double lat || longitude is not double lon || !double.IsFinite(lat) || !double.IsFinite(lon))
            return null;
        if (lat is < -90 or > 90 || lon is < -180 or > 180)
            return null;

        var targets = await _missionTargetRepository.FindAsync(t => t.MissionId == missionId, track: false);
        if (targets.Count == 0)
            return null;

        var targetTowerIds = targets.Select(t => t.TowerId).ToList();
        var towers = await _towerRepository.FindAsync(t => targetTowerIds.Contains(t.Id) && t.Geom != null, track: false);
        return targets
            .Join(towers, target => target.TowerId, tower => tower.Id, (target, tower) => new
            {
                target.TowerId,
                target.Sequence,
                DistanceKm = UavScopeSuitabilityPolicy.HaversineKm(lat, lon, tower.Geom!.Coordinate.Y, tower.Geom.Coordinate.X)
            })
            .OrderBy(x => x.DistanceKm)
            .ThenBy(x => x.Sequence)
            .Select(x => (Guid?)x.TowerId)
            .FirstOrDefault();
    }
}

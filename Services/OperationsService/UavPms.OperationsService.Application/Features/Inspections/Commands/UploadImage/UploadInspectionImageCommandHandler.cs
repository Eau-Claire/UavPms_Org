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
    private readonly ILogger<UploadInspectionImageCommandHandler> _logger;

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
        IMissionRealtimeNotifier? notifier = null)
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
        _logger = logger;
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

        // 1b. State Machine Guard: Không cho phép nạp dữ liệu kiểm tra khi nhiệm vụ chưa thực thi hoặc bị hủy
        if (mission.Status is MissionStatus.Draft or MissionStatus.PendingAcceptance)
        {
            throw new BusinessRuleException("MISSION_NOT_EXECUTING_OR_COMPLETED", "Cannot upload inspection media before the mission is executing or completed.");
        }

        if (mission.Status == MissionStatus.Cancelled)
        {
            throw new BusinessRuleException("MISSION_CANCELLED", "Cannot upload inspection media for cancelled mission.");
        }

        // 1c. Kiểm tra cột điện (không bắt buộc: video hành lang có thể đi qua nhiều cột)
        if (request.TowerId.HasValue)
        {
            var tower = await _towerRepository.GetByIdAsync(request.TowerId.Value, track: false);
            if (tower == null)
            {
                throw new KeyNotFoundException($"Tower with ID '{request.TowerId}' was not found.");
            }
        }

        // 2. Quyền upload: xem CanUploadAsync (spec §4).
        if (!await CanUploadAsync(mission, cancellationToken))
        {
            throw new ForbiddenException("You are not assigned to this mission.");
        }
        var currentUserId = _currentUser.UserId;

        var targets = request.TowerId.HasValue
            ? await _missionTargetRepository.FindAsync(
                target => target.MissionId == request.MissionId && target.TowerId == request.TowerId.Value,
                track: false)
            : null;
        if (targets != null && targets.Count == 0)
        {
            throw new BusinessRuleException("The tower is not included in the mission inspection scope.");
        }

        // 2a. Checksum: the same file uploaded twice (e.g. an edge sync retry) returns the existing media.
        var hasContent = request.FileStream is { CanSeek: true } && request.FileStream.Length > 0;
        var checksum = hasContent ? MediaMetadataExtractor.ComputeSha256(request.FileStream) : null;
        if (checksum != null)
        {
            var duplicate = await FindByChecksumAsync(checksum, request.MissionId);
            if (duplicate != null)
            {
                _logger.LogInformation("Duplicate inspection media upload: Checksum={Checksum}, MediaId={MediaId}", checksum, duplicate.Id);
                return UploadInspectionImageResult.From(duplicate, isDuplicate: true);
            }
        }

        // 2b. Auto-extract EXIF GPS & timestamp if missing
        double? effectiveLat = request.Latitude;
        double? effectiveLng = request.Longitude;
        DateTime effectiveCapturedAt = request.CapturedAt;

        if (!effectiveLat.HasValue || !effectiveLng.HasValue || effectiveCapturedAt == default)
        {
            var exif = UavPms.OperationsService.Application.Common.Utilities.ExifMetadataExtractor.Extract(request.FileStream);
            effectiveLat ??= exif.Latitude;
            effectiveLng ??= exif.Longitude;
            if (effectiveCapturedAt == default && exif.CapturedAt.HasValue)
            {
                effectiveCapturedAt = exif.CapturedAt.Value;
            }
        }
        if (effectiveCapturedAt == default) effectiveCapturedAt = DateTime.UtcNow;

        // 2c. FR-012: không chọn cột thì gắn cột mục tiêu gần nhất theo GPS (kể cả lỗi giữa khoảng cột); không có GPS thì để trống.
        var towerId = request.TowerId ?? await NearestMissionTowerIdAsync(request.MissionId, effectiveLat, effectiveLng);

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
            ValidationStatus = "Pending",
            CapturedAt = effectiveCapturedAt,
            CreatedBy = currentUserId,
            Checksum = checksum,
            FileSizeBytes = hasContent ? request.FileStream.Length : null,
            WidthPx = metadata.WidthPx,
            HeightPx = metadata.HeightPx,
            DurationSeconds = metadata.DurationSeconds,
            Fps = metadata.Fps
        };

        var integrationEvent = new InspectionMediaUploadedEvent
        {
            EventId = Guid.NewGuid(),
            MediaId = media.Id,
            MissionId = media.MissionId,
            TowerId = towerId,
            FileUrl = media.FileUrl,
            MediaType = media.MediaType,
            UploadedBy = currentUserId,
            CapturedAt = media.CapturedAt,
            Latitude = effectiveLat,
            Longitude = effectiveLng
        };

        await _mediaRepository.AddAsync(media);
        // Sự kiện đi qua outbox trong cùng transaction với media để không mất / không phát khi lưu lỗi.
        await _outboxRepository.AddAsync(new OutboxMessage
        {
            Id = integrationEvent.EventId,
            MessageType = nameof(InspectionMediaUploadedEvent),
            Payload = JsonSerializer.Serialize(integrationEvent),
            OccurredAt = integrationEvent.OccurredAt
        });
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // A concurrent upload of the same file won the unique checksum index: return its media.
            var concurrent = checksum != null ? await FindByChecksumAsync(checksum, request.MissionId) : null;
            if (concurrent != null)
            {
                return UploadInspectionImageResult.From(concurrent, isDuplicate: true);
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
            "Inspection image uploaded: MediaId={MediaId}, MissionId={MissionId}, Url={FileUrl}",
            media.Id, media.MissionId, media.FileUrl);

        return UploadInspectionImageResult.From(media);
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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Configuration;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Media;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.AIInspectionService.Application.Features.FieldReports;

public sealed record CreateFieldReportCommand(
    string? TargetAssetType,
    Guid? TowerId,
    Guid? SpanId,
    string? CategoryCode,
    string? Severity,
    string? Description,
    Guid? SourceTicketId,
    IReadOnlyList<FieldReportUploadedFile> Files) : IRequest<FieldReportDto>;

public sealed class CreateFieldReportCommandHandler : IRequestHandler<CreateFieldReportCommand, FieldReportDto>
{
    private const long DefaultMaxBytes = MediaUploadLimits.MaxUploadSizeBytes;

    private readonly IAnomalyRepository _anomalyRepo;
    private readonly IGenericRepository<InspectionMedia> _mediaRepo;
    private readonly IGenericRepository<AnomalyMedia> _anomalyMediaRepo;
    private readonly IGenericRepository<Tower> _towerRepo;
    private readonly IGenericRepository<Span> _spanRepo;
    private readonly IGenericRepository<TransmissionLine> _lineRepo;
    private readonly IGenericRepository<DefectCategory> _categoryRepo;
    private readonly IGenericRepository<MaintenanceTicket> _ticketRepo;
    private readonly IMissionRepository _missionRepo;
    private readonly IUserRepository _userRepo;
    private readonly IGenericRepository<Notification> _notificationRepo;
    private readonly IGenericRepository<OutboxMessage> _outboxRepo;
    private readonly IFileStorageService _fileStorage;
    private readonly ICurrentUserServices _currentUser;
    private readonly IMissionAccessPolicy _accessPolicy;
    private readonly ISystemSettingService _settings;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IConfiguration? _configuration;
    private readonly IMediaUrlSigner _urlSigner;

    public CreateFieldReportCommandHandler(
        IAnomalyRepository anomalyRepo,
        IGenericRepository<InspectionMedia> mediaRepo,
        IGenericRepository<AnomalyMedia> anomalyMediaRepo,
        IGenericRepository<Tower> towerRepo,
        IGenericRepository<Span> spanRepo,
        IGenericRepository<TransmissionLine> lineRepo,
        IGenericRepository<DefectCategory> categoryRepo,
        IGenericRepository<MaintenanceTicket> ticketRepo,
        IMissionRepository missionRepo,
        IUserRepository userRepo,
        IGenericRepository<Notification> notificationRepo,
        IGenericRepository<OutboxMessage> outboxRepo,
        IFileStorageService fileStorage,
        ICurrentUserServices currentUser,
        IMissionAccessPolicy accessPolicy,
        ISystemSettingService settings,
        IUnitOfWork unitOfWork,
        IConfiguration? configuration = null,
        IMediaUrlSigner? urlSigner = null)
    {
        _urlSigner = urlSigner ?? NoOpMediaUrlSigner.Instance;
        _anomalyRepo = anomalyRepo;
        _mediaRepo = mediaRepo;
        _anomalyMediaRepo = anomalyMediaRepo;
        _towerRepo = towerRepo;
        _spanRepo = spanRepo;
        _lineRepo = lineRepo;
        _categoryRepo = categoryRepo;
        _ticketRepo = ticketRepo;
        _missionRepo = missionRepo;
        _userRepo = userRepo;
        _notificationRepo = notificationRepo;
        _outboxRepo = outboxRepo;
        _fileStorage = fileStorage;
        _currentUser = currentUser;
        _accessPolicy = accessPolicy;
        _settings = settings;
        _unitOfWork = unitOfWork;
        _configuration = configuration;
    }

    public async Task<FieldReportDto> Handle(CreateFieldReportCommand request, CancellationToken cancellationToken)
    {
        EnsureAllowedReporterRole();

        var (assetType, assetId) = FieldReportRules.ValidateAssetXor(request.TargetAssetType, request.TowerId, request.SpanId);
        var description = FieldReportRules.ValidateDescription(request.Description);
        var severity = FieldReportRules.ValidateSeverity(request.Severity);
        var files = ValidateFilesList(request.Files);

        var (regionId, tower, span) = await ResolveAndAuthorizeAssetAsync(assetType, assetId, cancellationToken);
        var category = await ResolveCategoryAsync(request.CategoryCode, cancellationToken);
        await ValidateSourceTicketAsync(request.SourceTicketId, regionId, cancellationToken);

        var maxBytes = await ResolveMaxFileSizeBytesAsync(cancellationToken);
        var uploadedMedia = await UploadMediaFilesAsync(files, maxBytes, tower?.Id, cancellationToken);

        var riskScore = await ResolveRiskScoreAsync(category, severity, cancellationToken);
        var now = DateTime.UtcNow;

        var anomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(),
            MediaId = null,
            AnalysisRunId = null,
            TargetAssetType = assetType,
            TowerId = tower?.Id,
            SpanId = span?.Id,
            SourceTicketId = request.SourceTicketId,
            ReportedById = _currentUser.UserId,
            Severity = severity,
            Description = description,
            CategoryId = category.Id,
            BoundingBox = "{}",
            ConfidenceScore = riskScore,
            ValidationStatus = DetectedAnomaly.StatusInReview,
            AnalystNotes = string.Empty,
            CreatedAt = now
        };

        await _anomalyRepo.AddAsync(anomaly);

        var mediaDtos = new List<FieldReportMediaItemDto>(uploadedMedia.Count);
        for (var i = 0; i < uploadedMedia.Count; i++)
        {
            var media = uploadedMedia[i];
            await _mediaRepo.AddAsync(media);
            await _anomalyMediaRepo.AddAsync(new AnomalyMedia
            {
                Id = Guid.NewGuid(),
                AnomalyId = anomaly.Id,
                MediaId = media.Id,
                DisplayOrder = i,
                CreatedAt = now
            });
            mediaDtos.Add(new FieldReportMediaItemDto(media.Id, _urlSigner.Sign(media.FileUrl) ?? media.FileUrl, media.MediaType, media.Source, i));
        }

        if (AnomalySeverityRules.IsEmergency(category.IsEmergencyClass, severity))
        {
            await NotifyRegionAnalystsAsync(anomaly, assetType, tower?.TowerCode ?? span?.SpanCode ?? string.Empty, regionId, now, cancellationToken);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new FieldReportDto
        {
            Id = anomaly.Id,
            TargetAssetType = assetType,
            TowerId = tower?.Id,
            TowerCode = tower?.TowerCode,
            SpanId = span?.Id,
            SpanCode = span?.SpanCode,
            RegionId = regionId,
            CategoryId = category.Id,
            CategoryCode = category.CategoryCode,
            CategoryName = category.CategoryName,
            Severity = severity,
            Description = description,
            ConfidenceScore = anomaly.ConfidenceScore,
            SourceTicketId = anomaly.SourceTicketId,
            ReportedById = anomaly.ReportedById,
            ValidationStatus = anomaly.ValidationStatus,
            AnalystNotes = anomaly.AnalystNotes,
            CreatedAt = anomaly.CreatedAt,
            MediaItems = mediaDtos
        };
    }

    private void EnsureAllowedReporterRole()
    {
        var allowed = _currentUser.Roles.Any(r =>
            string.Equals(r, UserRoles.SystemAdmin, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r, UserRoles.Inspector, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r, UserRoles.Technician, StringComparison.OrdinalIgnoreCase));
        if (!allowed)
            throw new ForbiddenException("FIELD_REPORT_ROLE_REQUIRED");
    }

    private static IReadOnlyList<FieldReportUploadedFile> ValidateFilesList(IReadOnlyList<FieldReportUploadedFile>? files)
    {
        var valid = (files ?? Array.Empty<FieldReportUploadedFile>())
            .Where(f => f != null && f.Length > 0 && !string.IsNullOrWhiteSpace(f.FileName))
            .ToList();
        if (valid.Count == 0)
            throw new BusinessRuleException("FILES_REQUIRED", "At least one photo or video is required.");
        if (valid.Count > FieldReportRules.MaxFilesPerReport)
            throw new BusinessRuleException("TOO_MANY_FILES", $"Maximum {FieldReportRules.MaxFilesPerReport} media files allowed per report.");
        return valid;
    }

    private async Task<(Guid RegionId, Tower? Tower, Span? Span)> ResolveAndAuthorizeAssetAsync(
        string assetType,
        Guid assetId,
        CancellationToken ct)
    {
        if (assetType == FieldReportRules.AssetTypeTower)
        {
            var tower = await _towerRepo.GetByIdAsync(assetId, false, ct);
            if (tower == null || tower.IsDeleted)
                throw new NotFoundException(nameof(Tower), assetId);
            if (!tower.IsActive)
                throw new BusinessRuleException("ASSET_INACTIVE", "Target tower is inactive.");
            if (!await _accessPolicy.IsInDirectRegionAsync(tower.RegionId))
                throw new ForbiddenException("REGION_OUTSIDE_SCOPE");
            return (tower.RegionId, tower, null);
        }

        var span = await _spanRepo.GetByIdAsync(assetId, false, ct);
        if (span == null || span.IsDeleted)
            throw new NotFoundException(nameof(Span), assetId);
        if (!span.IsActive)
            throw new BusinessRuleException("ASSET_INACTIVE", "Target span is inactive.");

        var line = await _lineRepo.GetByIdAsync(span.TransmissionLineId, false, ct);
        if (line == null || line.IsDeleted)
            throw new NotFoundException(nameof(TransmissionLine), span.TransmissionLineId);
        if (!await _accessPolicy.IsInDirectRegionAsync(line.RegionId))
            throw new ForbiddenException("REGION_OUTSIDE_SCOPE");

        return (line.RegionId, null, span);
    }

    private async Task<DefectCategory> ResolveCategoryAsync(string? categoryCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(categoryCode))
            throw new BusinessRuleException("INVALID_CATEGORY", "CategoryCode is required.");

        var normalized = categoryCode.Trim();
        var matches = await _categoryRepo.FindAsync(c => c.CategoryCode.ToUpper() == normalized.ToUpper(), track: false);
        var category = matches?.FirstOrDefault();
        if (category == null)
            throw new BusinessRuleException("INVALID_CATEGORY", $"Defect category '{normalized}' was not found.");

        return category;
    }

    private async Task ValidateSourceTicketAsync(Guid? sourceTicketId, Guid assetRegionId, CancellationToken ct)
    {
        if (!sourceTicketId.HasValue)
            return;

        var ticket = await _ticketRepo.GetByIdAsync(sourceTicketId.Value, false, ct);
        var canReferenceTicket = _currentUser.Roles.Contains(UserRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase) ||
            (_currentUser.Roles.Contains(UserRoles.Technician, StringComparer.OrdinalIgnoreCase) &&
             ticket?.TechnicianId == _currentUser.UserId);
        if (ticket == null || ticket.IsDeleted || !canReferenceTicket)
            throw new NotFoundException(nameof(MaintenanceTicket), sourceTicketId.Value);

        var sourceAnomaly = await _anomalyRepo.GetByIdWithDetailAsync(ticket.AnomalyId);
        Guid? ticketRegionId = sourceAnomaly?.Tower?.RegionId
            ?? sourceAnomaly?.Span?.TransmissionLine?.RegionId;
        if (ticketRegionId == null && ticket.MissionId is Guid missionId)
            ticketRegionId = (await _missionRepo.GetByIdAsync(missionId, false, ct))?.RegionId;

        if (ticketRegionId != assetRegionId)
            throw new NotFoundException(nameof(MaintenanceTicket), sourceTicketId.Value);
    }

    private async Task<long> ResolveMaxFileSizeBytesAsync(CancellationToken ct)
    {
        var serverCap = long.TryParse(_configuration?["InspectionMedia:MaxFileSizeBytes"], out var cap) && cap > 0
            ? cap
            : DefaultMaxBytes;
        var configuredMb = await _settings.GetIntAsync(SettingKeys.MediaMaxUploadSizeMb, MediaUploadLimits.MaxUploadSizeMb, ct);
        var settingBytes = configuredMb > 0 ? configuredMb * 1024L * 1024L : DefaultMaxBytes;
        return Math.Min(settingBytes, serverCap);
    }

    private async Task<List<InspectionMedia>> UploadMediaFilesAsync(
        IReadOnlyList<FieldReportUploadedFile> files,
        long maxBytes,
        Guid? towerId,
        CancellationToken ct)
    {
        var results = new List<InspectionMedia>(files.Count);
        var now = DateTime.UtcNow;

        foreach (var file in files)
        {
            if (file.Length > maxBytes)
                throw new BusinessRuleException("FILE_TOO_LARGE", $"Media file exceeds the maximum allowed size ({maxBytes} bytes).");

            if (!MediaFileValidator.IsAllowedExtension(file.FileName))
                throw new BusinessRuleException("INVALID_MEDIA_FILE", "Unsupported media file extension.");

            var mediaType = MediaFileValidator.IsVideoExtension(file.FileName) ? "Video" : "Image";
            var sanitizedName = MediaFileValidator.SanitizeFileName(file.FileName);
            await using var stream = file.OpenReadStream();
            await using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            buffer.Position = 0;

            if (!MediaFileValidator.IsValidSignature(buffer, file.ContentType, sanitizedName))
                throw new BusinessRuleException("INVALID_MEDIA_FILE", "File content signature does not match an allowed photo/video format.");

            var checksum = Convert.ToHexString(SHA256.HashData(buffer.ToArray())).ToLowerInvariant();
            buffer.Position = 0;
            var fileUrl = await _fileStorage.SaveImageAsync(buffer, sanitizedName);

            // Không lưu GPS và không đẩy FastAPI; Source = FieldReport, MissionId = null (BE-REQ-203).
            results.Add(new InspectionMedia
            {
                Id = Guid.NewGuid(),
                MissionId = null,
                Source = InspectionMedia.SourceFieldReport,
                TowerId = towerId,
                UploadedBy = _currentUser.UserId,
                CaptureLocation = null,
                MediaType = mediaType,
                FileUrl = fileUrl,
                Checksum = checksum,
                FileSizeBytes = buffer.Length,
                AiProcessingStatus = InspectionMediaStates.AiSkipped,
                ReviewStatus = InspectionMediaStates.ReviewHasAnomalies,
                ValidationStatus = InspectionMediaStates.SyncLegacyValidationStatus(
                    InspectionMediaStates.AiSkipped, InspectionMediaStates.ReviewHasAnomalies),
                CapturedAt = now,
                CreatedAt = now
            });
        }

        return results;
    }

    private Task<double> ResolveRiskScoreAsync(DefectCategory category, string severity, CancellationToken ct)
        => FieldReportRules.ResolveManualRiskScoreAsync(category.CategoryCode, category.SeverityWeight, severity, _settings, ct);

    private async Task NotifyRegionAnalystsAsync(
        DetectedAnomaly anomaly,
        string assetType,
        string assetCode,
        Guid regionId,
        DateTime now,
        CancellationToken ct)
    {
        var activeAnalystIds = await _userRepo.GetActiveUserIdsByRoleInRegionAsync(regionId, UserRoles.Analyst, ct);
        var recipientIds = FieldReportRules.DedupeRecipientIds(activeAnalystIds);

        foreach (var analystId in recipientIds)
        {
            var notification = new Notification
            {
                Id = Guid.NewGuid(),
                UserId = analystId,
                Type = NotificationTypes.FieldReportEmergency,
                ReferenceType = NotificationTypes.DetectedAnomalyReference,
                ReferenceId = anomaly.Id,
                Title = "Báo lỗi hiện trường khẩn cấp",
                Body = $"Có báo lỗi hiện trường mức Emergency tại {assetType} {assetCode} cần thẩm định ngay.",
                SentAt = now
            };
            await _notificationRepo.AddAsync(notification);

            var pushEvent = new NotificationPushEvent
            {
                UserId = analystId,
                NotificationId = notification.Id,
                Type = notification.Type,
                Title = notification.Title,
                Body = notification.Body,
                ReferenceType = notification.ReferenceType,
                ReferenceId = notification.ReferenceId,
                SentAt = now
            };
            await _outboxRepo.AddAsync(new OutboxMessage
            {
                Id = Guid.NewGuid(),
                MessageType = nameof(NotificationPushEvent),
                Payload = JsonSerializer.Serialize(pushEvent),
                OccurredAt = now
            });
        }
    }
}

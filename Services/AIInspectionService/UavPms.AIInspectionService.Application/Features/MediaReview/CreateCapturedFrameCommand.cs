using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Media;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.AIInspectionService.Application.Features.MediaReview;

/// <summary>Lưu ảnh frame cắt từ video trình duyệt (không đẩy FastAPI/RabbitMQ, BE-REQ-205 FR-004).</summary>
public sealed record CreateCapturedFrameCommand(
    Guid MissionId,
    Guid MediaId,
    double TimestampSeconds,
    string FileName,
    string ContentType,
    long FileLength,
    Func<Stream> OpenReadStream) : IRequest<CapturedFrameDto>;

public sealed class CreateCapturedFrameCommandHandler : IRequestHandler<CreateCapturedFrameCommand, CapturedFrameDto>
{
    private const long MaxFrameSizeBytes = 20L * 1024 * 1024;

    private readonly IGenericRepository<Mission> _missionRepo;
    private readonly IGenericRepository<InspectionMedia> _mediaRepo;
    private readonly IFileStorageService _fileStorage;
    private readonly ICurrentUserServices _currentUser;
    private readonly IMissionAccessPolicy _accessPolicy;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMediaUrlSigner _urlSigner;

    public CreateCapturedFrameCommandHandler(
        IGenericRepository<Mission> missionRepo,
        IGenericRepository<InspectionMedia> mediaRepo,
        IFileStorageService fileStorage,
        ICurrentUserServices currentUser,
        IMissionAccessPolicy accessPolicy,
        IUnitOfWork unitOfWork,
        IMediaUrlSigner? urlSigner = null)
    {
        _missionRepo = missionRepo;
        _mediaRepo = mediaRepo;
        _fileStorage = fileStorage;
        _currentUser = currentUser;
        _accessPolicy = accessPolicy;
        _unitOfWork = unitOfWork;
        _urlSigner = urlSigner ?? NoOpMediaUrlSigner.Instance;
    }

    public async Task<CapturedFrameDto> Handle(CreateCapturedFrameCommand request, CancellationToken cancellationToken)
    {
        var (_, parentMedia) = await AnalystMediaAccessGuard.LoadAndAuthorizeAsync(
            request.MissionId, request.MediaId, _missionRepo, _mediaRepo, _accessPolicy, cancellationToken);

        var parentError = InspectionMediaStates.ValidateCapturedFrameParent(
            parentMedia.MediaType, parentMedia.Source, request.TimestampSeconds, parentMedia.DurationSeconds);
        if (parentError.HasValue)
            throw new BusinessRuleException(parentError.Value.ErrorCode, parentError.Value.Message);

        var sanitizedName = await ValidateAndSaveAsync(request, cancellationToken);
        var now = DateTime.UtcNow;
        var actorId = _currentUser.UserId == Guid.Empty ? (Guid?)null : _currentUser.UserId;

        var frame = new InspectionMedia
        {
            Id = Guid.NewGuid(),
            MissionId = request.MissionId,
            TowerId = parentMedia.TowerId,
            UploadedBy = actorId,
            Source = InspectionMedia.SourceManualFrame,
            MediaType = "Image",
            FileUrl = sanitizedName.FileUrl,
            Checksum = null,
            FileSizeBytes = sanitizedName.FileSizeBytes,
            ParentMediaId = parentMedia.Id,
            TimestampSeconds = request.TimestampSeconds,
            AiProcessingStatus = InspectionMediaStates.AiSkipped,
            ReviewStatus = InspectionMediaStates.ReviewPending,
            ValidationStatus = InspectionMediaStates.SyncLegacyValidationStatus(
                InspectionMediaStates.AiSkipped, InspectionMediaStates.ReviewPending),
            CapturedAt = now,
            CreatedAt = now,
            CreatedBy = actorId
        };

        await _mediaRepo.AddAsync(frame);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new CapturedFrameDto(
            frame.Id,
            request.MissionId,
            frame.TowerId,
            frame.Source,
            frame.MediaType,
            _urlSigner.Sign(frame.FileUrl) ?? frame.FileUrl,
            frame.ParentMediaId,
            frame.TimestampSeconds,
            frame.AiProcessingStatus,
            frame.ReviewStatus,
            frame.ValidationStatus,
            frame.CreatedAt);
    }

    private async Task<(string FileUrl, long FileSizeBytes)> ValidateAndSaveAsync(
        CreateCapturedFrameCommand request,
        CancellationToken ct)
    {
        if (request.FileLength <= 0 || string.IsNullOrWhiteSpace(request.FileName))
            throw new BusinessRuleException("INVALID_MEDIA_FILE", "Captured frame image file is required.");

        if (request.FileLength > MaxFrameSizeBytes)
            throw new BusinessRuleException("FILE_TOO_LARGE", "Captured frame exceeds maximum allowed image size.");

        var sanitizedName = MediaFileValidator.SanitizeFileName(request.FileName);
        var ext = Path.GetExtension(sanitizedName).ToLowerInvariant();
        if (!MediaFileValidator.ImageExtensions.Contains(ext)
            || request.ContentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException("INVALID_MEDIA_FILE", "Captured frame must be a valid image file.");
        }

        await using var stream = request.OpenReadStream();
        await using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        buffer.Position = 0;

        if (!MediaFileValidator.IsValidSignature(buffer, request.ContentType, sanitizedName))
            throw new BusinessRuleException("INVALID_MEDIA_FILE", "Image signature verification failed.");

        buffer.Position = 0;
        var fileUrl = await _fileStorage.SaveImageAsync(buffer, sanitizedName);
        return (fileUrl, buffer.Length);
    }
}

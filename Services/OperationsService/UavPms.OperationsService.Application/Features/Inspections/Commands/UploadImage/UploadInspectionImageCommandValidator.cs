using FluentValidation;
using Microsoft.Extensions.Configuration;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Interfaces;

namespace UavPms.OperationsService.Application.Features.Inspections.Commands.UploadImage;

public class UploadInspectionImageCommandValidator : AbstractValidator<UploadInspectionImageCommand>
{
    private static readonly string[] AllowedContentTypes = { "image/jpeg", "image/webp", "image/png", "image/tiff", "video/mp4" };
    private static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".webp", ".png", ".tif", ".tiff", ".mp4" };
    
    private const long BytesPerMb = 1024 * 1024;
    // Trần máy chủ (gateway / Kestrel cũng chặn ở mức này): setting trong DB chỉ hạ được, không nâng quá.
    private readonly long _serverMaxFileSizeBytes;

    public UploadInspectionImageCommandValidator(IConfiguration? configuration = null, ISystemSettingService? settings = null)
    {
        _serverMaxFileSizeBytes = long.TryParse(configuration?["InspectionMedia:MaxFileSizeBytes"], out var configuredLimit)
            ? configuredLimit
            : MediaUploadLimits.MaxUploadSizeBytes;

        RuleFor(x => x.MissionId).NotEmpty().WithMessage("Mission ID is required.");
        
        RuleFor(x => x.FileStream).NotEmpty().WithMessage("File stream is required.");

        RuleFor(x => x.FileStream).NotNull().WithMessage("File stream cannot be null.")
             .Must(stream => stream != null && stream.Length > 0).WithMessage("Image file is required.");

        // Chạy trong pipeline (có ISystemSettingService) thì đọc giới hạn từ DB; tạo tay không có service thì dùng trần máy chủ.
        if (settings == null)
        {
            RuleFor(x => x.FileStream)
                .Must(stream => stream == null || stream.Length <= _serverMaxFileSizeBytes)
                .WithMessage($"File size exceeds the {_serverMaxFileSizeBytes / BytesPerMb}MB limit.");
        }
        else
        {
            RuleFor(x => x.FileStream).CustomAsync(async (stream, context, ct) =>
            {
                var maxBytes = await MaxFileSizeBytesAsync(settings, ct);
                if (stream != null && stream.Length > maxBytes)
                    context.AddFailure($"File size exceeds the {maxBytes / BytesPerMb}MB limit.");
            });
        }
         
        RuleFor(x => x.ContentType).NotEmpty().WithMessage("Content type is required.")
             .Must(ct => !string.IsNullOrEmpty(ct) && AllowedContentTypes.Contains(ct.ToLower()))
             .WithMessage("Invalid file type. Allowed: JPEG, PNG, WebP, TIFF, MP4.");

        RuleFor(x => x.FileName).NotEmpty()
            .Must(name => AllowedExtensions.Contains(Path.GetExtension(Path.GetFileName(name)).ToLowerInvariant()))
            .WithMessage("Invalid file extension. Allowed: JPEG, PNG, WebP, TIFF, MP4.");

        RuleFor(x => x)
            .Must(x => ExtensionMatchesMimeType(x.FileName, x.ContentType))
            .WithMessage("File extension does not match the declared MIME type.");

        RuleFor(x => x)
            .Must(x => InspectionMediaFileValidator.IsValid(x.FileStream, x.ContentType))
            .WithMessage("The file signature is invalid or the media cannot be decoded.");

        // Để trống (default) thì handler lấy giờ chụp từ EXIF, không có nữa mới dùng giờ hiện tại.
        RuleFor(x => x.CapturedAt)
            .Must(value => value.ToUniversalTime() <= DateTime.UtcNow.AddMinutes(5))
            .When(x => x.CapturedAt != default)
            .WithMessage("Capture timestamp is invalid.");

        RuleFor(x => x.Latitude)
            .InclusiveBetween(-90, 90).When(x => x.Latitude.HasValue);
        RuleFor(x => x.Longitude)
            .InclusiveBetween(-180, 180).When(x => x.Longitude.HasValue);
        RuleFor(x => x)
            .Must(x => x.Latitude.HasValue == x.Longitude.HasValue)
            .WithMessage("Latitude and longitude must be supplied together.");
    }

    /// <summary>Dung lượng tối đa = Media:MaxUploadSizeMb trong SystemSettings, không vượt trần máy chủ.</summary>
    private async Task<long> MaxFileSizeBytesAsync(ISystemSettingService settings, CancellationToken ct)
    {
        var serverMaxMb = (int)(_serverMaxFileSizeBytes / BytesPerMb);
        var configuredMb = await settings.GetIntAsync(SettingKeys.MediaMaxUploadSizeMb, serverMaxMb, ct);
        return configuredMb > 0 ? Math.Min(configuredMb * BytesPerMb, _serverMaxFileSizeBytes) : _serverMaxFileSizeBytes;
    }

    private static bool ExtensionMatchesMimeType(string fileName, string contentType)
    {
        var extension = Path.GetExtension(Path.GetFileName(fileName)).ToLowerInvariant();
        return contentType.ToLowerInvariant() switch
        {
            "image/jpeg" => extension is ".jpg" or ".jpeg",
            "image/png" => extension == ".png",
            "image/webp" => extension == ".webp",
            "image/tiff" => extension is ".tif" or ".tiff",
            "video/mp4" => extension == ".mp4",
            _ => false
        };
    }
}

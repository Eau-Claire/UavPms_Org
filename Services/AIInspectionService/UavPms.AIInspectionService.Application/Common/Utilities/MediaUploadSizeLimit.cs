using Microsoft.Extensions.Configuration;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Interfaces;
using UavPms.Shared.Contracts.Media;

namespace UavPms.AIInspectionService.Application.Common.Utilities;

/// <summary>
/// Dung lượng tối đa một tệp upload = Media:MaxUploadSizeMb (System Settings), không vượt trần server
/// (InspectionMedia:MaxFileSizeBytes, mặc định bằng trần Gateway). Dùng chung để mọi đường upload theo cùng một luật.
/// </summary>
public static class MediaUploadSizeLimit
{
    private const long BytesPerMb = 1024L * 1024L;

    public static async Task<long> ResolveMaxBytesAsync(
        ISystemSettingService? settings, IConfiguration? configuration, CancellationToken ct)
    {
        var serverCap = long.TryParse(configuration?["InspectionMedia:MaxFileSizeBytes"], out var cap) && cap > 0
            ? cap
            : MediaUploadLimits.MaxUploadSizeBytes;
        if (settings == null) return serverCap;

        var configuredMb = await settings.GetIntAsync(SettingKeys.MediaMaxUploadSizeMb, MediaUploadLimits.MaxUploadSizeMb, ct);
        var settingBytes = configuredMb > 0 ? configuredMb * BytesPerMb : MediaUploadLimits.MaxUploadSizeBytes;
        return Math.Min(settingBytes, serverCap);
    }
}

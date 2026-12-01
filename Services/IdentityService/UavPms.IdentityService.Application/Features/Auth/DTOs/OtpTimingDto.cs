namespace UavPms.IdentityService.Application.Features.Auth.DTOs;

/// <summary>
/// Thời hạn mã OTP vừa gửi và thời gian chờ gửi lại theo Otp:ExpiryMinutes / Otp:CooldownSeconds, để FE đếm ngược đúng
/// cấu hình thay vì giá trị cứng.
/// </summary>
public record OtpTimingDto(int OtpExpiresInSeconds, DateTime OtpExpiresAt, int ResendCooldownSeconds)
{
    public static OtpTimingDto From(UavPms.Shared.Contracts.Settings.OtpSettingsDto settings)
    {
        var expiresInSeconds = settings.ExpiryMinutes * 60;
        return new OtpTimingDto(expiresInSeconds, DateTime.UtcNow.AddSeconds(expiresInSeconds), settings.CooldownSeconds);
    }
}

using System.Globalization;

namespace UavPms.Shared.Contracts.Constants;

/// <summary>
/// Giờ Việt Nam (UTC+7, không có giờ mùa hè) chỉ để HIỂN THỊ cho người dùng: PDF, Excel, nội dung thông báo/email,
/// phần ngày trong mã sinh tự động. DB và mọi phép so sánh/hạn chót vẫn dùng UTC.
/// </summary>
public static class VietnamTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(7);
    public const string DateTimeFormat = "dd/MM/yyyy HH:mm";

    /// <summary>Đổi mốc UTC sang giờ Việt Nam (Kind = Unspecified để không bị hiểu nhầm là UTC).</summary>
    public static DateTime FromUtc(DateTime utc)
    {
        var asUtc = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return DateTime.SpecifyKind(asUtc + Offset, DateTimeKind.Unspecified);
    }

    /// <summary>Giờ Việt Nam hiện tại, dùng cho phần ngày trong mã (MS-/TCK-/TKT-).</summary>
    public static DateTime Now => FromUtc(DateTime.UtcNow);

    public static string Format(DateTime utc, string format = DateTimeFormat) =>
        FromUtc(utc).ToString(format, CultureInfo.InvariantCulture);

    public static string? Format(DateTime? utc, string format = DateTimeFormat) =>
        utc.HasValue ? Format(utc.Value, format) : null;
}

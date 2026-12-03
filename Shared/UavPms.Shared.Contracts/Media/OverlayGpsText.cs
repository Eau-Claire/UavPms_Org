using System.Globalization;
using System.Text.RegularExpressions;

namespace UavPms.Shared.Contracts.Media;

/// <summary>
/// Đọc tọa độ từ chữ OCR của lớp chữ camera in lên hình (ví dụ DJI Osmo: 10° 50' 30.16" N 106° 48' 33.87" E).
/// Nhận dạng độ-phút-giây (hoặc "lat, lng" thập phân); OCR hay mất dấu " hoặc chữ hướng nên các phần đó không bắt buộc.
/// </summary>
public static class OverlayGpsText
{
    // độ ° phút ' giây ["] [N|S|E|W]
    private static readonly Regex Dms = new(
        @"(?<deg>\d{1,3})\s*°\s*(?<min>\d{1,2})\s*'\s*(?<sec>\d{1,2}(?:[.,]\d+)?)\s*""?\s*(?<hem>[NSEW])?",
        RegexOptions.Compiled);

    // Thập phân cần ít nhất 4 chữ số lẻ để không nhầm với giờ / số khác trên hình.
    private static readonly Regex Decimal = new(
        @"(?<lat>-?\d{1,2}\.\d{4,})\s*[,;]?\s+(?<lng>-?\d{1,3}\.\d{4,})|(?<lat>-?\d{1,2}\.\d{4,})\s*[,;]\s*(?<lng>-?\d{1,3}\.\d{4,})",
        RegexOptions.Compiled);

    public static bool TryParse(string? text, out double latitude, out double longitude)
    {
        latitude = longitude = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var normalized = Normalize(text);
        if (TryParseDms(normalized, out latitude, out longitude) || TryParseDecimal(normalized, out latitude, out longitude))
            return IsValid(latitude, longitude);

        latitude = longitude = 0;
        return false;
    }

    private static bool TryParseDms(string text, out double latitude, out double longitude)
    {
        latitude = longitude = 0;
        var parts = new List<(double Value, char? Hemisphere)>();
        foreach (Match m in Dms.Matches(text))
        {
            var degrees = int.Parse(m.Groups["deg"].Value, CultureInfo.InvariantCulture);
            var minutes = int.Parse(m.Groups["min"].Value, CultureInfo.InvariantCulture);
            var seconds = double.Parse(m.Groups["sec"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            if (minutes >= 60 || seconds >= 60)
                return false;
            char? hemisphere = m.Groups["hem"].Success ? m.Groups["hem"].Value[0] : null;
            parts.Add((degrees + minutes / 60d + seconds / 3600d, hemisphere));
        }
        if (parts.Count < 2)
            return false;

        // Có chữ hướng thì theo chữ hướng; thiếu thì quy ước camera: vĩ độ in trước, kinh độ in sau.
        var lat = parts.FirstOrDefault(p => p.Hemisphere is 'N' or 'S');
        var lng = parts.FirstOrDefault(p => p.Hemisphere is 'E' or 'W');
        if (lat == default)
            lat = parts.First(p => p != lng);
        if (lng == default)
            lng = parts.First(p => p != lat);

        latitude = lat.Hemisphere == 'S' ? -lat.Value : lat.Value;
        longitude = lng.Hemisphere == 'W' ? -lng.Value : lng.Value;
        return true;
    }

    private static bool TryParseDecimal(string text, out double latitude, out double longitude)
    {
        latitude = longitude = 0;
        var m = Decimal.Match(text);
        if (!m.Success)
            return false;
        latitude = double.Parse(m.Groups["lat"].Value, CultureInfo.InvariantCulture);
        longitude = double.Parse(m.Groups["lng"].Value, CultureInfo.InvariantCulture);
        return true;
    }

    // OCR hay đọc ° thành º, ' thành ’ hoặc `, " thành ” hoặc ''.
    private static string Normalize(string text) => text
        .Replace('º', '°').Replace('˚', '°')
        .Replace('’', '\'').Replace('‘', '\'').Replace('`', '\'').Replace('′', '\'')
        .Replace('”', '"').Replace('“', '"').Replace('″', '"').Replace("''", "\"");

    private static bool IsValid(double latitude, double longitude) =>
        Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180 && !(latitude == 0 && longitude == 0);
}

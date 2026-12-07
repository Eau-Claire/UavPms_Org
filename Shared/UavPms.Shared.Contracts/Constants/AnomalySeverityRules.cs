namespace UavPms.Shared.Contracts.Constants;

/// <summary>
/// Quy tắc duy nhất toàn hệ thống xác định mức lỗi khẩn cấp (BE-REQ-210):
/// ưu tiên override của Analyst → mức lưu riêng của lỗi (OTHER/thủ công/hiện trường) → cờ DefectCategory.IsEmergencyClass.
/// </summary>
public static class AnomalySeverityRules
{
    public const string SeverityEmergency = "Emergency";
    public const string SeverityNormal = "Normal";

    public static bool IsEmergency(
        bool? categoryIsEmergencyClass,
        string? storedSeverity = null,
        string? overrideSeverity = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideSeverity))
        {
            var normalized = overrideSeverity.Trim();
            return string.Equals(normalized, SeverityEmergency, StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "Critical", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "Critical Risk", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "Urgent", StringComparison.OrdinalIgnoreCase);
        }

        // Lỗi OTHER / thủ công / hiện trường lưu mức riêng vào DetectedAnomaly.Severity, thắng cờ mặc định của danh mục.
        if (!string.IsNullOrWhiteSpace(storedSeverity))
            return string.Equals(storedSeverity.Trim(), SeverityEmergency, StringComparison.OrdinalIgnoreCase);

        return categoryIsEmergencyClass == true;
    }
}

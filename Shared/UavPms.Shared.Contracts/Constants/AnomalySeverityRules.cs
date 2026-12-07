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
        => throw new NotImplementedException("BE-REQ-210 RED stub");
}

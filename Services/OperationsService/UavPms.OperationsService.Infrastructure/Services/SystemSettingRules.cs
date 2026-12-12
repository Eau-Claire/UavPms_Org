using System;
using System.Collections.Generic;
using System.Globalization;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// #200: kiểu + khoảng hợp lệ của từng SystemSetting. Chặn ngay lúc Admin lưu, vì nếu lưu giá trị sai
/// thì code đọc sẽ âm thầm rơi về mặc định (hoặc chặn luôn nghiệp vụ, vd bán kính check-in âm).
/// </summary>
public static class SystemSettingRules
{
    private enum Kind { Int, Double }

    private sealed record Rule(Kind Kind, double Min, double Max, string Unit, bool MinExclusive = false, bool MaxExclusive = false);

    private static Rule Int(double min, double max, string unit) => new(Kind.Int, min, max, unit);
    private static Rule Num(double min, double max, string unit, bool minExclusive = false, bool maxExclusive = false) =>
        new(Kind.Double, min, max, unit, minExclusive, maxExclusive);

    private static readonly Dictionary<string, Rule> Rules = new(StringComparer.Ordinal)
    {
        [SettingKeys.OtpExpiryMinutes] = Int(1, 60, "phút"),
        [SettingKeys.OtpCooldownSeconds] = Int(1, 3600, "giây"),
        [SettingKeys.OtpMaxAttempts] = Int(1, 20, "lần"),

        [SettingKeys.AuthAccessTokenExpiryMinutes] = Int(1, 1440, "phút"),
        [SettingKeys.AuthRefreshTokenExpiryDays] = Int(1, 90, "ngày"),
        [SettingKeys.AuthDeviceTrustDays] = Int(1, 365, "ngày"),
        [SettingKeys.AuthStepUpTokenExpiryMinutes] = Int(1, 60, "phút"),
        [SettingKeys.AuthVerificationTokenExpiryMinutes] = Int(1, 1440, "phút"),

        // Điểm AI được đọc bằng GetIntAsync (thang 0–100), nên chỉ nhận số nguyên.
        [SettingKeys.AiCriticalScoreThreshold] = Int(0, 100, "điểm"),
        [SettingKeys.AiHighScoreThreshold] = Int(0, 100, "điểm"),
        [SettingKeys.AiMediumScoreThreshold] = Int(0, 100, "điểm"),
        [SettingKeys.AiEmergencyWeight] = Int(0, 100, "điểm"),
        [SettingKeys.AiMaxConfidenceWeight] = Int(0, 100, "điểm"),
        [SettingKeys.AiTimeoutSeconds] = Int(1, 3600, "giây"),
        [SettingKeys.AiRunTimeoutMinutes] = Int(1, 1440, "phút"),

        [SettingKeys.DroneCriticalBatteryThreshold] = Num(0, 100, "%"),
        [SettingKeys.DroneWarningBatteryThreshold] = Num(0, 100, "%"),
        [SettingKeys.DroneMinRfLinkThreshold] = Num(0, 100, "%"),
        [SettingKeys.DroneInspectionValidityDays] = Int(1, 3650, "ngày"),

        [SettingKeys.AssessmentValidityHours] = Int(1, MissionResourceGuard.MaxAssessmentValidityHours, "giờ"),
        [SettingKeys.AssessmentMaxWindMetersPerSecond] = Num(0, 60, "m/s", minExclusive: true),
        [SettingKeys.AssessmentAverageSpeedKmh] = Num(0, 200, "km/h", minExclusive: true),
        [SettingKeys.AssessmentReserveBatteryPercent] = Num(0, 100, "%", minExclusive: true, maxExclusive: true),
        [SettingKeys.AssessmentInspectionMinutesPerTower] = Num(0, 600, "phút", minExclusive: true),
        [SettingKeys.AssessmentMaxSplitFlights] = Int(1, 20, "chuyến"),
        [SettingKeys.AssessmentFallbackTowerSpacingKm] = Num(0, 10, "km", minExclusive: true),

        [SettingKeys.ScheduleDefaultPlannedDurationHours] = Int(1, 24, "giờ"),

        // #201: không vượt trần Gateway Ocelot, nếu không Admin thấy cấu hình nhưng upload vẫn bị chặn.
        [SettingKeys.MediaMaxUploadSizeMb] = Int(1, MediaUploadLimits.MaxUploadSizeMb, "MB"),

        [SettingKeys.MissionConfirmationDeadlineHours] = Int(1, 720, "giờ"),
        [SettingKeys.MissionStartToleranceMinutes] = Int(0, 1440, "phút"),
        [SettingKeys.MissionCheckInGeofenceRadiusMeters] = Num(0, 10000, "m", minExclusive: true),

        [SettingKeys.MaintenanceEmergencySlaDays] = Int(1, 365, "ngày"),
        [SettingKeys.MaintenanceStandardSlaDays] = Int(1, 365, "ngày"),

        [SettingKeys.DefectOtherNormalRiskScore] = Num(0, 1, ""),
        [SettingKeys.DefectOtherEmergencyRiskScore] = Num(0, 1, ""),

        [SettingKeys.ReminderCheckInUpcomingMinutes] = Int(1, 1440, "phút"),
        [SettingKeys.ReminderCheckInOverdueMinutes] = Int(1, 1440, "phút"),
        [SettingKeys.ReminderMissionOverdueMinutes] = Int(1, 1440, "phút"),
        [SettingKeys.ReminderEmergencyReviewMinutes] = Int(1, 1440, "phút"),
        [SettingKeys.ReminderMaintenanceDueHours] = Int(1, 720, "giờ"),
        [SettingKeys.ReminderMaintenanceEmergencyDueHours] = Int(1, 720, "giờ"),
        [SettingKeys.ReminderMaintenanceVerificationDays] = Int(1, 30, "ngày"),
    };

    /// <summary>Ném <see cref="ArgumentException"/> khi giá trị sai kiểu hoặc ngoài khoảng. Khóa chuỗi (AiLabel:*, model) chỉ cần không rỗng.</summary>
    public static void Validate(string key, string value)
    {
        if (!Rules.TryGetValue(key, out var rule)) return;

        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
            throw new ArgumentException($"'{key}' phải là số.");
        if (rule.Kind == Kind.Int && !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            throw new ArgumentException($"'{key}' phải là số nguyên.");

        var tooLow = rule.MinExclusive ? number <= rule.Min : number < rule.Min;
        var tooHigh = rule.MaxExclusive ? number >= rule.Max : number > rule.Max;
        if (!tooLow && !tooHigh) return;

        var range = (rule.MinExclusive ? "(" : "[") + rule.Min.ToString(CultureInfo.InvariantCulture) + "; "
            + rule.Max.ToString(CultureInfo.InvariantCulture) + (rule.MaxExclusive ? ")" : "]");
        throw new ArgumentException($"'{key}' phải trong khoảng {range} {rule.Unit}".TrimEnd() + ".");
    }
}

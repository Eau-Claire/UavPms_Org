namespace UavPms.Shared.Contracts.Constants;

public static class SettingKeys
{
    // OTP
    public const string OtpExpiryMinutes = "Otp:ExpiryMinutes";
    public const string OtpCooldownSeconds = "Otp:CooldownSeconds";
    public const string OtpMaxAttempts = "Otp:MaxAttempts";

    // Authentication & Tokens
    public const string AuthAccessTokenExpiryMinutes = "Auth:AccessTokenExpiryMinutes";
    public const string AuthRefreshTokenExpiryDays = "Auth:RefreshTokenExpiryDays";
    public const string AuthDeviceTrustDays = "Auth:DeviceTrustDays";
    public const string AuthStepUpTokenExpiryMinutes = "Auth:StepUpTokenExpiryMinutes";
    public const string AuthVerificationTokenExpiryMinutes = "Auth:VerificationTokenExpiryMinutes";

    // AI & Evaluation
    public const string AiCriticalScoreThreshold = "Ai:CriticalScoreThreshold";
    public const string AiHighScoreThreshold = "Ai:HighScoreThreshold";
    public const string AiMediumScoreThreshold = "Ai:MediumScoreThreshold";
    public const string AiEmergencyWeight = "Ai:EmergencyWeight";
    public const string AiMaxConfidenceWeight = "Ai:MaxConfidenceWeight";
    public const string AiDefaultPreferredModel = "Ai:DefaultPreferredModel";
    public const string AiTimeoutSeconds = "Ai:TimeoutSeconds";
    /// <summary>Số phút lượt AI ở Queued/Processing không có kết quả thì chuyển Failed (AI_TIMEOUT), mặc định 30.</summary>
    public const string AiRunTimeoutMinutes = "Ai:RunTimeoutMinutes";

    // Drone & Assessments
    public const string DroneCriticalBatteryThreshold = "Drone:CriticalBatteryThreshold";
    public const string DroneWarningBatteryThreshold = "Drone:WarningBatteryThreshold";
    public const string DroneMinRfLinkThreshold = "Drone:MinRfLinkThreshold";
    /// <summary>Điện áp pin tối thiểu (V) khi kiểm định kỹ thuật UAV; dưới mức này hạng mục BATTERY_VOLTAGE không đạt (mặc định 21).</summary>
    public const string DroneMinBatteryVoltage = "Drone:MinBatteryVoltage";
    /// <summary>Số vệ tinh GNSS tối thiểu khi kiểm định kỹ thuật UAV; dưới mức này hạng mục GPS_SATELLITES không đạt (mặc định 10).</summary>
    public const string DroneMinGnssSatellites = "Drone:MinGnssSatellites";
    public const string DroneInspectionValidityDays = "Drone:InspectionValidityDays";
    /// <summary>Default validity window for a pre-mission assessment after evaluation, in hours (default 168h = 7 days).</summary>
    public const string AssessmentValidityHours = "Assessment:ValidityHours";
    /// <summary>Tốc độ gió tối đa (m/s, dự báo Open-Meteo ở 10 m) cho phép trong khung bay MF01 (mặc định 12).</summary>
    public const string AssessmentMaxWindMetersPerSecond = "Assessment:MaxWindMetersPerSecond";
    /// <summary>MF01 BR-21: tốc độ bay trung bình (km/h) để ước tính thời gian chuyến bay (mặc định 36 = 10 m/s).</summary>
    public const string AssessmentAverageSpeedKmh = "Assessment:AverageSpeedKmh";
    /// <summary>MF01 BR-21: % pin giữ lại dự phòng, không tính vào thời gian bay hiệu dụng (mặc định 20).</summary>
    public const string AssessmentReserveBatteryPercent = "Assessment:ReserveBatteryPercent";
    /// <summary>MF01 BR-21: số phút kiểm tra tại mỗi cột (mặc định 3).</summary>
    public const string AssessmentInspectionMinutesPerTower = "Assessment:InspectionMinutesPerTower";
    /// <summary>MF01 BR-21: số chuyến bay tách tối đa vẫn coi là phù hợp (mặc định 4).</summary>
    public const string AssessmentMaxSplitFlights = "Assessment:MaxSplitFlights";
    /// <summary>MF01 BR-21: khoảng cách (km) dùng cho cột thiếu tọa độ khi ước tính chiều dài hành lang (mặc định 0.35).</summary>
    public const string AssessmentFallbackTowerSpacingKm = "Assessment:FallbackTowerSpacingKm";
    /// <summary>Default planned duration in hours when an inspection schedule auto-creates an assessment (default 4h).</summary>
    public const string ScheduleDefaultPlannedDurationHours = "Schedule:DefaultPlannedDurationHours";

    // Media
    /// <summary>Dung lượng tối đa (MB) mỗi ảnh / video upload (mặc định 50); không vượt trần máy chủ InspectionMedia:MaxFileSizeBytes.</summary>
    public const string MediaMaxUploadSizeMb = "Media:MaxUploadSizeMb";

    // Missions (MF02/MF03)
    /// <summary>Default confirmation deadline after dispatch, in hours (BR-31); capped at the planned start.</summary>
    public const string MissionConfirmationDeadlineHours = "Mission:ConfirmationDeadlineHours";
    /// <summary>How long before the planned start a mission may be started, in minutes (BR-38).</summary>
    public const string MissionStartToleranceMinutes = "Mission:StartToleranceMinutes";
    /// <summary>Maximum allowed distance in meters from the target tower when checking in on site.</summary>
    public const string MissionCheckInGeofenceRadiusMeters = "Mission:CheckInGeofenceRadiusMeters";

    // Maintenance Tickets (MF04)
    /// <summary>Default due-date SLA in days for emergency maintenance tickets auto-created from AI review.</summary>
    public const string MaintenanceEmergencySlaDays = "Maintenance:EmergencySlaDays";
    /// <summary>Default due-date SLA in days for standard/high maintenance tickets auto-created from AI review.</summary>
    public const string MaintenanceStandardSlaDays = "Maintenance:StandardSlaDays";

    // Field Report & Manual Defect Defaults (BE-REQ-203)
    /// <summary>Default risk score (0..1) for manual OTHER category defects with Normal severity.</summary>
    public const string DefectOtherNormalRiskScore = "Defect:OtherNormalRiskScore";
    /// <summary>Default risk score (0..1) for manual OTHER category defects with Emergency severity.</summary>
    public const string DefectOtherEmergencyRiskScore = "Defect:OtherEmergencyRiskScore";

    // Nhắc hạn & quá hạn tự động (spec §5.6)
    /// <summary>Số phút trước giờ bắt đầu thì nhắc Inspector chưa check-in (mặc định 30). Thiếu dòng setting thì dùng mặc định.</summary>
    public const string ReminderCheckInUpcomingMinutes = "Reminder:CheckInUpcomingMinutes";
    /// <summary>Minutes after the planned start before an assigned inspector without check-in is reported overdue (default 15).</summary>
    public const string ReminderCheckInOverdueMinutes = "Reminder:CheckInOverdueMinutes";
    /// <summary>Số phút sau giờ kết thúc dự kiến mà nhiệm vụ chưa đóng thì cảnh báo Manager (mặc định 30).</summary>
    public const string ReminderMissionOverdueMinutes = "Reminder:MissionOverdueMinutes";
    /// <summary>Minutes an emergency defect may wait for review before the mission analyst is reminded (default 30).</summary>
    public const string ReminderEmergencyReviewMinutes = "Reminder:EmergencyReviewMinutes";
    /// <summary>Hours before the due date to remind about a normal maintenance ticket (default 24).</summary>
    public const string ReminderMaintenanceDueHours = "Reminder:MaintenanceDueHours";
    /// <summary>Hours before the due date to remind about an emergency maintenance ticket (default 2).</summary>
    public const string ReminderMaintenanceEmergencyDueHours = "Reminder:MaintenanceEmergencyDueHours";
    /// <summary>Số ngày phiếu nằm ở chờ nghiệm thu không có thay đổi thì nhắc Manager nghiệm thu (mặc định 2).</summary>
    public const string ReminderMaintenanceVerificationDays = "Reminder:MaintenanceVerificationDays";
}

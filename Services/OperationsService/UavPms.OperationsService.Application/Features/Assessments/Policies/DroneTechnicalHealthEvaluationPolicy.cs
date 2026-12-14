using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Domain.Enums;

namespace UavPms.OperationsService.Application.Features.Assessments.Policies;

public record EvaluatedMetricResult(
    string MetricCode,
    string Subsystem,
    decimal? NumericValue,
    bool? BoolValue,
    string? ValueText,
    string? Unit,
    bool Passed,
    bool Critical,
    string Severity,
    bool IsRequired
);

public record DroneTechnicalEvaluationResult(
    DroneTechnicalInspectionStatus Status,
    TechnicalHealth Health,
    IReadOnlyList<EvaluatedMetricResult> Metrics,
    bool AnyCriticalFailed,
    bool AnyWarning
);

/// <summary>
/// BR-22 / BR-23: an inspection is Failed when a critical item fails. Health is Critical when a critical item fails,
/// Warning when a non-critical item fails or a battery reading is in the warning band, otherwise Healthy.
/// A critical or required item without any reading (no Passed, BoolValue or NumericValue) fails.
/// Chỉ số đo (pin %, điện áp, số vệ tinh GNSS, tín hiệu RF): FE gửi số đo thô, BE so với ngưỡng trong SystemSettings
/// theo mã chỉ số và tự chốt Đạt/Không đạt; Passed/BoolValue client gửi kèm bị bỏ qua khi đã có số đo.
/// </summary>
public static class DroneTechnicalHealthEvaluationPolicy
{
    private static readonly HashSet<string> KnownCriticalCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "BATTERY_HEALTH",
        "BATTERY",
        "IMU_CALIBRATION",
        "IMU",
        "GPS_RTK_FIX",
        "GPS_FIX",
        "GPS",
        "ESC_PROPULSION",
        "PROPULSION",
        "MOTORS",
        "PROP_INTEGRITY",
        "FRAME_BODY",
        "FLIGHT_CONTROLLER",
        "RF_LINK_TELEMETRY",
        "TELEMETRY",
        // Mã của form kiểm định BIST trên FE: hỏng một trong các hạng mục này thì UAV không được bay.
        "BATTERY_PERCENT",
        "BATTERY_VOLTAGE",
        "GPS_SATELLITES",
        "RF_SIGNAL_QUALITY",
        "FRAME_INTEGRITY",
        "PROPELLERS_OK",
        "MOTORS_OK",
        "CAMERA_PAYLOAD_OK"
    };

    private static readonly HashSet<string> BatteryCodes = new(StringComparer.OrdinalIgnoreCase) { "BATTERY_HEALTH", "BATTERY", "BATTERY_PERCENT" };
    private static readonly HashSet<string> RfLinkCodes = new(StringComparer.OrdinalIgnoreCase) { "RF_LINK_TELEMETRY", "TELEMETRY", "RF_SIGNAL_QUALITY" };
    private const string BatteryVoltageCode = "BATTERY_VOLTAGE";
    private const string GnssSatellitesCode = "GPS_SATELLITES";

    public static bool IsKnownCritical(string metricCode) => KnownCriticalCodes.Contains(metricCode);

    public static DroneTechnicalEvaluationResult Evaluate(
        IReadOnlyList<DroneMetricSubmitDto>? requestedMetrics,
        double? droneBatteryLevel)
        => Evaluate(requestedMetrics, droneBatteryLevel, new UavPms.Shared.Contracts.Settings.DroneThresholdSettingsDto());

    public static DroneTechnicalEvaluationResult Evaluate(
        IReadOnlyList<DroneMetricSubmitDto>? requestedMetrics,
        double? droneBatteryLevel,
        UavPms.Shared.Contracts.Settings.DroneThresholdSettingsDto? settings)
    {
        settings ??= new UavPms.Shared.Contracts.Settings.DroneThresholdSettingsDto();
        var criticalBatteryThreshold = (decimal)settings.CriticalBatteryThreshold;
        var warningBatteryThreshold = (decimal)settings.WarningBatteryThreshold;

        if (requestedMetrics == null || requestedMetrics.Count == 0)
        {
            throw new BusinessRuleException(
                "METRICS_REQUIRED",
                "Technical inspection requires at least one diagnostic or telemetry metric.");
        }

        if (requestedMetrics.Any(m => m == null || string.IsNullOrWhiteSpace(m.MetricCode) || string.IsNullOrWhiteSpace(m.Subsystem)))
        {
            throw new BusinessRuleException(
                "METRICS_REQUIRED",
                "Every metric needs a metric code and a subsystem.");
        }

        // Check duplicates for (Subsystem, MetricCode)
        var duplicate = requestedMetrics
            .GroupBy(m => $"{m.Subsystem.Trim()}:{m.MetricCode.Trim()}", StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => g.Count() > 1);

        if (duplicate != null)
        {
            throw new BusinessRuleException(
                "DUPLICATE_METRIC",
                $"Duplicate metric code '{duplicate.Key}' is not allowed in a single inspection.");
        }

        var evaluatedMetrics = new List<EvaluatedMetricResult>();
        var anyCriticalFailed = false;
        var anyFailed = false;
        var anyBatteryWarning = false;

        foreach (var m in requestedMetrics)
        {
            // A known critical item stays critical even when the client omits or clears the flag (BR-22).
            var critical = KnownCriticalCodes.Contains(m.MetricCode) || m.Critical;
            var mustHaveReading = critical || m.IsRequired;
            bool passed;
            string severity;

            if (BatteryCodes.Contains(m.MetricCode))
            {
                decimal? batteryVal = m.NumericValue ?? (droneBatteryLevel.HasValue ? (decimal)droneBatteryLevel.Value : null);
                if (!batteryVal.HasValue)
                {
                    // No level at all: only an explicit verdict counts; otherwise the item has no reading.
                    passed = m.Passed ?? m.BoolValue ?? !mustHaveReading;
                    severity = passed ? "Low" : "Critical";
                }
                else if (batteryVal.Value < criticalBatteryThreshold)
                {
                    passed = false;
                    severity = "Critical";
                }
                else if (batteryVal.Value < warningBatteryThreshold)
                {
                    // BR-23: a low battery passes with a warning.
                    passed = true;
                    anyBatteryWarning = true;
                    severity = "Medium";
                }
                else
                {
                    passed = true;
                    severity = "Low";
                }

            }
            else if (MinimumFor(m.MetricCode, settings) is decimal minimum)
            {
                // Có số đo thì BE tự chốt theo ngưỡng; chỉ khi không có số đo mới dùng kết luận Đạt/Không đạt client gửi.
                if (m.NumericValue.HasValue)
                    passed = m.NumericValue.Value >= minimum;
                else
                    passed = m.Passed ?? m.BoolValue ?? !mustHaveReading;

                severity = passed ? "Low" : (critical ? "Critical" : "Medium");
            }
            else
            {
                if (m.Passed.HasValue)
                    passed = m.Passed.Value;
                else if (m.BoolValue.HasValue)
                    passed = m.BoolValue.Value;
                else if (m.NumericValue.HasValue)
                    passed = m.NumericValue.Value >= 0;
                else
                    passed = !mustHaveReading;

                severity = passed
                    ? "Low"
                    : (critical ? "Critical" : (string.IsNullOrWhiteSpace(m.Severity) || m.Severity.Equals("Critical", StringComparison.OrdinalIgnoreCase) ? "Medium" : m.Severity));
            }

            if (!passed)
            {
                anyFailed = true;
                if (critical)
                    anyCriticalFailed = true;
            }

            evaluatedMetrics.Add(new EvaluatedMetricResult(
                m.MetricCode,
                m.Subsystem,
                m.NumericValue,
                m.BoolValue,
                m.ValueText,
                m.Unit,
                passed,
                critical,
                severity,
                m.IsRequired
            ));
        }

        var status = anyCriticalFailed
            ? DroneTechnicalInspectionStatus.Failed
            : DroneTechnicalInspectionStatus.Passed;

        var anyWarning = !anyCriticalFailed && (anyFailed || anyBatteryWarning);
        var health = anyCriticalFailed
            ? TechnicalHealth.Critical
            : (anyWarning ? TechnicalHealth.Warning : TechnicalHealth.Healthy);

        return new DroneTechnicalEvaluationResult(
            status,
            health,
            evaluatedMetrics,
            anyCriticalFailed,
            anyWarning
        );
    }

    /// <summary>Ngưỡng tối thiểu (SystemSettings) của chỉ số đo theo mã; null khi mã không có ngưỡng số.</summary>
    private static decimal? MinimumFor(string metricCode, UavPms.Shared.Contracts.Settings.DroneThresholdSettingsDto settings)
    {
        if (RfLinkCodes.Contains(metricCode))
            return (decimal)settings.MinRfLinkThreshold;
        if (string.Equals(metricCode, BatteryVoltageCode, StringComparison.OrdinalIgnoreCase))
            return (decimal)settings.MinBatteryVoltage;
        if (string.Equals(metricCode, GnssSatellitesCode, StringComparison.OrdinalIgnoreCase))
            return settings.MinGnssSatellites;
        return null;
    }
}

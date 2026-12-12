using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UavPms.OperationsService.Application.Features.Assessments.Policies;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Infrastructure.Services;

/// <summary>
/// Thêm dòng SystemSettings cho các ngưỡng mới mà DB chưa có, để Admin thấy và chỉnh được trên màn Cài đặt.
/// Chỉ chèn key còn thiếu (kể cả dòng đã xóa mềm cũng coi là có), không bao giờ ghi đè giá trị Admin đã chỉnh.
/// Đây là dữ liệu cấu hình, không đổi schema nên không cần migration.
/// </summary>
public sealed class SystemSettingDefaultsSeeder : IHostedService
{
    /// <summary>Ngưỡng có mặc định trong code nhưng chưa được seed bằng migration.</summary>
    public static readonly IReadOnlyList<SystemSetting> Defaults = new[]
    {
        new SystemSetting
        {
            Key = SettingKeys.ReminderCheckInUpcomingMinutes,
            Value = DeadlineReminderJob.DefaultCheckInUpcomingMinutes.ToString(),
            Description = "Minutes before the planned start to remind inspectors who have not checked in (in-app only)",
            Category = "Reminder",
            DataType = "Int"
        },
        new SystemSetting
        {
            Key = SettingKeys.ReminderMaintenanceVerificationDays,
            Value = DeadlineReminderJob.DefaultMaintenanceVerificationDays.ToString(),
            Description = "Days a maintenance ticket may wait in PendingVerification before its manager is reminded (in-app only)",
            Category = "Reminder",
            DataType = "Int"
        },
        new SystemSetting
        {
            Key = SettingKeys.AssessmentValidityHours,
            Value = MissionResourceGuard.DefaultAssessmentValidityHours.ToString(CultureInfo.InvariantCulture),
            Description = "Hiệu lực hồ sơ MF01 tính theo giờ, tối đa 168 giờ",
            Category = "Mission",
            DataType = "Int"
        },
        new SystemSetting
        {
            Key = SettingKeys.AssessmentReserveBatteryPercent,
            Value = FlightPlanningSettings.Default.ReserveBatteryPercent.ToString(CultureInfo.InvariantCulture),
            Description = "Phần trăm pin dự phòng khi ước tính chuyến bay MF01",
            Category = "Mission",
            DataType = "Double"
        },
        // #200: thời lượng mặc định khi mission thiếu PlannedEnd, trước đây cộng 2 giờ cứng trong code.
        new SystemSetting
        {
            Key = SettingKeys.ScheduleDefaultPlannedDurationHours,
            Value = MissionResourceGuard.DefaultSchedulePlannedDurationHours.ToString(CultureInfo.InvariantCulture),
            Description = "Thời lượng mặc định (giờ) của nhiệm vụ khi có giờ bắt đầu nhưng thiếu giờ kết thúc",
            Category = "Mission",
            DataType = "Int"
        }
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SystemSettingDefaultsSeeder> _logger;

    public SystemSettingDefaultsSeeder(IServiceScopeFactory scopeFactory, ILogger<SystemSettingDefaultsSeeder> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var added = await AddMissingAsync(db, cancellationToken);
            if (added > 0)
                _logger.LogInformation("Added {Count} missing system settings with default values.", added);
        }
        catch (Exception ex)
        {
            // Thiếu dòng setting thì code vẫn dùng mặc định, nên lỗi ở đây không được chặn service khởi động.
            _logger.LogWarning(ex, "Could not add missing system settings; code defaults stay in effect.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Chèn các key trong <see cref="Defaults"/> mà DB chưa có; trả về số dòng đã thêm.</summary>
    public static async Task<int> AddMissingAsync(ApplicationDbContext db, CancellationToken ct)
    {
        var keys = Defaults.Select(d => d.Key).ToList();
        // Key là unique trên cả dòng đã xóa mềm, nên phải bỏ query filter khi kiểm tra.
        var existing = await db.SystemSettings
            .IgnoreQueryFilters()
            .Where(s => keys.Contains(s.Key))
            .Select(s => s.Key)
            .ToListAsync(ct);

        var missing = Defaults.Where(d => !existing.Contains(d.Key)).ToList();
        foreach (var setting in missing)
        {
            db.SystemSettings.Add(new SystemSetting
            {
                Key = setting.Key,
                Value = setting.Value,
                Description = setting.Description,
                Category = setting.Category,
                DataType = setting.DataType
            });
        }

        if (missing.Count > 0)
            await db.SaveChangesAsync(ct);
        return missing.Count;
    }
}

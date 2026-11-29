using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using UavPms.NotificationService.Domain.Interfaces.Repositories;
using UavPms.NotificationService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.NotificationService.API.Jobs;

public class PushNotificationsJob
{
    // Hangfire chạy 1 worker: mỗi lượt phải ngắn để không chặn các job khác. Trước đây một lượt gửi lại hàng nghìn email lỗi
    // mất khoảng 18 phút và làm hàng đợi tồn hơn 50.000 job (11/11–29/11/2026).
    public const int MaxNotificationsPerRun = 200;

    // Email khẩn gửi lỗi được thử lại ở các lượt sau, nhưng quá 24 giờ thì bỏ để không thử lại mãi.
    public static readonly TimeSpan EmailRetryWindow = TimeSpan.FromHours(24);

    private readonly ILogger<PushNotificationsJob> _logger;
    private readonly IServiceScopeFactory _scopeFactory;

    public PushNotificationsJob(ILogger<PushNotificationsJob> logger, IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
    }

    public async Task Execute()
    {
        _logger.LogInformation("PushNotificationsJob started scanning for unpushed notifications...");

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var notificationRepository = scope.ServiceProvider.GetRequiredService<INotificationRepository>();
            var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            // Fetch all notifications not pushed yet
            var unpushedNotifications = await notificationRepository.GetUnpushedNotificationsWithActiveUserAsync(MaxNotificationsPerRun);

            if (unpushedNotifications.Count == 0)
            {
                _logger.LogInformation("No new unpushed notifications found.");
                return;
            }

            _logger.LogInformation("Found {Count} unpushed notifications to dispatch.", unpushedNotifications.Count);

            foreach (var notification in unpushedNotifications)
            {
                // Spec Luồng 5 mục 3 / §5.6: email chỉ dành cho việc khẩn; loại khác đã có SignalR + DB nên chỉ đánh dấu
                // đã xử lý kênh email để job không quét lại mỗi phút.
                if (!NotificationTypes.SendsEmail(notification.Type))
                {
                    notification.MarkAsPushed();
                    continue;
                }

                try
                {
                    var user = notification.User;
                    if (user != null && !string.IsNullOrEmpty(user.Email))
                    {
                        // Không ghi email người nhận vào log (dữ liệu cá nhân), chỉ ghi mã thông báo.
                        _logger.LogInformation("Sending email for notification {NotificationId}", notification.Id);
                        await emailService.SendEmailAsync(user.Email, notification.Title, notification.Body);
                    }
                    else
                    {
                        _logger.LogWarning("Notification {NotificationId} cannot be pushed. User email is null or missing.", notification.Id);
                    }

                    // Đánh dấu cả khi thiếu email để không thử lại vô hạn với user không hợp lệ.
                    notification.MarkAsPushed();
                }
                catch (Exception ex)
                {
                    if (notification.SentAt < DateTime.UtcNow - EmailRetryWindow)
                    {
                        notification.MarkAsPushed();
                        _logger.LogError(ex, "Giving up email for notification {NotificationId} after the retry window.", notification.Id);
                        continue;
                    }

                    // Còn trong cửa sổ thử lại: không đánh dấu để lượt sau gửi lại.
                    _logger.LogError(ex, "Failed to push notification {NotificationId} to user email.", notification.Id);
                }
            }

            // Save all updates to DB
            await unitOfWork.SaveChangesAsync();
            _logger.LogInformation("Successfully completed pushing pending notifications.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred during PushNotificationsJob execution.");
        }
    }
}

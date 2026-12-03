using System.Threading.Tasks;

namespace UavPms.NotificationService.Domain.Interfaces.Services;

/// <summary>Email thông báo nghiệp vụ; OTP và quên mật khẩu do IdentityService gửi.</summary>
public interface IEmailService
{
    Task SendEmailAsync(string toEmail, string subject, string body);
}

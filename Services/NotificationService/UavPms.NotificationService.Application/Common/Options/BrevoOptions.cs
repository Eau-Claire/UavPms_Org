using System.ComponentModel.DataAnnotations;

namespace UavPms.NotificationService.Application.Common.Options;

/// <summary>Cấu hình Brevo (API email giao dịch), cùng biến môi trường Brevo__* với IdentityService.</summary>
public class BrevoOptions
{
    public const string SectionName = "Brevo";

    [Required(ErrorMessage = "ApiKey is required")]
    public string ApiKey { get; init; } = string.Empty;

    [Required(ErrorMessage = "FromEmail is required")]
    [EmailAddress(ErrorMessage = "FromEmail must be a valid email address")]
    public string FromEmail { get; init; } = string.Empty;

    public string FromName { get; init; } = "UavPms Notification System";
}

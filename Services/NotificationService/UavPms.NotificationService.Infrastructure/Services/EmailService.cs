using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using UavPms.NotificationService.Application.Common.Options;
using UavPms.NotificationService.Domain.Interfaces.Services;

namespace UavPms.NotificationService.Infrastructure.Services;

/// <summary>Gửi email thông báo qua API giao dịch Brevo (v3/smtp/email), giống IdentityService.</summary>
public class EmailService : IEmailService
{
    private const string SendEmailPath = "v3/smtp/email";

    private readonly HttpClient _httpClient;
    private readonly BrevoOptions _options;

    public EmailService(HttpClient httpClient, IOptions<BrevoOptions> options)
    {
        _httpClient = httpClient;
        _options = options.Value;
    }

    public async Task SendEmailAsync(string toEmail, string subject, string body)
    {
        // Thiếu cấu hình thì dừng trước khi gọi Brevo để lỗi rõ ràng, không lộ địa chỉ người nhận trong log.
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new InvalidOperationException("Brevo:ApiKey is not configured.");
        }

        if (string.IsNullOrWhiteSpace(_options.FromEmail))
        {
            throw new InvalidOperationException("Brevo:FromEmail is not configured.");
        }

        var payload = new
        {
            sender = new { email = _options.FromEmail, name = _options.FromName },
            to = new[] { new { email = toEmail } },
            subject,
            textContent = body,
            htmlContent = body
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, SendEmailPath) { Content = JsonContent.Create(payload) };
        request.Headers.Add("api-key", _options.ApiKey);
        request.Headers.Accept.ParseAdd("application/json");

        using var response = await _httpClient.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Brevo returned status code {(int)response.StatusCode} ({response.StatusCode}).",
                inner: null,
                response.StatusCode);
        }
    }
}

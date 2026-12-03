using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Options;
using UavPms.NotificationService.Application.Common.Options;
using UavPms.NotificationService.Domain.Interfaces.Services;
using UavPms.NotificationService.Infrastructure.Services;
using Xunit;

namespace UavPms.NotificationService.Tests.Features.Email;

/// <summary>
/// Human Owner 03/12: toàn hệ thống gửi email qua Brevo (như IdentityService), gỡ hẳn SendGrid. NotificationService chỉ gửi
/// email thông báo (PushNotificationsJob) qua API giao dịch Brevo v3/smtp/email với cấu hình Brevo:*.
/// </summary>
public class EmailServiceTests
{
    [Fact]
    public async Task SendEmailAsync_PostsToBrevoTransactionalEndpoint()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created, "{\"messageId\":\"m-1\"}");

        await Service(handler, apiKey: "test-api-key").SendEmailAsync("manager@example.test", "Urgent ticket", "Body");

        handler.Method.Should().Be(HttpMethod.Post);
        handler.RequestUri.Should().Be(new System.Uri("https://api.brevo.com/v3/smtp/email"));
        handler.ApiKey.Should().Be("test-api-key");
        handler.Body.Should().Contain("manager@example.test").And.Contain("sender@example.test").And.Contain("Urgent ticket");
    }

    [Fact]
    public async Task SendEmailAsync_SurfacesBrevoStatusOnFailure()
    {
        var handler = new RecordingHandler(HttpStatusCode.Unauthorized, "{\"message\":\"Key not found\"}");

        var act = () => Service(handler, apiKey: "bad").SendEmailAsync("manager@example.test", "S", "B");

        var error = await act.Should().ThrowAsync<HttpRequestException>();
        error.Which.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SendEmailAsync_RejectsMissingApiKey_BeforeCallingBrevo()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created, "{}");

        var act = () => Service(handler, apiKey: "").SendEmailAsync("manager@example.test", "S", "B");

        await act.Should().ThrowAsync<System.InvalidOperationException>().WithMessage("Brevo:ApiKey is not configured.");
        handler.RequestCount.Should().Be(0);
    }

    [Fact]
    public void NoSendGridLeft_AndOnlyNotificationEmailIsExposed()
    {
        typeof(EmailService).Assembly.GetReferencedAssemblies().Should().NotContain(a => a.Name == "SendGrid");
        typeof(IEmailService).GetMethods().Select(m => m.Name).Should().BeEquivalentTo(nameof(IEmailService.SendEmailAsync));
    }

    private static EmailService Service(HttpMessageHandler handler, string apiKey)
    {
        var options = Options.Create(new BrevoOptions { ApiKey = apiKey, FromEmail = "sender@example.test", FromName = "UAV-PMS" });
        var client = new HttpClient(handler) { BaseAddress = new System.Uri("https://api.brevo.com/") };
        return new EmailService(client, options);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _response;

        public RecordingHandler(HttpStatusCode status, string response)
        {
            _status = status;
            _response = response;
        }

        public HttpMethod? Method { get; private set; }
        public System.Uri? RequestUri { get; private set; }
        public string? ApiKey { get; private set; }
        public string Body { get; private set; } = string.Empty;
        public int RequestCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            Method = request.Method;
            RequestUri = request.RequestUri;
            ApiKey = request.Headers.TryGetValues("api-key", out IEnumerable<string>? values) ? values.Single() : null;
            Body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(_status) { Content = new StringContent(_response) };
        }
    }
}

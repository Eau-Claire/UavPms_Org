using Polly.CircuitBreaker;
using Polly.Timeout;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using UavPms.AIInspectionService.Application.Interfaces;

namespace UavPms.AIInspectionService.Infrastructure.Services;

public sealed class ModalOptions
{
    public string? Url { get; set; }
    public string? Key { get; set; }
    public string? Secret { get; set; }
}

public sealed class ModalDefectDetector(HttpClient http, IOptions<ModalOptions> options) : IDefectDetector
{
    public async Task<DetectorOutput> DetectAsync(byte[] image, CancellationToken ct)
    {
        var config = options.Value;
        if (!Uri.TryCreate(config.Url, UriKind.Absolute, out var url) ||
            url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length != 0 ||
            string.IsNullOrWhiteSpace(config.Key) || string.IsNullOrWhiteSpace(config.Secret))
            throw new InferenceException("AI_PROVIDER_NOT_CONFIGURED");

        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(image) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        request.Headers.Add("Modal-Key", config.Key);
        request.Headers.Add("Modal-Secret", config.Secret);
        try
        {
            using var response = await http.SendAsync(request, ct);
            var status = (int)response.StatusCode;
            if (status == 429 || status >= 500)
                throw new InferenceException("AI_PROVIDER_UNAVAILABLE", transient: true);
            if (!response.IsSuccessStatusCode)
                throw new InferenceException("AI_PROVIDER_REJECTED");
            var result = await response.Content.ReadFromJsonAsync<DetectorOutput>(ct);
            if (result == null || result.Width <= 0 || result.Height <= 0 || result.Detections == null ||
                string.IsNullOrWhiteSpace(result.Model) || result.Model.Length > 100)
                throw new InferenceException("AI_PROVIDER_INVALID_RESPONSE");
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InferenceException("AI_PROVIDER_TIMEOUT", transient: true);
        }
        catch (TimeoutRejectedException)
        {
            throw new InferenceException("AI_PROVIDER_TIMEOUT", transient: true);
        }
        catch (BrokenCircuitException)
        {
            throw new InferenceException("AI_PROVIDER_UNAVAILABLE", transient: true);
        }
        catch (HttpRequestException)
        {
            throw new InferenceException("AI_PROVIDER_UNAVAILABLE", transient: true);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new InferenceException("AI_PROVIDER_INVALID_RESPONSE");
        }
    }
}
using System.Net;
using Microsoft.Extensions.Options;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Infrastructure.Services;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

public sealed class DirectModalProviderTests
{
    private static ModalDefectDetector Client(HttpMessageHandler handler)
        => new(new HttpClient(handler), Options.Create(new ModalOptions
        {
            Url = "https://inference.example.invalid/detect", Key = "test-key", Secret = "test-secret"
        }));

    [Fact]
    public async Task SendsRawImageAndMapsProviderCoordinates()
    {
        byte[] image = [255, 216, 255, 217];
        var client = Client(new FakeHandler(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("test-key", request.Headers.GetValues("Modal-Key").Single());
            Assert.Equal("test-secret", request.Headers.GetValues("Modal-Secret").Single());
            Assert.Equal("image/jpeg", request.Content!.Headers.ContentType!.MediaType);
            Assert.Equal(image, await request.Content.ReadAsByteArrayAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"model":"test","width":100,"height":50,"detections":[{"class_name":"bird_nest","confidence":0.9,"bbox_xyxy":[5,6,20,24]}]}""",
                    System.Text.Encoding.UTF8, "application/json")
            };
        }));

        var output = await client.DetectAsync(image, CancellationToken.None);
        Assert.Equal(100, output.Width);
        Assert.Equal("bird_nest", Assert.Single(output.Detections).ClassName);
        Assert.Equal(new double[] { 5, 6, 20, 24 }, output.Detections[0].Box);
    }

    [Theory]
    [InlineData(400, false)]
    [InlineData(401, false)]
    [InlineData(302, false)]
    [InlineData(429, true)]
    [InlineData(503, true)]
    public async Task ClassifiesProviderFailuresWithoutLoggingPayload(int code, bool retry)
    {
        var client = Client(new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)code))));
        var ex = await Assert.ThrowsAsync<InferenceException>(() => client.DetectAsync([], CancellationToken.None));
        Assert.Equal(retry, ex.Transient);
    }

    [Fact]
    public async Task DistinguishesHttpTimeoutAndHostCancellation()
    {
        var client = Client(new FakeHandler((_, _) => throw new OperationCanceledException()));
        var timeout = await Assert.ThrowsAsync<InferenceException>(() => client.DetectAsync([], CancellationToken.None));
        Assert.Equal("AI_PROVIDER_TIMEOUT", timeout.Code);
        Assert.True(timeout.Transient);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.DetectAsync([], cancelled.Token));
    }

    [Fact]
    public void DetectionIdsUseUuidV5AndAreStablePerFrameAndDetection()
    {
        var id = Guid.Parse("01b65d42-2afd-44a0-8e12-68db28aab313");
        var first = DirectAiAnalysis.StableId(id, 0, 2);
        Assert.Equal('5', first.ToString()[14]);
        Assert.Equal(first, DirectAiAnalysis.StableId(id, 0, 2));
        Assert.NotEqual(first, DirectAiAnalysis.StableId(id, 1, 2));
        Assert.NotEqual(first, DirectAiAnalysis.StableId(id, 0, 3));
    }

    [Fact]
    public void SamplesAtRealCfrAndVfrMediaTimestamps()
    {
        var cfr = DirectAiAnalysis.SampleFrames(Enumerable.Range(0, 61).Select(i => i / 30d).ToArray());
        Assert.Equal(new[] { 0, 30, 60 }, cfr.Select(x => x.Index));
        Assert.Equal(new[] { 0d, 1d, 2d }, cfr.Select(x => x.Seconds));
        var vfr = DirectAiAnalysis.SampleFrames([0, 0.24, 0.94, 1.31, 1.92, 2.12, 2.5]);
        Assert.Equal(new[] { 0, 3, 5 }, vfr.Select(x => x.Index));
        Assert.Equal(new[] { 0d, 1.31, 2.12 }, vfr.Select(x => x.Seconds));
    }
    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }
}
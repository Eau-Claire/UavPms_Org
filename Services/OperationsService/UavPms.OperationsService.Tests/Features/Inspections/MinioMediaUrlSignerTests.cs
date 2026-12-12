using FluentAssertions;
using UavPms.Shared.Contracts.Settings;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Inspections;

public class MinioMediaUrlSignerTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 12, 8, 0, 0, TimeSpan.Zero);

    private static MinioOptions CreateOptions(
        int expirySeconds = 600,
        string? publicBaseUrl = null) => new()
        {
            Endpoint = "127.0.0.1:9000",
            AccessKey = "minio-test-key",
            SecretKey = "minio-test-secret",
            Bucket = "uav-media",
            UseSsl = false,
            PublicBaseUrl = publicBaseUrl,
            PresignedUrlExpirySeconds = expirySeconds
        };

    [Fact]
    public void Sign_DefaultExpiry_Produces600SecondsSigV4PresignedUrl()
    {
        var signer = new MinioMediaUrlSigner(CreateOptions(), () => FixedUtcNow);

        var signed = signer.Sign("http://127.0.0.1:9000/uav-media/2026/12/flight clip.mp4");

        signed.Should().NotBeNull();
        signed.Should().StartWith("http://127.0.0.1:9000/uav-media/2026/12/flight%20clip.mp4?");
        signed.Should().Contain("X-Amz-Algorithm=AWS4-HMAC-SHA256");
        signed.Should().Contain("X-Amz-Expires=600");
        signed.Should().Contain("X-Amz-Date=20261212T080000Z");
        signed.Should().Contain("X-Amz-SignedHeaders=host");
        signed.Should().Contain("X-Amz-Signature=");
    }

    [Fact]
    public void Sign_CustomExpiryAndUpperClamp_RespectsBounds()
    {
        var shortSigner = new MinioMediaUrlSigner(CreateOptions(expirySeconds: 45), () => FixedUtcNow);
        shortSigner.Sign("uav-media/2026/12/a.jpg").Should().Contain("X-Amz-Expires=45");

        var excessiveSigner = new MinioMediaUrlSigner(CreateOptions(expirySeconds: 9_999_999), () => FixedUtcNow);
        excessiveSigner.Sign("uav-media/2026/12/a.jpg").Should().Contain("X-Amz-Expires=604800");
    }

    [Fact]
    public void Sign_PublicBaseUrlDifferentFromEndpoint_SignsDirectlyForPublicHostAndHandlesLegacyEndpointUrl()
    {
        var options = CreateOptions(publicBaseUrl: "https://media.uav.example.com");
        var signer = new MinioMediaUrlSigner(options, () => FixedUtcNow);

        var fromPublic = signer.Sign("https://media.uav.example.com/uav-media/2026/12/img.png");
        var fromLegacyEndpoint = signer.Sign("http://127.0.0.1:9000/uav-media/2026/12/img.png");
        var fromRawKey = signer.Sign("uav-media/2026/12/img.png");

        fromPublic.Should().StartWith("https://media.uav.example.com/uav-media/2026/12/img.png?");
        fromLegacyEndpoint.Should().Be(fromPublic);
        fromRawKey.Should().Be(fromPublic);
    }

    [Fact]
    public void Sign_ExistingQueryOnManagedUrl_ReSignsCleanlyWithoutDuplicatingParams()
    {
        var signer = new MinioMediaUrlSigner(CreateOptions(), () => FixedUtcNow);

        var signed = signer.Sign("http://127.0.0.1:9000/uav-media/2026/12/a.jpg?X-Amz-Signature=old&foo=bar");

        signed.Should().NotContain("X-Amz-Signature=old");
        signed.Should().NotContain("foo=bar");
        signed.Should().Contain("X-Amz-Expires=600");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/images/local-sample.jpg")]
    [InlineData("blob:http://localhost:5173/1234")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("https://cdn.other.example/uav-media/photo.jpg")]
    public void Sign_OutOfScopeUrls_PassThroughUnchanged(string? input)
    {
        var signer = new MinioMediaUrlSigner(CreateOptions(), () => FixedUtcNow);

        signer.Sign(input).Should().Be(input);
    }
}

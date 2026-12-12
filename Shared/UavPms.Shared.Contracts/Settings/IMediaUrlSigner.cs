using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace UavPms.Shared.Contracts.Settings;

/// <summary>
/// Ký URL HTTPS/HTTP có hạn cho đối tượng thuộc bucket nội bộ tại biên response sau kiểm quyền;
/// URL ngoài phạm vi (/images/, blob:, external host) được giữ nguyên.
/// </summary>
public interface IMediaUrlSigner
{
    string? Sign(string? url);
}

public sealed class NoOpMediaUrlSigner : IMediaUrlSigner
{
    public static readonly NoOpMediaUrlSigner Instance = new();

    private NoOpMediaUrlSigner() { }

    public string? Sign(string? url) => url;
}

/// <summary>
/// Tạo AWS S3 SigV4 presigned GET URL trực tiếp theo host truy cập từ trình duyệt (<see cref="MinioOptions.ResolvedPublicBaseUrl"/>)
/// để tránh lệch header Host sau khi ký. Không lưu URL đã ký vào DB/event và không ghi vào log.
/// </summary>
public sealed class MinioMediaUrlSigner : IMediaUrlSigner
{
    private const string Region = "us-east-1";
    private const string Service = "s3";

    private readonly string _accessKey;
    private readonly string _secretKey;
    private readonly string _bucket;
    private readonly int _expirySeconds;
    private readonly Uri? _publicUri;
    private readonly string _managedBasePrefix;
    private readonly string _endpointBasePrefix;
    private readonly string _rawBucketPrefix;
    private readonly Func<DateTimeOffset> _utcNow;

    public MinioMediaUrlSigner(MinioOptions options, Func<DateTimeOffset>? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _accessKey = options.AccessKey?.Trim() ?? string.Empty;
        _secretKey = options.SecretKey?.Trim() ?? string.Empty;
        _bucket = (options.Bucket ?? string.Empty).Trim().Trim('/');
        _expirySeconds = options.ResolvedPresignedUrlExpirySeconds;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);

        var resolvedBase = options.ResolvedPublicBaseUrl;
        if (!string.IsNullOrWhiteSpace(_accessKey)
            && !string.IsNullOrWhiteSpace(_secretKey)
            && !string.IsNullOrWhiteSpace(_bucket)
            && Uri.TryCreate(resolvedBase, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            _publicUri = uri;
            _managedBasePrefix = $"{resolvedBase}/{_bucket}/";
            var endpointTrimmed = options.Endpoint?.Trim().TrimEnd('/') ?? string.Empty;
            var endpointBase = string.IsNullOrWhiteSpace(endpointTrimmed)
                ? string.Empty
                : $"{(options.UseSsl ? "https" : "http")}://{endpointTrimmed}";
            _endpointBasePrefix = string.IsNullOrWhiteSpace(endpointBase) ? string.Empty : $"{endpointBase}/{_bucket}/";
            _rawBucketPrefix = $"{_bucket}/";
        }
        else
        {
            _managedBasePrefix = string.Empty;
            _endpointBasePrefix = string.Empty;
            _rawBucketPrefix = string.Empty;
        }
    }

    public string? Sign(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || _publicUri == null)
            return url;

        var trimmed = url.Trim();
        var objectKey = ExtractManagedObjectKey(trimmed);
        if (string.IsNullOrWhiteSpace(objectKey))
            return url;

        var now = _utcNow().UtcDateTime;
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var dateStamp = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var credentialScope = $"{dateStamp}/{Region}/{Service}/aws4_request";

        var hostHeader = _publicUri.IsDefaultPort
            ? _publicUri.Host.ToLowerInvariant()
            : $"{_publicUri.Host.ToLowerInvariant()}:{_publicUri.Port}";

        var basePath = _publicUri.AbsolutePath.TrimEnd('/');
        var encodedBucket = Uri.EscapeDataString(_bucket);
        var encodedObject = EncodePathSegments(objectKey);
        var canonicalUri = $"{basePath}/{encodedBucket}/{encodedObject}";

        // Tham số canonical query sắp đúng thứ tự ASCII theo đặc tả AWS SigV4.
        var canonicalQuery =
            $"X-Amz-Algorithm=AWS4-HMAC-SHA256" +
            $"&X-Amz-Credential={Uri.EscapeDataString($"{_accessKey}/{credentialScope}")}" +
            $"&X-Amz-Date={amzDate}" +
            $"&X-Amz-Expires={_expirySeconds.ToString(CultureInfo.InvariantCulture)}" +
            $"&X-Amz-SignedHeaders=host";

        var canonicalRequest =
            $"GET\n{canonicalUri}\n{canonicalQuery}\nhost:{hostHeader}\n\nhost\nUNSIGNED-PAYLOAD";

        var stringToSign =
            $"AWS4-HMAC-SHA256\n{amzDate}\n{credentialScope}\n{Sha256HexLower(canonicalRequest)}";

        var signingKey = DeriveSigningKey(_secretKey, dateStamp);
        var signature = Convert.ToHexStringLower(HmacSha256(signingKey, stringToSign));

        return $"{_publicUri.Scheme}://{hostHeader}{canonicalUri}?{canonicalQuery}&X-Amz-Signature={signature}";
    }

    private string? ExtractManagedObjectKey(string trimmed)
    {
        var sepIndex = trimmed.IndexOfAny(['?', '#']);
        var pathOnly = sepIndex >= 0 ? trimmed[..sepIndex] : trimmed;

        if (pathOnly.StartsWith(_managedBasePrefix, StringComparison.OrdinalIgnoreCase))
            return pathOnly[_managedBasePrefix.Length..];

        if (!string.IsNullOrEmpty(_endpointBasePrefix)
            && pathOnly.StartsWith(_endpointBasePrefix, StringComparison.OrdinalIgnoreCase))
            return pathOnly[_endpointBasePrefix.Length..];

        if (!pathOnly.StartsWith('/')
            && !pathOnly.Contains("://", StringComparison.Ordinal)
            && pathOnly.StartsWith(_rawBucketPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return pathOnly[_rawBucketPrefix.Length..];
        }

        return null;
    }

    private static string EncodePathSegments(string key)
    {
        var segments = key.TrimStart('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return string.Join("/", segments.Select(s => Uri.EscapeDataString(Uri.UnescapeDataString(s))));
    }

    private static byte[] DeriveSigningKey(string secretKey, string dateStamp)
    {
        var kSecret = Encoding.UTF8.GetBytes("AWS4" + secretKey);
        var kDate = HmacSha256(kSecret, dateStamp);
        var kRegion = HmacSha256(kDate, Region);
        var kService = HmacSha256(kRegion, Service);
        return HmacSha256(kService, "aws4_request");
    }

    private static byte[] HmacSha256(byte[] key, string data)
        => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));

    private static string Sha256HexLower(string data)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(data)));
}

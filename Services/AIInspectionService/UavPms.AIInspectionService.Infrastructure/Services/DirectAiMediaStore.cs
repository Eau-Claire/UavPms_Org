using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using UavPms.Shared.Contracts.Media;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.AIInspectionService.Infrastructure.Services;

public interface IDirectAiMediaStore
{
    Task CopyAsync(string storedPath, string localPath, long limit, CancellationToken ct);
    Task<string> SaveFrameAsync(string localPath, Guid mediaId, Guid runId, int frame, CancellationToken ct);
}

public sealed class DirectAiMediaStore(IServiceProvider services, IOptions<MinioOptions> options) : IDirectAiMediaStore
{
    private readonly MinioOptions _options = options.Value;
    private IAmazonS3 Storage => (IAmazonS3?)services.GetService(typeof(IAmazonS3))
        ?? throw new Application.Interfaces.InferenceException("AI_MEDIA_STORAGE_NOT_CONFIGURED");

    public async Task CopyAsync(string storedPath, string localPath, long limit, CancellationToken ct)
    {
        var path = StorageKeys.ToKey(storedPath);
        var prefix = _options.Bucket.TrimEnd('/') + "/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal) || path.Contains("://", StringComparison.Ordinal))
            throw new Application.Interfaces.InferenceException("AI_MEDIA_INVALID_PATH");

        using var result = await Storage.GetObjectAsync(_options.Bucket, path[prefix.Length..], ct);
        if (result.ContentLength <= 0 || result.ContentLength > limit)
            throw new Application.Interfaces.InferenceException("AI_MEDIA_SIZE_LIMIT");
        await using var dest = File.Create(localPath);
        var buffer = new byte[64 * 1024];
        int count;
        while ((count = await result.ResponseStream.ReadAsync(buffer, ct)) > 0)
        {
            if (dest.Length + count > limit)
                throw new Application.Interfaces.InferenceException("AI_MEDIA_SIZE_LIMIT");
            await dest.WriteAsync(buffer.AsMemory(0, count), ct);
        }
    }

    public async Task<string> SaveFrameAsync(string localPath, Guid mediaId, Guid runId, int frame, CancellationToken ct)
    {
        var key = $"frames/{mediaId:D}/{runId:D}/{frame}.jpg";
        await using var source = File.OpenRead(localPath);
        await Storage.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _options.Bucket,
            Key = key,
            InputStream = source,
            ContentType = "image/jpeg"
        }, ct);
        return $"{_options.Bucket}/{key}";
    }
}
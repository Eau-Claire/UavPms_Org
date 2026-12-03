using System.ComponentModel;
using System.Diagnostics;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.Shared.Contracts.Media;
using UavPms.Shared.Contracts.Settings;

namespace UavPms.AIInspectionService.Infrastructure.Services;

public sealed class MinioFrameGpsReader : IFrameGpsReader
{
    private const int MaxFrameBytes = 12 * 1024 * 1024;
    private static readonly TimeSpan OcrTimeout = TimeSpan.FromSeconds(8);
    private readonly IAmazonS3 _s3;
    private readonly MinioOptions _options;
    private readonly ILogger<MinioFrameGpsReader> _logger;

    public MinioFrameGpsReader(IAmazonS3 s3, IOptions<MinioOptions> options, ILogger<MinioFrameGpsReader> logger)
    {
        _s3 = s3;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<FrameGps?> ReadAsync(string imageUrl, CancellationToken cancellationToken)
    {
        var storageKey = StorageKeys.ToKey(imageUrl);
        var bucketPrefix = _options.Bucket.TrimEnd('/') + "/";
        if (!storageKey.StartsWith(bucketPrefix, StringComparison.Ordinal) || storageKey.Contains("://", StringComparison.Ordinal))
            return null;

        var objectKey = storageKey[bucketPrefix.Length..];
        if (!objectKey.StartsWith("frames/", StringComparison.Ordinal) ||
            !objectKey.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            using var response = await _s3.GetObjectAsync(_options.Bucket, objectKey, cancellationToken);
            if (response.ContentLength <= 0 || response.ContentLength > MaxFrameBytes)
                return null;

            await using var frame = new MemoryStream((int)response.ContentLength);
            var buffer = new byte[64 * 1024];
            int read;
            while ((read = await response.ResponseStream.ReadAsync(buffer, cancellationToken)) > 0)
            {
                if (frame.Length + read > MaxFrameBytes)
                    return null;
                await frame.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            using var process = new Process
            {
                StartInfo = new ProcessStartInfo("tesseract")
                {
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            foreach (var argument in new[] { "stdin", "stdout", "-l", "eng", "--psm", "11" })
                process.StartInfo.ArgumentList.Add(argument);

            process.Start();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(OcrTimeout);
            try
            {
                var textTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var errorTask = process.StandardError.ReadToEndAsync(timeout.Token);
                await process.StandardInput.BaseStream.WriteAsync(frame.GetBuffer().AsMemory(0, (int)frame.Length), timeout.Token);
                process.StandardInput.Close();
                await process.WaitForExitAsync(timeout.Token);
                var text = await textTask;
                await errorTask;
                if (process.ExitCode != 0 || !OverlayGpsText.TryParse(text, out var latitude, out var longitude))
                    return null;
                return new FrameGps(latitude, longitude);
            }
            finally
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("FRAME_GPS_OCR_TIMEOUT");
            return null;
        }
        catch (Exception ex) when (ex is AmazonS3Exception or IOException or Win32Exception or InvalidOperationException)
        {
            _logger.LogWarning("FRAME_GPS_OCR_UNAVAILABLE");
            return null;
        }
    }
}

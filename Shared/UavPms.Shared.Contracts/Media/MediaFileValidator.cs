using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace UavPms.Shared.Contracts.Media;

/// <summary>
/// Kiểm tra chữ ký tệp media (magic bytes) và làm sạch tên file dùng chung giữa các service.
/// </summary>
public static class MediaFileValidator
{
    public static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".tiff", ".tif" };
    public static readonly string[] VideoExtensions = { ".mp4", ".avi", ".mov", ".webm" };
    public static readonly string[] AllAllowedExtensions = ImageExtensions.Concat(VideoExtensions).ToArray();

    public static bool IsAllowedExtension(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        var ext = Path.GetExtension(Path.GetFileName(fileName)).ToLowerInvariant();
        return !string.IsNullOrEmpty(ext) && AllAllowedExtensions.Contains(ext);
    }

    public static bool IsVideoExtension(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        var ext = Path.GetExtension(Path.GetFileName(fileName)).ToLowerInvariant();
        return !string.IsNullOrEmpty(ext) && VideoExtensions.Contains(ext);
    }

    public static string SanitizeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return "unnamed_file";
        var safeName = Path.GetFileName(fileName);
        return Regex.Replace(safeName, @"[^\w\-.]", "_");
    }

    public static bool IsValidSignature(Stream? stream, string? contentType, string? fileName = null)
    {
        if (stream == null || !stream.CanRead || !stream.CanSeek || stream.Length < 8)
            return false;

        var originalPosition = stream.Position;
        try
        {
            stream.Position = 0;
            Span<byte> header = stackalloc byte[12];
            if (stream.Read(header) < 8) return false;

            var normalizedType = ResolveMimeType(contentType, fileName);
            return normalizedType switch
            {
                "image/jpeg" => IsJpeg(stream, header),
                "image/png" => IsPng(stream, header),
                "image/webp" => IsWebP(stream, header),
                "image/tiff" => IsTiff(stream, header),
                "video/mp4" or "video/quicktime" => IsMp4OrMov(stream, header),
                "video/webm" => header[..4].SequenceEqual(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }),
                "video/x-msvideo" or "video/avi" => header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("AVI "u8),
                _ => false
            };
        }
        catch
        {
            return false;
        }
        finally
        {
            stream.Position = originalPosition;
        }
    }

    private static string ResolveMimeType(string? contentType, string? fileName)
    {
        var type = contentType?.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(type) && type != "application/octet-stream")
            return type;

        return Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".tif" or ".tiff" => "image/tiff",
            ".mp4" => "video/mp4",
            ".mov" => "video/quicktime",
            ".webm" => "video/webm",
            ".avi" => "video/x-msvideo",
            _ => string.Empty
        };
    }

    private static bool IsJpeg(Stream stream, ReadOnlySpan<byte> header)
    {
        if (header[0] != 0xFF || header[1] != 0xD8) return false;
        stream.Position = stream.Length - 2;
        return stream.ReadByte() == 0xFF && stream.ReadByte() == 0xD9;
    }

    private static bool IsPng(Stream stream, ReadOnlySpan<byte> header)
    {
        if (!header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) || stream.Length < 20) return false;
        stream.Position = stream.Length - 8;
        Span<byte> tail = stackalloc byte[8];
        return stream.Read(tail) == 8 && tail.SequenceEqual(new byte[] { 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 });
    }

    private static bool IsWebP(Stream stream, ReadOnlySpan<byte> header)
    {
        if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..12].SequenceEqual("WEBP"u8)) return false;
        var declaredLength = BitConverter.ToUInt32(header[4..8]);
        return declaredLength + 8 <= stream.Length;
    }

    private static bool IsTiff(Stream stream, ReadOnlySpan<byte> header)
    {
        var littleEndian = header[..4].SequenceEqual(new byte[] { 0x49, 0x49, 0x2A, 0x00 });
        var bigEndian = header[..4].SequenceEqual(new byte[] { 0x4D, 0x4D, 0x00, 0x2A });
        if (!littleEndian && !bigEndian) return false;
        var offset = littleEndian
            ? BitConverter.ToUInt32(header[4..8])
            : (uint)(header[4] << 24 | header[5] << 16 | header[6] << 8 | header[7]);
        return offset >= 8 && offset < stream.Length;
    }

    private static bool IsMp4OrMov(Stream stream, ReadOnlySpan<byte> header)
    {
        if (!header[4..8].SequenceEqual("ftyp"u8)) return false;
        var boxSize = (uint)(header[0] << 24 | header[1] << 16 | header[2] << 8 | header[3]);
        return boxSize >= 8 && boxSize <= stream.Length;
    }
}

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ProcessCallbackResults;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Domain.Entities;

namespace UavPms.AIInspectionService.Infrastructure.Services;

public interface IDirectAiAnalysis
{
    Task<ProcessAiAnalysisResultCommand> AnalyzeAsync(AIAnalysisRun run, CancellationToken ct);
}

public sealed class DirectAiAnalysis(IDirectAiMediaStore storage, IDefectDetector detector) : IDirectAiAnalysis
{
    private const int MaxImage = 50 * 1024 * 1024;
    private const int MaxVideo = 200 * 1024 * 1024;
    private const int MaxFrames = 120;
    private static readonly Guid UrlNamespace = new("6ba7b811-9dad-11d1-80b4-00c04fd430c8");
    private static readonly HashSet<string> Defects = new(StringComparer.Ordinal)
    {
        "insulator_broken", "insulator_flashover", "bird_nest", "foreign_object", "broken_strand"
    };

    public async Task<ProcessAiAnalysisResultCommand> AnalyzeAsync(AIAnalysisRun run, CancellationToken ct)
    {
        var media = run.Media ?? throw new InferenceException("AI_MEDIA_NOT_FOUND");
        var video = string.Equals(media.MediaType, "Video", StringComparison.OrdinalIgnoreCase);
        var sw = Stopwatch.StartNew();
        var dir = Directory.CreateTempSubdirectory("uav-ai-");
        try
        {
            var input = Path.Combine(dir.FullName, "source");
            await storage.CopyAsync(media.FileUrl, input, video ? MaxVideo : MaxImage, ct);
            var meta = await ProbeAsync(input, video, ct);
            var samples = video ? await ProbeSamplesAsync(input, ct) : [new FrameSample(0, 0)];
            var frames = await ExtractAsync(input, dir.FullName, meta, video, samples, ct);
            var result = await DetectFramesAsync(run, frames, samples, video, ct);
            result.Status = "Completed";
            result.ModelVersion = "deployment-v2-postprocess";
            result.ProcessingTimeMs = (int)sw.ElapsedMilliseconds;
            result.CompletedAt = DateTime.UtcNow;
            result.VideoMetadata = video ? meta : null;
            return result;
        }
        finally
        {
            try { dir.Delete(recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<VideoMetadataDto> ProbeAsync(string input, bool video, CancellationToken ct)
    {
        var format = video ? "mov,matroska,avi" : "jpeg_pipe,png_pipe,webp_pipe,tiff_pipe,image2";
        var json = await ExecuteAsync("ffprobe", [
            "-v", "error", "-protocol_whitelist", "file", "-format_whitelist", format,
            "-select_streams", "v:0", "-show_entries", "stream=width,height,avg_frame_rate:format=duration",
            "-of", "json", input], ct);
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("streams", out var streams) || streams.GetArrayLength() == 0)
            throw new InferenceException("AI_MEDIA_INVALID");
        var stream = streams[0];
        var width = stream.GetProperty("width").GetInt32();
        var height = stream.GetProperty("height").GetInt32();
        if (width <= 0 || height <= 0 || (long)width * height > 60_000_000)
            throw new InferenceException("AI_MEDIA_RESOLUTION_LIMIT");
        var meta = new VideoMetadataDto { Width = width, Height = height };
        if (!video)
            return meta;

        var rate = stream.GetProperty("avg_frame_rate").GetString()?.Split('/');
        if (rate is not { Length: 2 } ||
            !double.TryParse(rate[0], CultureInfo.InvariantCulture, out var n) ||
            !double.TryParse(rate[1], CultureInfo.InvariantCulture, out var d) || d <= 0)
            throw new InferenceException("AI_MEDIA_INVALID_FPS");
        var fps = n / d;
        if (!double.IsFinite(fps) || fps <= 0 || fps > 1000)
            throw new InferenceException("AI_MEDIA_INVALID_FPS");
        meta.Fps = fps;
        if (!document.RootElement.TryGetProperty("format", out var info) ||
            !info.TryGetProperty("duration", out var durationText) ||
            !double.TryParse(durationText.GetString(), CultureInfo.InvariantCulture, out var duration) ||
            !double.IsFinite(duration) || duration <= 0 || duration > 120)
            throw new InferenceException("AI_VIDEO_DURATION_LIMIT");
        meta.Duration = duration;
        return meta;
    }

    public readonly record struct FrameSample(int Index, double Seconds);

    private static async Task<FrameSample[]> ProbeSamplesAsync(string input, CancellationToken ct)
    {
        var json = await ExecuteAsync("ffprobe", [
            "-v", "error", "-protocol_whitelist", "file", "-format_whitelist", "mov,matroska,avi",
            "-select_streams", "v:0", "-show_frames", "-show_entries", "frame=best_effort_timestamp_time",
            "-of", "json", input], ct);
        using var document = JsonDocument.Parse(json);
        var timestamps = document.RootElement.GetProperty("frames").EnumerateArray()
            .Select(frame => frame.TryGetProperty("best_effort_timestamp_time", out var timestamp) &&
                double.TryParse(timestamp.GetString(), CultureInfo.InvariantCulture, out var seconds) ? seconds : double.NaN)
            .ToArray();
        return SampleFrames(timestamps);
    }

    public static FrameSample[] SampleFrames(IReadOnlyList<double> timestamps)
    {
        if (timestamps.Count == 0 || !double.IsFinite(timestamps[0]))
            throw new InferenceException("AI_MEDIA_INVALID_TIMESTAMPS");
        var samples = new List<FrameSample>();
        var previous = 0d;
        var next = 0d;
        for (var i = 0; i < timestamps.Count; i++)
        {
            var time = timestamps[i] - timestamps[0];
            if (!double.IsFinite(time) || time < previous || time > 120)
                throw new InferenceException("AI_MEDIA_INVALID_TIMESTAMPS");
            previous = time;
            if (time < next)
                continue;
            samples.Add(new FrameSample(i, time));
            next = Math.Floor(time) + 1;
        }
        if (samples.Count > MaxFrames)
            throw new InferenceException("AI_VIDEO_FRAME_LIMIT");
        return samples.ToArray();
    }

    private static async Task<string[]> ExtractAsync(
        string input, string directory, VideoMetadataDto meta, bool video, FrameSample[] samples, CancellationToken ct)
    {
        var format = video ? "mov,matroska,avi" : "jpeg_pipe,png_pipe,webp_pipe,tiff_pipe,image2";
        var width = meta.Width!.Value;
        var height = meta.Height!.Value;
        var pixels = (long)width * height;
        if (!video && pixels <= 20_000_000 && await IsJpegOrPngAsync(input, ct))
            return [input];
        var scale = Math.Min(1, Math.Sqrt(20_000_000d / pixels));
        var resize = $"scale={Math.Max(2, (int)(width * scale) / 2 * 2)}:{Math.Max(2, (int)(height * scale) / 2 * 2)}";
        var selection = string.Join("+", samples.Select(sample => $"eq(n\\,{sample.Index})"));
        var filter = video ? $"select={selection},{resize}" : resize;
        await ExecuteAsync("ffmpeg", [
            "-nostdin", "-v", "error", "-protocol_whitelist", "file", "-format_whitelist", format,
            "-noautorotate", "-i", input, "-map", "0:v:0", "-vf", filter, "-fps_mode", "passthrough",
            "-frames:v", video ? "121" : "1", "-threads", "1", "-q:v", "2",
            Path.Combine(directory, "frame-%04d.jpg")], ct);
        var frames = Directory.GetFiles(directory, "frame-*.jpg").OrderBy(path => path, StringComparer.Ordinal).ToArray();
        if (frames.Length != samples.Length)
            throw new InferenceException("AI_VIDEO_FRAME_LIMIT");
        return frames;
    }

    private static async Task<bool> IsJpegOrPngAsync(string path, CancellationToken ct)
    {
        await using var input = File.OpenRead(path);
        var header = new byte[8];
        if (await input.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken: ct) != header.Length)
            return false;
        return header.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff }) ||
            header.AsSpan().SequenceEqual(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a });
    }

    private async Task<ProcessAiAnalysisResultCommand> DetectFramesAsync(
        AIAnalysisRun run, string[] frames, FrameSample[] samples, bool video, CancellationToken ct)
    {
        var command = new ProcessAiAnalysisResultCommand { RequestId = run.Id, MediaId = run.MediaId, MissionId = run.Media?.MissionId };
        var merged = new List<Track>();
        var retries = new RetryBudget();
        for (var sample = 0; sample < frames.Length; sample++)
        {
            if (new FileInfo(frames[sample]).Length > MaxImage)
                throw new InferenceException("AI_MEDIA_SIZE_LIMIT");
            var output = await DetectAsync(await File.ReadAllBytesAsync(frames[sample], ct), retries, ct);
            command.ModelName = output.Model;
            var frame = samples[sample];
            for (var index = 0; index < output.Detections.Length; index++)
            {
                var mapped = Map(run, output, output.Detections[index], frame.Index, index, video ? frame.Seconds : null);
                if (mapped != null)
                    Merge(merged, sample, mapped, video);
            }
        }

        command.Detections = merged.Select(track => track.Best).ToList();
        if (!video)
            return command;

        var storedFrames = new Dictionary<int, string>();
        var paths = samples.Select((sample, i) => (sample.Index, Path: frames[i])).ToDictionary(pair => pair.Index, pair => pair.Path);
        foreach (var detection in command.Detections)
        {
            var frame = detection.FrameIndex!.Value;
            if (!storedFrames.TryGetValue(frame, out var frameUrl))
            {
                frameUrl = await storage.SaveFrameAsync(paths[frame], run.MediaId, run.Id, frame, ct);
                storedFrames.Add(frame, frameUrl);
            }
            detection.ImageUrl = frameUrl;
        }
        return command;
    }

    private sealed class RetryBudget { public int Used { get; set; } }

    private async Task<DetectorOutput> DetectAsync(byte[] image, RetryBudget retries, CancellationToken ct)
    {
        while (true)
        {
            try { return await detector.DetectAsync(image, ct); }
            catch (InferenceException ex) when (ex.Transient && retries.Used < 2)
            {
                await Task.Delay(TimeSpan.FromSeconds(1 << ++retries.Used), ct);
            }
        }
    }

    private static DetectionDto? Map(AIAnalysisRun run, DetectorOutput output, DetectorBox row, int frame, int index, double? timestamp)
    {
        if (row == null || row.ClassName == null || !Defects.Contains(row.ClassName) || !double.IsFinite(row.Confidence) ||
            row.Confidence < 0 || row.Confidence > 1 || row.Box is not { Length: 4 } || row.Box.Any(x => !double.IsFinite(x)))
            return null;
        var x1 = Math.Clamp(row.Box[0] / output.Width, 0, 1);
        var y1 = Math.Clamp(row.Box[1] / output.Height, 0, 1);
        var x2 = Math.Clamp(row.Box[2] / output.Width, 0, 1);
        var y2 = Math.Clamp(row.Box[3] / output.Height, 0, 1);
        if (x2 <= x1 || y2 <= y1)
            return null;
        return new DetectionDto
        {
            Id = StableId(run.Id, frame, index).ToString(),
            CategoryCode = row.ClassName,
            ClassName = row.ClassName,
            Confidence = row.Confidence,
            FrameIndex = timestamp.HasValue ? frame : null,
            Timestamp = timestamp,
            TimestampMs = timestamp.HasValue ? (int)Math.Round(timestamp.Value * 1000) : null,
            TowerId = run.Media?.TowerId?.ToString(),
            BoundingBox = new BoundingBoxDto { X = x1, Y = y1, Width = x2 - x1, Height = y2 - y1 }
        };
    }

    public static Guid StableId(Guid runId, int frame, int index)
    {
        var bytes = UrlNamespace.ToByteArray(bigEndian: true).Concat(
            Encoding.UTF8.GetBytes(FormattableString.Invariant($"{runId:D}:{frame}:{index}"))).ToArray();
        var hash = SHA1.HashData(bytes); // RFC UUIDv5, not a security use.
        hash[6] = (byte)((hash[6] & 0x0f) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }

    private sealed class Track(int sample, DetectionDto detection)
    {
        public int Sample { get; set; } = sample;
        public DetectionDto Last { get; set; } = detection;
        public DetectionDto Best { get; set; } = detection;
    }

    private static void Merge(List<Track> tracks, int sample, DetectionDto item, bool video)
    {
        var match = video
            ? tracks.Where(track => sample > track.Sample && sample - track.Sample <= 2 && track.Last.ClassName == item.ClassName)
                .Select(track => (Track: track, Iou: IoU(track.Last.BoundingBox, item.BoundingBox)))
                .Where(pair => pair.Iou >= 0.3).OrderByDescending(pair => pair.Iou).FirstOrDefault().Track
            : null;
        if (match == null)
        {
            tracks.Add(new Track(sample, item));
            return;
        }
        match.Sample = sample;
        match.Last = item;
        if (item.Confidence > match.Best.Confidence)
            match.Best = item;
    }

    private static double IoU(BoundingBoxDto a, BoundingBoxDto b)
    {
        var width = Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X));
        var height = Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
        var intersection = width * height;
        return intersection / (a.Width * a.Height + b.Width * b.Height - intersection);
    }

    private static async Task<string> ExecuteAsync(string executable, string[] args, CancellationToken ct)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            }
        };
        foreach (var arg in args)
            process.StartInfo.ArgumentList.Add(arg);
        process.Start();
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(ct);
            var error = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            await error; // Never log stream metadata or raw paths printed by external tools.
            if (process.ExitCode != 0)
                throw new InferenceException("AI_MEDIA_INVALID");
            return await output;
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
    }
}
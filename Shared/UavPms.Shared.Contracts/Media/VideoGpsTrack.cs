using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace UavPms.Shared.Contracts.Media;

/// <summary>Một điểm của lộ trình GPS video: giây thứ <see cref="Seconds"/> tính từ đầu video.</summary>
public sealed record GpsTrackPoint(double Seconds, double Latitude, double Longitude);

/// <summary>
/// Lộ trình GPS của video drone, đọc từ luồng phụ đề trong MP4 (DJI ghi vị trí từng frame vào phụ đề tx3g).
/// Ops đọc lúc upload và lưu JSON vào InspectionMedia.GpsTrackJson; AI service tra theo FrameTimeSeconds của lỗi.
/// </summary>
public static class VideoGpsTrack
{
    /// <summary>Frame cách điểm GPS gần nhất quá 1.5 s thì coi như không có GPS (lộ trình giữ 1 điểm / giây).</summary>
    public const double MaxGapSeconds = 1.5;

    // Chặn file hỏng khai báo số mẫu khổng lồ: 3 giờ quay ở 60 fps.
    private const int MaxSamples = 650_000;
    private const int MaxCueBytes = 4096;
    private const int MaxBoxDepth = 8;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<GpsTrackPoint> Extract(Stream? video)
    {
        if (video is not { CanRead: true, CanSeek: true } || video.Length < 16)
            return Array.Empty<GpsTrackPoint>();

        var initialPosition = video.Position;
        try
        {
            var tracks = new List<TrackBoxes>();
            WalkBoxes(video, 0, video.Length, tracks, null, 0);
            var points = new List<GpsTrackPoint>();
            foreach (var track in tracks.Where(t => t.IsSubtitle))
                AddPoints(video, track, points);
            return points;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or OverflowException or EndOfStreamException)
        {
            return Array.Empty<GpsTrackPoint>();
        }
        finally
        {
            video.Position = initialPosition;
        }
    }

    public static string? Serialize(IReadOnlyList<GpsTrackPoint> points) =>
        points.Count == 0 ? null : JsonSerializer.Serialize(points, Json);

    public static bool TryLocate(string? trackJson, double seconds, out double latitude, out double longitude)
    {
        latitude = 0;
        longitude = 0;
        if (string.IsNullOrWhiteSpace(trackJson))
            return false;

        List<GpsTrackPoint>? points;
        try
        {
            points = JsonSerializer.Deserialize<List<GpsTrackPoint>>(trackJson, Json);
        }
        catch (JsonException)
        {
            return false;
        }

        var closest = points?.MinBy(p => Math.Abs(p.Seconds - seconds));
        if (closest == null || Math.Abs(closest.Seconds - seconds) > MaxGapSeconds)
            return false;

        latitude = closest.Latitude;
        longitude = closest.Longitude;
        return true;
    }

    /// <summary>Đọc từng mẫu phụ đề, giữ điểm GPS đầu tiên của mỗi giây (DJI ghi mỗi frame, 30 điểm / giây là thừa).</summary>
    private static void AddPoints(Stream video, TrackBoxes track, List<GpsTrackPoint> points)
    {
        var lastSecond = -1L;
        foreach (var (offset, size, start) in track.Samples())
        {
            var second = (long)Math.Floor(start);
            if (second == lastSecond || size < 2 || size > MaxCueBytes || offset + size > video.Length)
                continue;

            video.Position = offset;
            var buffer = new byte[size];
            video.ReadExactly(buffer);
            // Mẫu tx3g: 2 byte độ dài chữ (big-endian) rồi tới chữ UTF-8.
            var textLength = Math.Min(BinaryPrimitives.ReadUInt16BigEndian(buffer), size - 2);
            var cue = Encoding.UTF8.GetString(buffer, 2, textLength);
            if (!SubtitleGpsParser.TryParse(cue, out var latitude, out var longitude))
                continue;

            points.Add(new GpsTrackPoint(Math.Round(start, 3), latitude, longitude));
            lastSecond = second;
        }
    }

    private static void WalkBoxes(Stream stream, long start, long end, List<TrackBoxes> tracks, TrackBoxes? current, int depth)
    {
        var position = start;
        Span<byte> header = stackalloc byte[16];
        while (depth <= MaxBoxDepth && position + 8 <= end)
        {
            stream.Position = position;
            stream.ReadExactly(header[..8]);
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var type = Encoding.ASCII.GetString(header.Slice(4, 4));
            var headerLength = 8;
            if (size == 1)
            {
                stream.ReadExactly(header.Slice(8, 8));
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(header.Slice(8, 8));
                headerLength = 16;
            }
            else if (size == 0)
            {
                size = end - position;
            }
            if (size < headerLength || position + size > end)
                return;

            var bodyStart = position + headerLength;
            var bodyEnd = position + size;
            switch (type)
            {
                case "moov" or "mdia" or "minf" or "stbl":
                    WalkBoxes(stream, bodyStart, bodyEnd, tracks, current, depth + 1);
                    break;
                case "trak":
                    var track = new TrackBoxes();
                    tracks.Add(track);
                    WalkBoxes(stream, bodyStart, bodyEnd, tracks, track, depth + 1);
                    break;
                default:
                    current?.Read(stream, type, bodyStart, bodyEnd - bodyStart);
                    break;
            }
            position = bodyEnd;
        }
    }

    /// <summary>Các bảng mẫu của một track MP4 cần để tìm vị trí và thời điểm từng mẫu phụ đề.</summary>
    private sealed class TrackBoxes
    {
        private string? _handler;
        private string? _sampleEntry;
        private uint _timescale;
        private (uint Count, uint Delta)[] _timeToSample = [];
        private (uint FirstChunk, uint SamplesPerChunk)[] _sampleToChunk = [];
        private uint[] _sizes = [];
        private long[] _chunkOffsets = [];

        // sbtl: phụ đề MP4 (tx3g); text: phụ đề kiểu QuickTime, mẫu cùng định dạng 2 byte độ dài + chữ.
        public bool IsSubtitle => _handler is "sbtl" or "text" && _sampleEntry is "tx3g" or "text" && _timescale > 0;

        public void Read(Stream stream, string type, long bodyStart, long bodyLength)
        {
            if (type is not ("hdlr" or "stsd" or "mdhd" or "stts" or "stsc" or "stsz" or "stco" or "co64") || bodyLength > 64L * 1024 * 1024)
                return;

            stream.Position = bodyStart;
            var body = new byte[bodyLength];
            stream.ReadExactly(body);
            var data = body.AsSpan();
            switch (type)
            {
                case "hdlr" when data.Length >= 12:
                    _handler = Encoding.ASCII.GetString(data.Slice(8, 4));
                    break;
                case "stsd" when data.Length >= 16:
                    _sampleEntry = Encoding.ASCII.GetString(data.Slice(12, 4));
                    break;
                case "mdhd" when data.Length >= 24:
                    _timescale = BinaryPrimitives.ReadUInt32BigEndian(data[0] == 1 ? data.Slice(20, 4) : data.Slice(12, 4));
                    break;
                case "stts":
                    _timeToSample = Entries(data, 8, e => (BinaryPrimitives.ReadUInt32BigEndian(e), BinaryPrimitives.ReadUInt32BigEndian(e[4..])));
                    break;
                case "stsc":
                    _sampleToChunk = Entries(data, 12, e => (BinaryPrimitives.ReadUInt32BigEndian(e), BinaryPrimitives.ReadUInt32BigEndian(e[4..])));
                    break;
                case "stsz" when data.Length >= 12:
                    var fixedSize = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
                    var count = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(data[8..]), MaxSamples);
                    _sizes = fixedSize != 0
                        ? Enumerable.Repeat(fixedSize, count).ToArray()
                        : Entries(data[4..], 4, e => BinaryPrimitives.ReadUInt32BigEndian(e));
                    break;
                case "stco":
                    _chunkOffsets = Entries(data, 4, e => (long)BinaryPrimitives.ReadUInt32BigEndian(e));
                    break;
                case "co64":
                    _chunkOffsets = Entries(data, 8, e => (long)BinaryPrimitives.ReadUInt64BigEndian(e));
                    break;
            }
        }

        /// <summary>Vị trí (byte), kích thước và giây bắt đầu của từng mẫu, theo thứ tự trong track.</summary>
        public IEnumerable<(long Offset, int Size, double Start)> Samples()
        {
            var startTicks = StartTicks();
            var sample = 0;
            for (var entry = 0; entry < _sampleToChunk.Length; entry++)
            {
                var firstChunk = (int)_sampleToChunk[entry].FirstChunk - 1;
                var nextFirstChunk = entry + 1 < _sampleToChunk.Length ? (int)_sampleToChunk[entry + 1].FirstChunk - 1 : _chunkOffsets.Length;
                for (var chunk = firstChunk; chunk < nextFirstChunk && chunk < _chunkOffsets.Length; chunk++)
                {
                    var offset = _chunkOffsets[chunk];
                    for (var i = 0; i < _sampleToChunk[entry].SamplesPerChunk && sample < _sizes.Length && sample < startTicks.Count; i++, sample++)
                    {
                        yield return (offset, (int)_sizes[sample], startTicks[sample] / (double)_timescale);
                        offset += _sizes[sample];
                    }
                }
            }
        }

        private List<ulong> StartTicks()
        {
            var starts = new List<ulong>();
            ulong ticks = 0;
            foreach (var (count, delta) in _timeToSample)
            {
                for (var i = 0u; i < count && starts.Count < MaxSamples; i++)
                {
                    starts.Add(ticks);
                    ticks += delta;
                }
            }
            return starts;
        }

        /// <summary>Bảng của box "full" (4 byte version/flags + 4 byte số dòng) có các dòng dài <paramref name="entrySize"/> byte.</summary>
        private delegate T EntryReader<out T>(ReadOnlySpan<byte> entry);

        private static T[] Entries<T>(ReadOnlySpan<byte> body, int entrySize, EntryReader<T> read)
        {
            if (body.Length < 8)
                return [];
            var count = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(body[4..]), (uint)((body.Length - 8) / entrySize));
            var entries = new T[Math.Min(count, MaxSamples)];
            for (var i = 0; i < entries.Length; i++)
                entries[i] = read(body.Slice(8 + i * entrySize, entrySize));
            return entries;
        }
    }
}

/// <summary>
/// Tách vĩ độ / kinh độ từ một dòng phụ đề drone DJI. Các kiểu đã gặp:
/// "[latitude: 21.030120] [longitude: 105.850340]" (dòng mới), "[latitude : 21.03] [longtitude : 105.85]" (Mavic Air, sai
/// chính tả gốc), "GPS(105.850340,21.030120,19)" (Phantom 4, kinh độ đứng trước). Bỏ qua (0, 0) vì drone chưa bắt GPS.
/// </summary>
public static partial class SubtitleGpsParser
{
    private const double NoFixTolerance = 0.0001;

    public static bool TryParse(string? cue, out double latitude, out double longitude)
    {
        latitude = 0;
        longitude = 0;
        if (string.IsNullOrWhiteSpace(cue))
            return false;

        var lat = LatitudePattern().Match(cue);
        var lng = LongitudePattern().Match(cue);
        if (lat.Success && lng.Success)
        {
            latitude = Number(lat.Groups["value"].Value);
            longitude = Number(lng.Groups["value"].Value);
            return IsUsable(latitude, longitude);
        }

        var gps = GpsTuplePattern().Match(cue);
        if (!gps.Success)
            return false;
        longitude = Number(gps.Groups["lng"].Value);
        latitude = Number(gps.Groups["lat"].Value);
        return IsUsable(latitude, longitude);
    }

    private static double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);

    private static bool IsUsable(double latitude, double longitude)
    {
        if (latitude is < -90 or > 90 || longitude is < -180 or > 180)
            return false;
        return Math.Abs(latitude) > NoFixTolerance || Math.Abs(longitude) > NoFixTolerance;
    }

    [GeneratedRegex(@"\[\s*latitude\s*:\s*(?<value>-?\d+(?:\.\d+)?)\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex LatitudePattern();

    [GeneratedRegex(@"\[\s*longt?itude\s*:\s*(?<value>-?\d+(?:\.\d+)?)\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex LongitudePattern();

    [GeneratedRegex(@"\bGPS\s*\(\s*(?<lng>-?\d+(?:\.\d+)?)\s*,\s*(?<lat>-?\d+(?:\.\d+)?)")]
    private static partial Regex GpsTuplePattern();
}

using System.Net.Http.Json;
using System.Text.Json;
using NetTopologySuite.Geometries;

namespace UavPms.OperationsService.Infrastructure.Services;

public sealed class AssessmentWeatherForecast(HttpClient http)
{
    public const string FindingsKey = "weather";
    private const string Source = "Open-Meteo";
    private const double MaxWindMetersPerSecond = 12;
    private const string Unavailable = "WEATHER_UNAVAILABLE";
    private const string WindExceeded = "WEATHER_WIND_LIMIT_EXCEEDED";

    public async Task<Snapshot> EvaluateAsync(
        Guid regionId, Point? point, Guid? towerId, DateTime start, DateTime end, CancellationToken ct)
    {
        var snapshot = new Snapshot(Source, regionId, towerId, null, null,
            start, end, null, null, MaxWindMetersPerSecond, Unavailable);
        if (end <= start || point is null || point.IsEmpty || !double.IsFinite(point.X) || !double.IsFinite(point.Y) ||
            Math.Abs(point.X) > 180 || Math.Abs(point.Y) > 90)
            return snapshot;
        snapshot = snapshot with { latitude = point.Y, longitude = point.X };

        // Mỗi mẫu giờ đại diện cho khoảng từ đầu giờ đến đầu giờ kế tiếp.
        var firstHour = start.AddTicks(-(start.Ticks % TimeSpan.TicksPerHour));
        var lastDay = end.AddTicks(-1).Date;
        var url = FormattableString.Invariant(
            $"https://api.open-meteo.com/v1/forecast?latitude={point.Y}&longitude={point.X}&hourly=wind_speed_10m&wind_speed_unit=ms&timezone=GMT&timeformat=unixtime&start_date={firstHour:yyyy-MM-dd}&end_date={lastDay:yyyy-MM-dd}");

        try
        {
            var payload = await http.GetFromJsonAsync<Forecast>(url, ct);
            var hourly = payload?.hourly;
            if (payload?.hourly_units?.wind_speed_10m != "m/s" || hourly?.time is null ||
                hourly.wind_speed_10m is null || hourly.time.Length != hourly.wind_speed_10m.Length)
                return snapshot;

            return EvaluateHours(snapshot, firstHour, hourly.time, hourly.wind_speed_10m);
        }
        catch (HttpRequestException) { return snapshot; }
        catch (JsonException) { return snapshot; }
        catch (NotSupportedException) { return snapshot; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return snapshot; }
    }

    private static Snapshot EvaluateHours(Snapshot snapshot, DateTime firstHour, long[] times, double?[] winds)
    {
        var expected = new DateTimeOffset(firstHour, TimeSpan.Zero).ToUnixTimeSeconds();
        var end = new DateTimeOffset(snapshot.windowEndUtc, TimeSpan.Zero);
        double? peak = null;
        long peakTime = expected;
        for (var i = 0; i < times.Length && DateTimeOffset.FromUnixTimeSeconds(expected) < end; i++)
        {
            if (times[i] < expected)
                continue;
            var wind = winds[i];
            if (times[i] != expected || wind is null || !double.IsFinite(wind.Value) || wind < 0)
                return snapshot;
            if (peak is null || wind > peak)
            {
                peak = wind;
                peakTime = expected;
            }
            expected += (long)TimeSpan.FromHours(1).TotalSeconds;
        }
        if (peak is null || DateTimeOffset.FromUnixTimeSeconds(expected) < end)
            return snapshot;

        return snapshot with
        {
            peakWindMetersPerSecond = peak,
            forecastTimeUtc = DateTimeOffset.FromUnixTimeSeconds(peakTime),
            reason = peak > MaxWindMetersPerSecond ? WindExceeded : null
        };
    }

    public sealed record Snapshot(string source, Guid regionId, Guid? towerId,
        double? latitude, double? longitude, DateTime windowStartUtc, DateTime windowEndUtc,
        DateTimeOffset? forecastTimeUtc, double? peakWindMetersPerSecond, double limitMetersPerSecond, string? reason);

    private sealed record Forecast(Hourly? hourly, HourlyUnits? hourly_units);
    private sealed record Hourly(long[]? time, double?[]? wind_speed_10m);
    private sealed record HourlyUnits(string? wind_speed_10m);
}

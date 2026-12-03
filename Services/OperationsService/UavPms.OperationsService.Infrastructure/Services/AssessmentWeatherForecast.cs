using System.Net.Http.Json;
using System.Text.Json;
using NetTopologySuite.Geometries;

namespace UavPms.OperationsService.Infrastructure.Services;

public sealed class AssessmentWeatherForecast(HttpClient http)
{
    public const string FindingsKey = "weather";
    private const string Source = "Open-Meteo";
    /// <summary>Dùng khi chưa cấu hình Assessment:MaxWindMetersPerSecond.</summary>
    public const double DefaultMaxWindMetersPerSecond = 12;
    private const string Unavailable = "WEATHER_UNAVAILABLE";
    private const string WindExceeded = "WEATHER_WIND_LIMIT_EXCEEDED";
    private const string HourlyFields = "wind_speed_10m,wind_gusts_10m,rain,showers,weather_code,temperature_2m,relative_humidity_2m,wind_direction_10m";
    private static readonly HashSet<int> WeatherCodes = [0, 1, 2, 3, 45, 48, 51, 53, 55, 56, 57, 61, 63, 65, 66, 67, 71, 73, 75, 77, 80, 81, 82, 85, 86, 95, 96, 99];

    public async Task<Snapshot> EvaluateAsync(
        Guid regionId, Point? point, Guid? towerId, DateTime start, DateTime end, double maxWindMetersPerSecond, CancellationToken ct)
    {
        var snapshot = new Snapshot(Source, regionId, towerId, null, null,
            start, end, null, null, maxWindMetersPerSecond, Unavailable);
        if (end <= start || point is null || point.IsEmpty || !double.IsFinite(point.X) || !double.IsFinite(point.Y) ||
            Math.Abs(point.X) > 180 || Math.Abs(point.Y) > 90)
            return snapshot;
        snapshot = snapshot with { latitude = point.Y, longitude = point.X };

        // Mưa, dông và gió giật được báo ở cuối giờ, kể cả khi giờ đó kết thúc sau nửa đêm.
        var firstHour = start.AddTicks(-(start.Ticks % TimeSpan.TicksPerHour));
        var lastTick = end.AddTicks(-1);
        var ticksToHourEnd = TimeSpan.TicksPerHour - lastTick.Ticks % TimeSpan.TicksPerHour;
        if (lastTick.Ticks > DateTime.MaxValue.Ticks - ticksToHourEnd)
            return snapshot;
        var lastHourEnd = lastTick.AddTicks(ticksToHourEnd);
        var url = FormattableString.Invariant(
            $"https://api.open-meteo.com/v1/forecast?latitude={point.Y}&longitude={point.X}&hourly={HourlyFields}&wind_speed_unit=ms&timezone=GMT&timeformat=unixtime&start_date={firstHour:yyyy-MM-dd}&end_date={lastHourEnd:yyyy-MM-dd}");

        try
        {
            var payload = await http.GetFromJsonAsync<Forecast>(url, ct);
            if (payload?.hourly is not { time: { } times } hourly || payload.hourly_units is not { } units ||
                units.wind_speed_10m != "m/s" || hourly.wind_speed_10m?.Length != times.Length)
                return snapshot;

            return EvaluateHours(snapshot, firstHour, hourly, units);
        }
        catch (HttpRequestException) { return snapshot; }
        catch (JsonException) { return snapshot; }
        catch (NotSupportedException) { return snapshot; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return snapshot; }
    }

    private static Snapshot EvaluateHours(Snapshot snapshot, DateTime firstHour, Hourly hourly, HourlyUnits units)
    {
        var times = hourly.time!;
        var expected = new DateTimeOffset(firstHour, TimeSpan.Zero).ToUnixTimeSeconds();
        var end = new DateTimeOffset(snapshot.windowEndUtc, TimeSpan.Zero);
        double? peak = null;
        double? peakGust = null;
        var hasCompleteGusts = units.wind_gusts_10m == "m/s";
        var hasCompleteRain = units.rain == "mm" && units.showers == "mm";
        var hasCompleteCodes = true;
        var peakIndex = 0;
        var hasRain = false;
        var hasThunderstorm = false;
        var secondsPerHour = (long)TimeSpan.FromHours(1).TotalSeconds;
        for (var i = 0; i < times.Length && DateTimeOffset.FromUnixTimeSeconds(expected) < end; i++)
        {
            if (times[i] < expected)
                continue;
            var wind = hourly.wind_speed_10m![i];
            if (times[i] != expected || !IsNonNegative(wind))
                return snapshot;
            if (peak is null || wind > peak)
            {
                peak = wind;
                peakIndex = i;
            }
            var hourEndIndex = i + 1;
            expected += secondsPerHour;
            if (hourEndIndex >= times.Length || times[hourEndIndex] != expected)
            {
                hasCompleteRain = hasCompleteCodes = hasCompleteGusts = false;
                continue;
            }

            var rain = units.rain == "mm" ? ReadSample(hourly.rain, hourEndIndex) : null;
            var showers = units.showers == "mm" ? ReadSample(hourly.showers, hourEndIndex) : null;
            var code = hourly.weather_code is { } codes && hourEndIndex < codes.Length ? codes[hourEndIndex] : null;
            hasCompleteRain &= IsNonNegative(rain) && IsNonNegative(showers);
            hasCompleteCodes &= code is int value && WeatherCodes.Contains(value);
            hasRain |= rain > 0 || showers > 0 || code is 51 or 53 or 55 or 56 or 57 or 61 or 63 or 65 or 66 or 67 or 80 or 81 or 82;
            hasThunderstorm |= code is 95 or 96 or 99;

            var gust = ReadSample(hourly.wind_gusts_10m, hourEndIndex);
            if (!IsNonNegative(gust))
                hasCompleteGusts = false;
            else if (peakGust is null || gust > peakGust)
                peakGust = gust;

        }
        if (peak is null || DateTimeOffset.FromUnixTimeSeconds(expected) < end)
            return snapshot;

        var limit = snapshot.limitMetersPerSecond;
        var windExceeded = peak > limit;
        var criteria = new Criteria(
            new Check("PASS", null),
            windExceeded ? new("FAIL", FormattableString.Invariant($"Gió vượt ngưỡng {limit} m/s.")) : new("PASS", null),
            Advisory(hasRain, hasCompleteRain && hasCompleteCodes, "Có dự báo mưa trong khung bay."),
            Advisory(hasThunderstorm, hasCompleteCodes, "Có dự báo dông trong khung bay."));
        return snapshot with
        {
            peakWindMetersPerSecond = peak,
            windGustMs = hasCompleteGusts ? peakGust : null,
            forecastTimeUtc = DateTimeOffset.FromUnixTimeSeconds(times[peakIndex]),
            reason = windExceeded ? WindExceeded : null,
            criteria = criteria,
            temperatureC = ReadSample(hourly.temperature_2m, peakIndex),
            humidityPercent = ReadSample(hourly.relative_humidity_2m, peakIndex),
            windDirectionDeg = ReadSample(hourly.wind_direction_10m, peakIndex)
        };
    }

    private static bool IsNonNegative(double? value) => value is double sample && double.IsFinite(sample) && sample >= 0;

    private static double? ReadSample(double?[]? samples, int index) =>
        samples != null && index < samples.Length && samples[index] is double value && double.IsFinite(value) ? value : null;

    private static Check Advisory(bool detected, bool complete, string reason)
    {
        if (detected) return new("WARNING", reason);
        if (complete) return new("PASS", null);
        return new("NOT_EVALUATED", "Không có đủ dữ liệu để hiển thị dự báo cho khung bay.");
    }

    public sealed record Check(string status, string? reason);

    public sealed record Criteria(Check METEO_DATA_AVAILABILITY, Check METEO_WIND, Check METEO_RAIN, Check METEO_THUNDERSTORM);

    public sealed record Snapshot(string source, Guid regionId, Guid? towerId,
        double? latitude, double? longitude, DateTime windowStartUtc, DateTime windowEndUtc,
        DateTimeOffset? forecastTimeUtc, double? peakWindMetersPerSecond, double limitMetersPerSecond, string? reason)
    {
        // Tên khóa khớp FE (`findings.weather.windGustMs`), đặt khác thì FE hiển thị "—".
        public double? windGustMs { get; init; }
        public double? temperatureC { get; init; }
        public double? humidityPercent { get; init; }
        public double? windDirectionDeg { get; init; }
        public Criteria criteria { get; init; } = new(
            new("FAIL", "Không có đủ dữ liệu tốc độ gió hợp lệ cho khung bay."),
            new("NOT_EVALUATED", null), new("NOT_EVALUATED", null), new("NOT_EVALUATED", null));
    }

    private sealed record Forecast(Hourly? hourly, HourlyUnits? hourly_units);
    private sealed record Hourly(long[]? time, double?[]? wind_speed_10m, double?[]? wind_gusts_10m,
        double?[]? rain, double?[]? showers, int?[]? weather_code, double?[]? temperature_2m,
        double?[]? relative_humidity_2m, double?[]? wind_direction_10m);
    private sealed record HourlyUnits(string? wind_speed_10m, string? wind_gusts_10m, string? rain, string? showers);
}

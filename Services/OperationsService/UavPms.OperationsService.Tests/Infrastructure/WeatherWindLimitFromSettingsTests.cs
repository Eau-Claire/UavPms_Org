using System.Net;
using System.Text;
using FluentAssertions;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Infrastructure.Services;

namespace UavPms.OperationsService.Tests.Infrastructure;

/// <summary>
/// Ngưỡng gió MF01 lấy từ SystemSettings (Assessment:MaxWindMetersPerSecond), không viết cứng 12 m/s: Admin hạ ngưỡng thì
/// khung bay có gió 11 m/s bị chặn, nâng ngưỡng thì cho qua; snapshot ghi đúng ngưỡng đã dùng.
/// </summary>
public class WeatherWindLimitFromSettingsTests
{
    private static readonly DateTime Start = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(10, true)]
    [InlineData(12, false)]
    public async Task WindLimit_ComesFromCaller(double maxWind, bool exceeded)
    {
        var forecast = new AssessmentWeatherForecast(new HttpClient(new FixedForecast(windMetersPerSecond: 11)));

        var snapshot = await forecast.EvaluateAsync(Guid.NewGuid(), new Point(105.8, 21.0), null, Start, Start.AddHours(1), maxWind, CancellationToken.None);

        snapshot.limitMetersPerSecond.Should().Be(maxWind);
        snapshot.peakWindMetersPerSecond.Should().Be(11);
        (snapshot.reason == "WEATHER_WIND_LIMIT_EXCEEDED").Should().Be(exceeded);
    }

    private sealed class FixedForecast(double windMetersPerSecond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var t0 = new DateTimeOffset(Start).ToUnixTimeSeconds();
            var w = windMetersPerSecond.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var json = $$$"""
                {"hourly_units":{"wind_speed_10m":"m/s","wind_gusts_10m":"m/s","rain":"mm","showers":"mm"},
                 "hourly":{"time":[{{{t0}}},{{{t0 + 3600}}}],"wind_speed_10m":[{{{w}}},{{{w}}}],"wind_gusts_10m":[{{{w}}},{{{w}}}],
                 "rain":[0,0],"showers":[0,0],"weather_code":[0,0],"temperature_2m":[25,25],"relative_humidity_2m":[70,70],"wind_direction_10m":[90,90]}}
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}

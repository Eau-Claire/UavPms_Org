using System.Text.Json.Nodes;
using FluentAssertions;
using UavPms.OperationsService.Application.Features.Assessments;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Assessments;

/// <summary>Hồ sơ cũ chỉ lưu `peakGustMetersPerSecond`; DTO phải có thêm `windGustMs` để FE hiển thị gió giật.</summary>
public class WeatherGustAliasTests
{
    [Fact]
    public void LegacyGustKey_GetsStandardKeyWithSameValue()
    {
        var legacy = """{"maxDronesLimit":1,"weather":{"windSpeedMs":3.1,"peakGustMetersPerSecond":2.6}}""";

        var result = JsonNode.Parse(AssessmentFindings.WithWeatherGustAlias(legacy))!;

        result["weather"]!["windGustMs"]!.GetValue<double>().Should().Be(2.6);
        result["weather"]!["peakGustMetersPerSecond"]!.GetValue<double>().Should().Be(2.6);
        result["maxDronesLimit"]!.GetValue<int>().Should().Be(1);
    }

    [Theory]
    [InlineData("""{"weather":{"windGustMs":5.3}}""")]
    [InlineData("""{"weather":{"windGustMs":5.3,"peakGustMetersPerSecond":2.6}}""")]
    [InlineData("""{"maxDronesLimit":2}""")]
    [InlineData("""{"peakGustMetersPerSecond":2.6}""")]
    [InlineData("not json peakGustMetersPerSecond")]
    [InlineData("")]
    public void OtherFindings_AreReturnedUnchanged(string findings)
    {
        AssessmentFindings.WithWeatherGustAlias(findings).Should().Be(findings);
    }
}

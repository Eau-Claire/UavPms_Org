using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace UavPms.ApiGateway.Tests;

public sealed class Be215TelemetryRetirementTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task FR005_TelemetryHubRemovedAndNotificationHubPreserved(string environment)
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment(environment));
        var config = factory.Services.GetRequiredService<IConfiguration>();
        var routes = config.GetSection("Routes").GetChildren()
            .Select(r => r["UpstreamPathTemplate"] ?? string.Empty).ToArray();
        Assert.DoesNotContain(routes, route => route.StartsWith("/hubs/telemetry", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("/hubs/notifications", routes);
        using var client = factory.CreateClient();
        using var response = await client.PostAsync("/hubs/telemetry/negotiate", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}

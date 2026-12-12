using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using UavPms.OperationsService.API.Controllers;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class Be219MissionDetailDeadlineRegressionTests(PostgresFixture pg)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FR001_MissionDetail_ReturnsStoredConfirmationDeadline(bool hasDeadline)
    {
        var world = await MissionWorld.CreateAsync(pg);
        var inspector = await world.AddUserAsync(UserRoles.Inspector);
        var start = DateTime.UtcNow.AddHours(3);
        var mission = await world.CreateAndDispatchMissionAsync(start, start.AddHours(2), inspector, await world.AddDroneAsync());
        DateTime? deadline = hasDeadline ? DateTime.UtcNow.Date.AddDays(-1) : null;
        await world.Write(db => db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Missions" SET "ConfirmationDeadline" = {deadline} WHERE "Id" = {mission.Id}
            """));

        using var factory = new MissionDetailApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Be101World.Token(inspector, UserRoles.Inspector));
        using var response = await client.GetAsync($"/api/v1/missions/{mission.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("success").GetBoolean());
        var value = body.GetProperty("data").GetProperty("confirmationDeadline");
        if (deadline.HasValue)
        {
            Assert.Equal(JsonValueKind.String, value.ValueKind);
            Assert.EndsWith("Z", value.GetString());
            Assert.Equal(deadline.Value, value.GetDateTime());
        }
        else
        {
            Assert.Equal(JsonValueKind.Null, value.ValueKind);
        }
    }

    private sealed class MissionDetailApiFactory(string connection) : WebApplicationFactory<MissionController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connection,
                ["Jwt:SecretKey"] = Be101ApiFactory.JwtSecret,
                ["Jwt:Issuer"] = Be101ApiFactory.JwtIssuer,
                ["Jwt:Audience"] = Be101ApiFactory.JwtAudience,
                ["RunMigrations"] = "false"
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }
}

using Ocelot.DependencyInjection;
using Ocelot.Middleware;
using Serilog;
using Microsoft.OpenApi.Models;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using System.Text.Json.Nodes;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options =>
{
    // Allow multipart uploads up to the API's 50 MiB business limit plus
    // multipart headers while the gateway proxies the request downstream.
    // Giữ khớp Shared MediaUploadLimits.MaxRequestBodyBytes (Dockerfile Gateway không build kèm Shared).
    options.Limits.MaxRequestBodySize = 52L * 1024 * 1024;
});

var isRunningInContainer = string.Equals(
    Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"),
    "true",
    StringComparison.OrdinalIgnoreCase);
var configuredLocalDownstreams = builder.Configuration.GetValue<bool?>("Gateway:UseLocalDownstreams");

builder.Host.UseSerilog((context, loggerConfig) =>
{
    loggerConfig.WriteTo.Console();
});

builder.Configuration
    .AddJsonFile("ocelot.json", optional: false, reloadOnChange: true)
    .AddEnvironmentVariables();

// Docker service DNS is the safe default for deployed gateway instances.
// Local downstreams must be explicitly enabled for local development.
var useLocalDownstreams = configuredLocalDownstreams
    ?? (!isRunningInContainer && builder.Environment.IsDevelopment());

if (builder.Environment.IsDevelopment() && (!isRunningInContainer || useLocalDownstreams))
{
    builder.Configuration.AddJsonFile($"ocelot.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: true);
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("GatewayCors", policy =>
    {
        var allowedOrigins = builder.Configuration
            .GetSection("Cors:AllowedOrigins")
            .Get<string[]>()
            ?? new[]
            {
                "http://localhost:3000",
                "http://localhost:5173",
                "https://seppms.vercel.app",
                "https://uavpms.ddns.net"
            };

        policy.WithOrigins(allowedOrigins)
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials();
    });
});

builder.Services.AddHealthChecks();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("gateway", new OpenApiInfo
    {
        Title = "UAV PMS API Gateway",
        Version = "gateway",
        Description = "Unified Swagger entrypoint for the UAV PMS distributed services."
    });
});
builder.Services.AddHttpClient();
builder.Services.AddOcelot(builder.Configuration);

var app = builder.Build();

app.UseHealthChecks("/health");
app.UseWebSockets();
app.UseCors("GatewayCors");

// Swagger is part of the deployed API contract and must also be available
// when the gateway runs in the production Docker profile.
{
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.Equals("/swagger", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Redirect("/swagger/index.html");
            return;
        }

        await next();
    });

    var swaggerTargets = !useLocalDownstreams
        ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["identity"] = builder.Configuration["SwaggerServices:IdentityUrl"] ?? "http://identityservice:8080/swagger/v1.0/swagger.json",
            ["operations"] = builder.Configuration["SwaggerServices:OperationsUrl"] ?? "http://operationsservice:8080/swagger/v1.0/swagger.json",
            ["ai-inspection"] = builder.Configuration["SwaggerServices:AIInspectionUrl"] ?? "http://aiinspectionservice:8080/swagger/v1.0/swagger.json",
            ["notifications"] = builder.Configuration["SwaggerServices:NotificationsUrl"] ?? "http://notificationservice:8080/swagger/v1.0/swagger.json"
        }
        : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
            ["identity"] = builder.Configuration["SwaggerServices:IdentityUrl"] ?? "http://localhost:5101/swagger/v1.0/swagger.json",
            ["operations"] = builder.Configuration["SwaggerServices:OperationsUrl"] ?? "http://localhost:5102/swagger/v1.0/swagger.json",
            ["ai-inspection"] = builder.Configuration["SwaggerServices:AIInspectionUrl"] ?? "http://localhost:5103/swagger/v1.0/swagger.json",
            ["notifications"] = builder.Configuration["SwaggerServices:NotificationsUrl"] ?? "http://localhost:5104/swagger/v1.0/swagger.json"
        };

    // Aggregate downstream documents for tools such as ZAP that import one URL.
    app.Use(async (context, next) =>
    {
        if (!context.Request.Path.Equals("/swagger/v1/swagger.json", StringComparison.OrdinalIgnoreCase))
        {
            await next();
            return;
        }

        var merged = new JsonObject
        {
            ["openapi"] = "3.0.1",
            ["info"] = new JsonObject { ["title"] = "UAV PMS API", ["version"] = "1.0.0" },
            ["paths"] = new JsonObject(),
            ["components"] = new JsonObject()
        };
        var paths = (JsonObject)merged["paths"]!;
        var components = (JsonObject)merged["components"]!;
        var client = context.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient();

        foreach (var target in swaggerTargets)
        {
            using var response = await FetchSwaggerAsync(client, target.Value, context.RequestAborted);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Swagger document unavailable for {target.Key}: {response.StatusCode}");
            var content = await response.Content.ReadAsStringAsync(context.RequestAborted);

            var source = JsonNode.Parse(content)!.AsObject();
            var prefix = target.Key.Replace("-", "");
            foreach (var path in source["paths"]!.AsObject())
                paths[path.Key] = Rewrite(path.Value!.DeepClone(), prefix);
            if (source["components"] is JsonObject sourceComponents)
                foreach (var group in sourceComponents)
                    if (group.Value is JsonObject sourceGroup)
                    {
                        var dest = components[group.Key] as JsonObject ?? new JsonObject();
                        components[group.Key] = dest;
                        foreach (var item in sourceGroup)
                            dest[$"{prefix}_{item.Key}"] = Rewrite(item.Value!.DeepClone(), prefix);
                    }
        }

        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(merged.ToJsonString(), context.RequestAborted);
        return;

        static JsonNode? Rewrite(JsonNode? node, string prefix)
        {
            if (node is null)
                return null;

            if (node is JsonObject obj)
            {
                var rewritten = new JsonObject();
                foreach (var item in obj)
                    rewritten[item.Key] = Rewrite(item.Value!, prefix);
                return rewritten;
            }
            else if (node is JsonArray array)
            {
                var rewritten = new JsonArray();
                foreach (var item in array)
                    rewritten.Add(Rewrite(item!, prefix));
                return rewritten;
            }
            else if (node is JsonValue value && value.TryGetValue<string>(out var text) && text.StartsWith("#/components/", StringComparison.Ordinal))
            {
                const string componentsPointer = "#/components/";
                var pointer = text[componentsPointer.Length..];
                var separator = pointer.IndexOf('/');

                // Only rewrite references to component items. Keep malformed or
                // non-item pointers unchanged so the merge cannot create invalid
                // JSON references.
                if (separator > 0 && separator < pointer.Length - 1)
                {
                    var componentGroup = pointer[..separator];
                    var componentName = pointer[(separator + 1)..];
                    return JsonValue.Create($"{componentsPointer}{componentGroup}/{prefix}_{componentName}")!;
                }
            }
            return node.DeepClone();
        }
    });

    app.Use(async (context, next) =>
    {
        if (!context.Request.Path.StartsWithSegments("/swagger/services", out var remainingPath))
        {
            await next();
            return;
        }

        var segments = remainingPath.Value?
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            ?? Array.Empty<string>();

        if (segments.Length != 3 || segments[1] != "v1" || segments[2] != "swagger.json")
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var service = segments[0];
        if (!swaggerTargets.TryGetValue(service, out var targetUrl))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new { message = $"Unknown Swagger service '{service}'." });
            return;
        }

        var httpClientFactory = context.RequestServices.GetRequiredService<IHttpClientFactory>();
        using var response = await FetchSwaggerAsync(httpClientFactory.CreateClient(), targetUrl, context.RequestAborted);
        var content = await response.Content.ReadAsStringAsync(context.RequestAborted);

        context.Response.StatusCode = (int)response.StatusCode;
        context.Response.ContentType = response.Content.Headers.ContentType?.ToString() ?? "application/json";
        await context.Response.WriteAsync(content, context.RequestAborted);
    });

    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.RoutePrefix = "swagger";
        options.DocumentTitle = "UAV PMS APIs";
        options.SwaggerEndpoint("/swagger/gateway/swagger.json", "API Gateway");
        options.SwaggerEndpoint("/swagger/services/identity/v1/swagger.json", "Identity Service");
        options.SwaggerEndpoint("/swagger/services/operations/v1/swagger.json", "Operations Service");
        options.SwaggerEndpoint("/swagger/services/ai-inspection/v1/swagger.json", "AI Inspection Service");
        options.SwaggerEndpoint("/swagger/services/notifications/v1/swagger.json", "Notification Service");
    });
}

app.Use(async (context, next) =>
{
    if (!context.Request.Headers.ContainsKey("ClientId"))
    {
        var clientId = context.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? context.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous-client";
        context.Request.Headers["ClientId"] = clientId;
    }
    await next();
});

// Ocelot coi {id} là chuỗi, nên chặn các đường nội bộ trước khi chọn route theo ID.
app.Use(async (context, next) =>
{
    const string notifications = "/api/v1/notifications";
    var path = context.Request.Path;
    if (path.StartsWithSegments(notifications + "/realtime") ||
        path.StartsWithSegments(notifications + "/enqueue-email") ||
        path.StartsWithSegments(notifications + "/schedule"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    await next();
});

await app.UseOcelot();

app.Run();

// Some downstream versions publish v1 rather than v1.0. Use the same fallback
// for the merged document and the individual documents loaded by Swagger UI.
static async Task<HttpResponseMessage> FetchSwaggerAsync(
    HttpClient client, string targetUrl, CancellationToken cancellationToken)
{
    var response = await client.GetAsync(targetUrl, cancellationToken);
    if (response.StatusCode != System.Net.HttpStatusCode.NotFound ||
        !targetUrl.Contains("/swagger/v1.0/", StringComparison.OrdinalIgnoreCase))
        return response;

    response.Dispose();
    var fallbackUrl = targetUrl.Replace("/swagger/v1.0/", "/swagger/v1/", StringComparison.OrdinalIgnoreCase);
    return await client.GetAsync(fallbackUrl, cancellationToken);
}

public partial class Program;

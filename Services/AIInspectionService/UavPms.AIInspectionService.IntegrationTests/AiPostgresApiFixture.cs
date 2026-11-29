using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.PostgreSql;
using UavPms.AIInspectionService.API.Controllers;
using OpsDbContext = UavPms.OperationsService.Infrastructure.Persistence.ApplicationDbContext;

namespace UavPms.AIInspectionService.IntegrationTests;

/// <summary>
/// BE-REQ-005 HC-03: một container PostGIS cho cả lượt chạy, schema dựng bằng migration thật của OperationsService
/// (chủ sở hữu DB dùng chung), và pipeline ASP.NET Core thật của AIInspectionService với JWT Bearer thật trỏ vào DB đó.
/// Không có Docker: test trả về sớm khi chạy local, nhưng fail trên CI (CI=true) để không "xanh giả".
/// </summary>
public sealed class AiPostgresApiFixture : IAsyncLifetime
{
    public const string PostgisImage = "postgis/postgis:16-3.4";
    public const string JwtSecret = "be005-ai-gate5-signing-key-0123456789-abcdef";
    public const string JwtIssuer = "UavPms";
    public const string JwtAudience = "UavPmsClient";

    private PostgreSqlContainer? _container;
    private AiApiFactory? _factory;

    public bool Available { get; private set; }

    public async Task InitializeAsync()
    {
        try
        {
            _container = new PostgreSqlBuilder().WithImage(PostgisImage).Build();
            await _container.StartAsync();
        }
        catch (Exception) when (!string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            Available = false;
            return;
        }

        await using (var db = CreateOpsContext())
        {
            await db.Database.MigrateAsync();
        }

        _factory = new AiApiFactory(_container.GetConnectionString());
        Available = true;
    }

    /// <summary>DbContext của OperationsService (đủ entity) để seed dữ liệu và đọc lại trạng thái thật.</summary>
    public OpsDbContext CreateOpsContext()
    {
        var options = new DbContextOptionsBuilder<OpsDbContext>()
            .UseNpgsql(_container!.GetConnectionString(), o => o.UseNetTopologySuite())
            .Options;
        return new OpsDbContext(options);
    }

    /// <summary>HTTP client có JWT thật ký bằng khóa test; không truyền role nào thì vẫn là token hợp lệ.</summary>
    public HttpClient Client(Guid userId, params string[] roles)
    {
        var client = AnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(userId, JwtSecret, roles));
        return client;
    }

    public HttpClient AnonymousClient() =>
        _factory!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    public static string Token(Guid userId, string signingKey, params string[] roles)
    {
        var claims = new List<Claim> { new("sub", userId.ToString()) };
        claims.AddRange(roles.Select(role => new Claim("role", role)));
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(JwtIssuer, JwtAudience, claims, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(30), credentials);
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    public async Task DisposeAsync()
    {
        _factory?.Dispose();
        if (_container != null) await _container.DisposeAsync();
    }

    /// <summary>
    /// AI API thật; chỉ đổi cấu hình: JWT test và connection string của container. Không cấu hình RabbitMQ nên API tự dùng
    /// NoOpEventPublisher và không đăng ký consumer/outbox. Lấy AnomaliesController làm điểm vào vì Program của API là internal.
    /// </summary>
    private sealed class AiApiFactory : WebApplicationFactory<AnomaliesController>
    {
        private readonly string _connectionString;

        public AiApiFactory(string connectionString) => _connectionString = connectionString;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _connectionString,
                ["Jwt:SecretKey"] = JwtSecret,
                ["Jwt:Issuer"] = JwtIssuer,
                ["Jwt:Audience"] = JwtAudience,
                ["RunMigrations"] = "false"
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }
}

[CollectionDefinition(Name)]
public sealed class AiPostgresCollection : ICollectionFixture<AiPostgresApiFixture>
{
    public const string Name = "ai-postgres-api";
}

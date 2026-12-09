using System.Net;
using System.Net.Http.Headers;
using UavPms.Shared.Contracts.Constants;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using UavPms.AIInspectionService.API.Controllers;
using Testcontainers.PostgreSql;
using OpsDb = UavPms.OperationsService.Infrastructure.Persistence.ApplicationDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ProcessCallbackResults;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Infrastructure.Services;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.Shared.Contracts.Media;
using AiDb = UavPms.AIInspectionService.Infrastructure.Persistence.ApplicationDbContext;
using AiRun = UavPms.AIInspectionService.Domain.Entities.AIAnalysisRun;

namespace UavPms.AIInspectionService.IntegrationTests;

public sealed class Be212DirectInferenceGate5Tests
{
    [Fact]
    public async Task RecoversAbandonedRunAndProcessesNextQueuedRunExactlyOnce()
    {
        await using var pg = new PostgreSqlBuilder().WithImage(AiPostgresApiFixture.PostgisImage).Build();
        await pg.StartAsync();
        var connection = pg.GetConnectionString();
        var options = new DbContextOptionsBuilder<OpsDb>().UseNpgsql(connection, p => p.UseNetTopologySuite()).Options;
        await using var db = new OpsDb(options);
        await db.Database.MigrateAsync();
        using var factory = new DirectWorkerApiFactory(connection);
        var actor = Guid.NewGuid();
        var email = $"{actor:N}@be212.test";
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users" ("Id", "FullName", "Email", "Phone", "Status", "IsEmailVerified", "PasswordHash", "CreatedAt", "IsDeleted")
            VALUES ({actor}, 'BE212 Test', {email}, '', 'Active', true, 'x', now(), false)
            """);
        var mission = new Mission
        {
            Id = Guid.NewGuid(), MissionCode = $"BE212-{actor:N}"[..20],
            Title = "BE212", ManagerId = actor, AssignedToUserId = actor, Status = MissionStatus.InProgress
        };
        db.Missions.Add(mission);
        var interruptedMedia = Media(InspectionMediaStates.AiProcessing, mission.Id);
        var queuedMedia = Media(InspectionMediaStates.AiFailed, mission.Id);
        var interrupted = new AIAnalysisRun { MediaId = interruptedMedia.Id, RequestedBy = actor, Status = AIAnalysisStatus.Processing };
        db.InspectionMedia.AddRange(interruptedMedia, queuedMedia);
        db.AIAnalysisRuns.Add(interrupted);
        await db.SaveChangesAsync();

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            AiPostgresApiFixture.Token(actor, AiPostgresApiFixture.JwtSecret, UserRoles.SystemAdmin));
        using var response = await client.PostAsync($"/api/v1/missions/{mission.Id}/ai-analysis/from-media/{queuedMedia.Id}", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var queued = await db.AIAnalysisRuns.AsNoTracking().SingleAsync(r => r.MediaId == queuedMedia.Id);
        Assert.Equal(AIAnalysisStatus.Queued, queued.Status);
        Assert.Equal(actor, queued.RequestedBy);

        var analyzer = new TestAnalyzer();
        var hostScopes = factory.Services.GetRequiredService<IServiceScopeFactory>();
        var worker = new DirectAiAnalysisWorker(new TestScopes(hostScopes, analyzer), NullLogger<DirectAiAnalysisWorker>.Instance);
        Assert.True(await worker.WorkOnceAsync(CancellationToken.None));
        Assert.Equal(AIAnalysisStatus.Failed, await db.AIAnalysisRuns.Where(r => r.Id == interrupted.Id).Select(r => r.Status).SingleAsync());
        Assert.Equal(AIAnalysisStatus.Queued, await db.AIAnalysisRuns.Where(r => r.Id == queued.Id).Select(r => r.Status).SingleAsync());
        Assert.Equal(0, analyzer.CallCount);

        Assert.True(await worker.WorkOnceAsync(CancellationToken.None));
        Assert.Equal(AIAnalysisStatus.Completed, await db.AIAnalysisRuns.Where(r => r.Id == queued.Id).Select(r => r.Status).SingleAsync());
        Assert.Equal(InspectionMediaStates.AiCompleted, await db.InspectionMedia.Where(m => m.Id == queuedMedia.Id).Select(m => m.AiProcessingStatus).SingleAsync());
        Assert.False(await worker.WorkOnceAsync(CancellationToken.None));
        Assert.Equal(1, analyzer.CallCount);
        var stored = await db.DetectedAnomalies.AsNoTracking().Include(a => a.Category).SingleAsync(a => a.AnalysisRunId == queued.Id);
        Assert.Equal("BIRD_NEST", stored.Category!.CategoryCode);
        Assert.False(await db.OutboxMessages.AnyAsync(m => m.MessageType == "AIAnalysisRequestedEvent"));
        var statusMessages = await db.OutboxMessages.Where(m => m.MessageType == "AIAnalysisStatusChangedEvent").Select(m => m.Payload).ToListAsync();
        Assert.Single(statusMessages.Where(message => message.Contains(queued.Id.ToString())));

        var fencedMedia = Media(InspectionMediaStates.AiQueued, mission.Id);
        var fenced = new AIAnalysisRun { MediaId = fencedMedia.Id, Status = AIAnalysisStatus.Queued };
        db.InspectionMedia.Add(fencedMedia);
        db.AIAnalysisRuns.Add(fenced);
        await db.SaveChangesAsync();
        analyzer.DropLease = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => worker.WorkOnceAsync(CancellationToken.None));
        Assert.Equal(AIAnalysisStatus.Processing, await db.AIAnalysisRuns.Where(r => r.Id == fenced.Id).Select(r => r.Status).SingleAsync());
        analyzer.DropLease = false;
        Assert.True(await worker.WorkOnceAsync(CancellationToken.None));
        Assert.Equal(AIAnalysisStatus.Failed, await db.AIAnalysisRuns.Where(r => r.Id == fenced.Id).Select(r => r.Status).SingleAsync());
        Assert.Equal(2, analyzer.CallCount);
    }

    // Only the disposable postgis Testcontainer is supplied to the real API host.
    private sealed class DirectWorkerApiFactory(string connectionString) : WebApplicationFactory<AnomaliesController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connectionString,
                ["Jwt:SecretKey"] = AiPostgresApiFixture.JwtSecret,
                ["Jwt:Issuer"] = AiPostgresApiFixture.JwtIssuer,
                ["Jwt:Audience"] = AiPostgresApiFixture.JwtAudience,
                ["RunMigrations"] = "false"
            }));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }

    private static InspectionMedia Media(string status, Guid missionId) => new()
    {
        Id = Guid.NewGuid(), MissionId = missionId, MediaType = "Image", FileUrl = "test-bucket/test.jpg",
        AiProcessingStatus = status, ReviewStatus = InspectionMediaStates.ReviewPending,
        ValidationStatus = InspectionMediaStates.SyncLegacyValidationStatus(status, InspectionMediaStates.ReviewPending)
    };

    private sealed class TestAnalyzer : IDirectAiAnalysis
    {
        public int CallCount { get; private set; }
        public bool DropLease { get; set; }
        public DirectAiWorkerSession? Session { get; set; }

        public async Task<ProcessAiAnalysisResultCommand> AnalyzeAsync(AiRun run, CancellationToken ct)
        {
            CallCount++;
            if (DropLease)
                await Session!.Connection!.CloseAsync();
            return new ProcessAiAnalysisResultCommand
            {
                RequestId = run.Id, MediaId = run.MediaId, MissionId = run.Media!.MissionId, Status = "Completed",
                ModelName = "test-detector", CompletedAt = DateTime.UtcNow,
                Detections =
                [
                    new DetectionDto
                    {
                        Id = DirectAiAnalysis.StableId(run.Id, 0, 0).ToString(), CategoryCode = "bird_nest", ClassName = "bird_nest",
                        Confidence = 0.9, BoundingBox = new BoundingBoxDto { X = 0.1, Y = 0.1, Width = 0.2, Height = 0.2 }
                    }
                ]
            };
        }
    }

    private sealed class TestScopes(IServiceScopeFactory scopes, TestAnalyzer analyzer) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => new TestScope(scopes.CreateScope(), analyzer);
    }

    private sealed class TestScope(IServiceScope scope, TestAnalyzer analyzer) : IServiceScope, IServiceProvider
    {
        public IServiceProvider ServiceProvider => this;
        public object? GetService(Type serviceType)
        {
            if (serviceType != typeof(IDirectAiAnalysis))
                return scope.ServiceProvider.GetService(serviceType);
            analyzer.Session = scope.ServiceProvider.GetRequiredService<DirectAiWorkerSession>();
            return analyzer;
        }
        public void Dispose() => scope.Dispose();
    }
}
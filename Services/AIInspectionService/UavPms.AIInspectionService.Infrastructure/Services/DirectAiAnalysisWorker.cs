using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.ProcessCallbackResults;
using UavPms.AIInspectionService.Application.Interfaces;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Enums;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Media;

namespace UavPms.AIInspectionService.Infrastructure.Services;

public sealed class DirectAiAnalysisWorker(IServiceScopeFactory scopes, ILogger<DirectAiAnalysisWorker> logger) : BackgroundService
{
    private const long GpuWorkerLock = 202612090212;
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await WorkOnceAsync(stoppingToken))
                    continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning("AI worker will retry polling ({ErrorType})", ex.GetType().Name);
            }
            await Task.Delay(Poll, stoppingToken);
        }
    }

    public async Task<bool> WorkOnceAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var connectionString = scope.ServiceProvider.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection");
        // A dedicated session owns the GPU slot. No DB write transaction is held across inference.
        var cs = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false, KeepAlive = 15 };
        await using var dataSource = new NpgsqlDataSourceBuilder(cs.ConnectionString).UseNetTopologySuite().Build();
        await using var lease = await dataSource.OpenConnectionAsync(ct);
        await using var claim = new NpgsqlCommand($"SELECT pg_try_advisory_lock({GpuWorkerLock})", lease);
        if (await claim.ExecuteScalarAsync(ct) is not true)
            return false;

        // The same connection must perform the terminal write, or a disconnected worker could overwrite recovery.
        scope.ServiceProvider.GetRequiredService<DirectAiWorkerSession>().Connection = lease;
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var active = db.AIAnalysisRuns.AsNoTracking().Include(run => run.Media)
            .Where(run => !run.IsDeleted && run.ExecutionLocation == AIAnalysisRun.Cloud &&
                run.Media != null && !run.Media.IsDeleted && run.Media.MissionId != null &&
                run.Media.Source == InspectionMedia.SourceUavFlight &&
                (run.Media.AiProcessingStatus == InspectionMediaStates.AiQueued ||
                 run.Media.AiProcessingStatus == InspectionMediaStates.AiProcessing));
        var job = await active.Where(run => run.Status == AIAnalysisStatus.Processing)
            .OrderBy(run => run.StartedAt).ThenBy(run => run.Id).FirstOrDefaultAsync(ct);
        if (job != null)
        {
            // The lock proves no direct executor still owns this incomplete run.
            await sender.Send(Failed(job, "AI_RUN_INTERRUPTED"), ct);
            return true;
        }
        job = await active.Where(run => run.Status == AIAnalysisStatus.Queued)
            .OrderBy(run => run.CreatedAt).ThenBy(run => run.Id).FirstOrDefaultAsync(ct);
        if (job == null)
            return false;

        await sender.Send(Result(job, "Processing"), ct);
        var processor = scope.ServiceProvider.GetRequiredService<IDirectAiAnalysis>();
        var timeout = await db.SystemSettings.AsNoTracking()
            .Where(setting => setting.Key == AiRunTimeoutJob.TimeoutSettingKey && !setting.IsDeleted)
            .Select(setting => setting.Value).FirstOrDefaultAsync(ct);
        var minutes = int.TryParse(timeout, out var value) && value > 0 ? Math.Min(30, value) : 30;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(minutes));
        var result = await AnalyzeAsync(processor, job, deadline.Token, ct);
        if (result.Detections is { Count: > 0 } && !await DirectAiCategoryMapping.MapAsync(db, result.Detections, ct))
            result = Failed(job, "AI_DEFECT_CATEGORY_NOT_CONFIGURED");
        await sender.Send(result, ct);
        return true;
    }

    private async Task<ProcessAiAnalysisResultCommand> AnalyzeAsync(
        IDirectAiAnalysis processor, AIAnalysisRun run, CancellationToken deadline, CancellationToken stopping)
    {
        try
        {
            return await processor.AnalyzeAsync(run, deadline);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return Failed(run, "AI_TIMEOUT");
        }
        catch (InferenceException ex)
        {
            return Failed(run, ex.Code);
        }
        catch (Exception ex)
        {
            logger.LogWarning("AI media processing failed ({ErrorType})", ex.GetType().Name);
            return Failed(run, "AI_MEDIA_PROCESSING_FAILED");
        }
    }

    private static ProcessAiAnalysisResultCommand Result(AIAnalysisRun run, string status) => new()
    {
        RequestId = run.Id, MediaId = run.MediaId, MissionId = run.Media?.MissionId,
        Status = status, CompletedAt = DateTime.UtcNow
    };

    private static ProcessAiAnalysisResultCommand Failed(AIAnalysisRun run, string code)
    {
        var result = Result(run, "Failed");
        result.ErrorCode = code;
        result.ErrorMessage = "Không xử lý được dữ liệu AI.";
        return result;
    }
}
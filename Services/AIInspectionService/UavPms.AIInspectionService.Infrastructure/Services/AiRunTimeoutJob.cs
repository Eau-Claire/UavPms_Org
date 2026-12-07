using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UavPms.AIInspectionService.Domain.Enums;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Media;

namespace UavPms.AIInspectionService.Infrastructure.Services;

/// <summary>
/// Lượt AI kẹt ở Queued/Processing quá ngưỡng (worker chết, mất message) bị chuyển Failed với mã AI_TIMEOUT, để Analyst
/// chạy lại được (chạy lại chỉ cho phép sau Failed). Mốc tính từ lúc bắt đầu xử lý, chưa bắt đầu thì từ lúc tạo.
/// Callback đến muộn sau đó bị bỏ qua vì lượt đã ở trạng thái kết thúc.
/// </summary>
public sealed class AiRunTimeoutJob : BackgroundService
{
    public const string TimeoutSettingKey = SettingKeys.AiRunTimeoutMinutes;
    public const int DefaultTimeoutMinutes = 30;
    private const string TimeoutErrorCode = "AI_TIMEOUT";

    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AiRunTimeoutJob> _logger;

    public AiRunTimeoutJob(IServiceScopeFactory scopeFactory, ILogger<AiRunTimeoutJob> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var failed = await SweepAsync(db, DateTime.UtcNow, stoppingToken);
                if (failed > 0)
                    _logger.LogWarning("AiRunTimeoutJob marked {Count} stuck AI runs as Failed ({Code}).", failed, TimeoutErrorCode);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AiRunTimeoutJob sweep failed; retrying next interval.");
            }

            try
            {
                await Task.Delay(CheckInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>Chuyển các lượt quá hạn sang Failed tại thời điểm <paramref name="now"/>; trả về số lượt đã chuyển.</summary>
    public static async Task<int> SweepAsync(ApplicationDbContext db, DateTime now, CancellationToken ct)
    {
        var minutes = await TimeoutMinutesAsync(db, ct);
        var cutoff = now.AddMinutes(-minutes);

        var stuckRuns = await db.AIAnalysisRuns
            .Include(r => r.Media)
            .Where(r => !r.IsDeleted
                        && (r.Status == AIAnalysisStatus.Queued || r.Status == AIAnalysisStatus.Processing)
                        && (r.StartedAt ?? r.CreatedAt) <= cutoff)
            .ToListAsync(ct);
        if (stuckRuns.Count == 0)
            return 0;

        var message = $"Không nhận được kết quả AI sau {minutes} phút.";
        foreach (var run in stuckRuns)
        {
            run.Status = AIAnalysisStatus.Failed;
            run.ErrorMessage = $"[{TimeoutErrorCode}] {message}";
            run.CompletedAt = now;

            if (run.Media != null)
            {
                run.Media.AiProcessingStatus = InspectionMediaStates.AiFailed;
                run.Media.ValidationStatus = InspectionMediaStates.SyncLegacyValidationStatus(
                    run.Media.AiProcessingStatus, run.Media.ReviewStatus);
                run.Media.UpdatedAt = now;
            }

            // Cùng sự kiện như nhánh lỗi của callback: FE thấy lượt đã lỗi và hiện nút chạy lại.
            if (run.RequestedBy is not Guid requester || requester == Guid.Empty)
                continue;
            var statusEvent = new AIAnalysisStatusChangedEvent
            {
                UserId = requester,
                RequestId = run.Id,
                BatchId = run.BatchId,
                MissionId = run.Media?.MissionId,
                MediaId = run.MediaId,
                MediaType = run.Media?.MediaType ?? string.Empty,
                Status = run.Status.ToString(),
                ErrorCode = TimeoutErrorCode,
                ErrorMessage = message,
                CreatedAt = run.CreatedAt,
                CompletedAt = now
            };
            db.OutboxMessages.Add(new OutboxMessage
            {
                Id = Guid.NewGuid(),
                MessageType = nameof(AIAnalysisStatusChangedEvent),
                Payload = JsonSerializer.Serialize(statusEvent),
                OccurredAt = now
            });
        }

        await db.SaveChangesAsync(ct);
        return stuckRuns.Count;
    }

    private static async Task<int> TimeoutMinutesAsync(ApplicationDbContext db, CancellationToken ct)
    {
        var value = await db.SystemSettings.AsNoTracking()
            .Where(s => s.Key == TimeoutSettingKey && !s.IsDeleted)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
        return int.TryParse(value, out var minutes) && minutes > 0 ? minutes : DefaultTimeoutMinutes;
    }
}

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Enums;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.AIInspectionService.Infrastructure.Services;
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// F3 (Human Owner chốt 30/11): lượt AI kẹt ở Queued/Processing quá ngưỡng (mặc định 30 phút) bị chuyển Failed với mã
/// AI_TIMEOUT và báo người upload, để Analyst chạy lại được (chạy lại chỉ cho phép sau Failed).
/// </summary>
public class AiRunTimeoutJobTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task StuckRuns_BecomeFailedWithTimeout_AndNotifyRequesterOnce()
    {
        await using var db = CreateContext();
        var requester = Guid.NewGuid();
        var queued = AddRun(db, AIAnalysisStatus.Queued, createdAt: Now.AddMinutes(-31), startedAt: null, requester);
        var processing = AddRun(db, AIAnalysisStatus.Processing, createdAt: Now.AddHours(-2), startedAt: Now.AddMinutes(-45), requester);
        await SaveKeepingCreatedAtAsync(db);

        (await AiRunTimeoutJob.SweepAsync(db, Now, CancellationToken.None)).Should().Be(2);
        (await AiRunTimeoutJob.SweepAsync(db, Now.AddMinutes(1), CancellationToken.None)).Should().Be(0);

        foreach (var id in new[] { queued, processing })
        {
            var run = await db.AIAnalysisRuns.SingleAsync(r => r.Id == id);
            run.Status.Should().Be(AIAnalysisStatus.Failed);
            run.ErrorMessage.Should().Contain("AI_TIMEOUT");
            run.CompletedAt.Should().Be(Now);
        }
        var events = await db.OutboxMessages.Where(m => m.MessageType == nameof(AIAnalysisStatusChangedEvent)).ToListAsync();
        events.Should().HaveCount(2);
        events.Should().OnlyContain(m => m.Payload.Contains(requester.ToString()) && m.Payload.Contains("Failed"));
    }

    [Fact]
    public async Task RunsWithinThreshold_OrFinished_AreLeftAlone()
    {
        await using var db = CreateContext();
        // Đã chờ lâu nhưng mới bắt đầu xử lý 10 phút: tính từ lúc bắt đầu.
        var recentStart = AddRun(db, AIAnalysisStatus.Processing, createdAt: Now.AddHours(-1), startedAt: Now.AddMinutes(-10), Guid.NewGuid());
        var recentQueued = AddRun(db, AIAnalysisStatus.Queued, createdAt: Now.AddMinutes(-5), startedAt: null, Guid.NewGuid());
        var completed = AddRun(db, AIAnalysisStatus.Completed, createdAt: Now.AddDays(-1), startedAt: Now.AddDays(-1), Guid.NewGuid());
        await SaveKeepingCreatedAtAsync(db);

        (await AiRunTimeoutJob.SweepAsync(db, Now, CancellationToken.None)).Should().Be(0);

        (await db.AIAnalysisRuns.SingleAsync(r => r.Id == recentStart)).Status.Should().Be(AIAnalysisStatus.Processing);
        (await db.AIAnalysisRuns.SingleAsync(r => r.Id == recentQueued)).Status.Should().Be(AIAnalysisStatus.Queued);
        (await db.AIAnalysisRuns.SingleAsync(r => r.Id == completed)).Status.Should().Be(AIAnalysisStatus.Completed);
        (await db.OutboxMessages.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Threshold_IsReadFromSystemSettings()
    {
        await using var db = CreateContext();
        db.SystemSettings.Add(new SystemSetting { Id = Guid.NewGuid(), Key = AiRunTimeoutJob.TimeoutSettingKey, Value = "60" });
        var run = AddRun(db, AIAnalysisStatus.Queued, createdAt: Now.AddMinutes(-45), startedAt: null, Guid.NewGuid());
        await SaveKeepingCreatedAtAsync(db);

        (await AiRunTimeoutJob.SweepAsync(db, Now, CancellationToken.None)).Should().Be(0);
        (await db.AIAnalysisRuns.SingleAsync(r => r.Id == run)).Status.Should().Be(AIAnalysisStatus.Queued);
    }

    [Fact]
    public async Task L8_LegacyQueuedMediaWithoutAiRun_IsUntouched_WhileTimedOutRunMarksMediaFailed()
    {
        await using var db = CreateContext();
        var legacyMedia = new InspectionMedia
        {
            Id = Guid.NewGuid(),
            MissionId = Guid.NewGuid(),
            MediaType = "Image",
            FileUrl = "uav-media/legacy-queued.jpg",
            AiProcessingStatus = "Queued",
            ReviewStatus = "Pending",
            ValidationStatus = "PendingReview"
        };
        var stuckMedia = new InspectionMedia
        {
            Id = Guid.NewGuid(),
            MissionId = Guid.NewGuid(),
            MediaType = "Image",
            FileUrl = "uav-media/stuck-run.jpg",
            AiProcessingStatus = "Processing",
            ReviewStatus = "Pending",
            ValidationStatus = "Processing"
        };
        var stuckRun = new AIAnalysisRun
        {
            Id = Guid.NewGuid(),
            MediaId = stuckMedia.Id,
            Status = AIAnalysisStatus.Processing,
            RequestedBy = Guid.NewGuid(),
            CreatedAt = Now.AddHours(-1),
            StartedAt = Now.AddMinutes(-45)
        };
        db.InspectionMedia.AddRange(legacyMedia, stuckMedia);
        db.AIAnalysisRuns.Add(stuckRun);
        await SaveKeepingCreatedAtAsync(db);

        (await AiRunTimeoutJob.SweepAsync(db, Now, CancellationToken.None)).Should().Be(1);

        var reloadedLegacy = await db.InspectionMedia.AsNoTracking().SingleAsync(m => m.Id == legacyMedia.Id);
        reloadedLegacy.AiProcessingStatus.Should().Be("Queued");
        reloadedLegacy.ValidationStatus.Should().Be("PendingReview");

        var reloadedStuck = await db.InspectionMedia.AsNoTracking().SingleAsync(m => m.Id == stuckMedia.Id);
        reloadedStuck.AiProcessingStatus.Should().Be("Failed");
        reloadedStuck.ValidationStatus.Should().Be("Failed");
    }

    private static ApplicationDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
            Mock.Of<ICurrentUserServices>());

    // ApplicationDbContext ghi đè CreatedAt khi thêm mới; lưu xong đặt lại mốc của test (lần cập nhật không bị ghi đè).
    private static async Task SaveKeepingCreatedAtAsync(ApplicationDbContext db)
    {
        var wanted = db.ChangeTracker.Entries<AIAnalysisRun>().ToDictionary(e => e.Entity.Id, e => e.Entity.CreatedAt);
        await db.SaveChangesAsync();
        foreach (var run in db.AIAnalysisRuns.Local)
            run.CreatedAt = wanted[run.Id];
        await db.SaveChangesAsync();
    }

    private static Guid AddRun(ApplicationDbContext db, AIAnalysisStatus status, DateTime createdAt, DateTime? startedAt, Guid requester)
    {
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = Guid.NewGuid(), MediaType = "Image", FileUrl = "x.jpg" };
        var run = new AIAnalysisRun
        {
            Id = Guid.NewGuid(), MediaId = media.Id, Status = status, RequestedBy = requester,
            CreatedAt = createdAt, StartedAt = startedAt
        };
        db.InspectionMedia.Add(media);
        db.AIAnalysisRuns.Add(run);
        return run.Id;
    }
}

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Maintenance;

/// <summary>
/// Phiếu nằm ở chờ nghiệm thu quá số ngày trong SystemSettings (mặc định 2) mà không có thay đổi thì nhắc Manager
/// trong app đúng một lần cho mỗi lượt gửi nghiệm thu.
/// </summary>
public class PendingVerificationReminderTests
{
    private const string Type = NotificationTypes.MaintenanceVerificationPending;

    [Fact]
    public async Task IdleForDefaultDays_RemindsManagerOnce_InAppOnly()
    {
        await using var db = CreateContext();
        var ticket = await SeedTicketAsync(db, TicketStatus.PendingVerification);
        var since = PendingSince(ticket);

        await DeadlineReminderJob.SweepAsync(db, since.AddDays(2).AddMinutes(1), CancellationToken.None);
        await DeadlineReminderJob.SweepAsync(db, since.AddDays(3), CancellationToken.None);

        var reminder = (await db.Notifications.Where(n => n.Type == Type).ToListAsync()).Should().ContainSingle().Subject;
        reminder.UserId.Should().Be(ticket.ManagerId);
        reminder.ReferenceId.Should().Be(ticket.Id);
        reminder.Body.Should().Contain("2 ngày");
        (await db.OutboxMessages.CountAsync()).Should().Be(1);
        NotificationTypes.SendsEmail(Type).Should().BeFalse();
    }

    [Fact]
    public async Task BeforeThreshold_IsNotReminded()
    {
        await using var db = CreateContext();
        var ticket = await SeedTicketAsync(db, TicketStatus.PendingVerification);

        await DeadlineReminderJob.SweepAsync(db, PendingSince(ticket).AddDays(2).AddMinutes(-1), CancellationToken.None);

        (await db.Notifications.AnyAsync(n => n.Type == Type)).Should().BeFalse();
    }

    [Theory]
    [InlineData(TicketStatus.InProgress)]
    [InlineData(TicketStatus.Closed)]
    [InlineData(TicketStatus.Cancelled)]
    public async Task OtherStatuses_AreNotReminded(TicketStatus status)
    {
        await using var db = CreateContext();
        var ticket = await SeedTicketAsync(db, status);

        await DeadlineReminderJob.SweepAsync(db, PendingSince(ticket).AddDays(10), CancellationToken.None);

        (await db.Notifications.AnyAsync(n => n.Type == Type)).Should().BeFalse();
    }

    [Fact]
    public async Task DaysComeFromSystemSettings()
    {
        await using var db = CreateContext();
        db.SystemSettings.Add(new SystemSetting { Key = SettingKeys.ReminderMaintenanceVerificationDays, Value = "5" });
        var ticket = await SeedTicketAsync(db, TicketStatus.PendingVerification);
        var since = PendingSince(ticket);

        await DeadlineReminderJob.SweepAsync(db, since.AddDays(3), CancellationToken.None);
        (await db.Notifications.AnyAsync(n => n.Type == Type)).Should().BeFalse();

        await DeadlineReminderJob.SweepAsync(db, since.AddDays(5).AddMinutes(1), CancellationToken.None);
        (await db.Notifications.CountAsync(n => n.Type == Type)).Should().Be(1);
    }

    [Fact]
    public async Task ResubmittedAfterRework_IsRemindedAgain()
    {
        await using var db = CreateContext();
        var ticket = await SeedTicketAsync(db, TicketStatus.PendingVerification);
        var firstSince = PendingSince(ticket);
        await DeadlineReminderJob.SweepAsync(db, firstSince.AddDays(2).AddMinutes(1), CancellationToken.None);

        // Lần nhắc đầu xảy ra trước khi Manager trả làm lại và Technician gửi nghiệm thu lần nữa.
        var first = await db.Notifications.SingleAsync(n => n.Type == Type);
        first.SentAt = firstSince;
        ticket.Status = TicketStatus.InProgress;
        await db.SaveChangesAsync();
        ticket.Status = TicketStatus.PendingVerification;
        await db.SaveChangesAsync();

        await DeadlineReminderJob.SweepAsync(db, PendingSince(ticket).AddDays(2).AddMinutes(1), CancellationToken.None);

        (await db.Notifications.CountAsync(n => n.Type == Type)).Should().Be(2);
    }

    private static DateTime PendingSince(MaintenanceTicket ticket) => ticket.UpdatedAt ?? ticket.CreatedAt;

    private static ApplicationDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, Mock.Of<ICurrentUserServices>());

    private static async Task<MaintenanceTicket> SeedTicketAsync(ApplicationDbContext db, TicketStatus status)
    {
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "TK-PV-1", AnomalyId = Guid.NewGuid(), ManagerId = Guid.NewGuid(),
            TechnicianId = Guid.NewGuid(), Status = status, Description = "Tổ chim"
        };
        db.MaintenanceTickets.Add(ticket);
        await db.SaveChangesAsync();
        return ticket;
    }
}

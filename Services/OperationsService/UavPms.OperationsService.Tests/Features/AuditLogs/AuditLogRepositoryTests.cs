using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Repositories;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.AuditLogs;

public sealed class AuditLogRepositoryTests
{
    private static ApplicationDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options);
    }

    [Fact]
    public async Task GetAuditLogsPagedAsync_ShouldExcludeSystemNullUserAndTechnicalTables()
    {
        await using var db = CreateDbContext();
        var userId = Guid.NewGuid();
        var now = new DateTime(2026, 12, 11, 3, 0, 0, DateTimeKind.Utc);

        db.Users.Add(new User
        {
            Id = userId,
            Email = "admin@uavpms.test",
            FullName = "Admin Test",
            Status = "Active"
        });

        var technicalTables = new[]
        {
            "RefreshTokens",
            "TrustedDevices",
            "UserTrustedDevices",
            "OtpVerifications",
            "Notifications",
            "OutboxMessages",
            "InboxMessages",
            "ProcessedInboxEvents"
        };

        var logs = new[]
        {
            new AuditLog
            {
                UserId = null,
                TableName = "Missions",
                RecordId = Guid.NewGuid(),
                ActionType = "Modified",
                CreatedAt = now.AddMinutes(10)
            },
            new AuditLog
            {
                UserId = userId,
                TableName = "Towers",
                RecordId = Guid.NewGuid(),
                ActionType = "Added",
                CreatedAt = now.AddMinutes(1)
            },
            new AuditLog
            {
                UserId = userId,
                TableName = "Missions",
                RecordId = Guid.NewGuid(),
                ActionType = "Modified",
                CreatedAt = now.AddMinutes(5)
            }
        }.Concat(technicalTables.Select((table, index) => new AuditLog
        {
            UserId = userId,
            TableName = table,
            RecordId = Guid.NewGuid(),
            ActionType = "Added",
            CreatedAt = now.AddMinutes(20 + index)
        }));

        db.AuditLogs.AddRange(logs);
        await db.SaveChangesAsync();

        var repo = new AuditLogRepository(db);
        var (items, totalCount) = await repo.GetAuditLogsPagedAsync(1, 20, null, null, null);

        totalCount.Should().Be(2);
        items.Select(x => x.TableName).Should().Equal("Missions", "Towers");
        items.Should().OnlyContain(x => x.UserId == userId);
    }

    [Fact]
    public async Task GetAuditLogsPagedAsync_ShouldApplyTableActionAndSearchFiltersOnUserLogs()
    {
        await using var db = CreateDbContext();
        var userId = Guid.NewGuid();
        var now = new DateTime(2026, 12, 11, 4, 0, 0, DateTimeKind.Utc);

        db.Users.Add(new User
        {
            Id = userId,
            Email = "operator@uavpms.test",
            FullName = "Operator Test",
            Status = "Active"
        });

        db.AuditLogs.AddRange(
            new AuditLog
            {
                UserId = null,
                TableName = "Missions",
                RecordId = Guid.NewGuid(),
                ActionType = "Added",
                IpAddress = "10.0.0.1",
                CreatedAt = now.AddMinutes(3)
            },
            new AuditLog
            {
                UserId = userId,
                TableName = "RefreshTokens",
                RecordId = Guid.NewGuid(),
                ActionType = "Added",
                IpAddress = "10.0.0.1",
                CreatedAt = now.AddMinutes(2)
            },
            new AuditLog
            {
                UserId = userId,
                TableName = "Missions",
                RecordId = Guid.NewGuid(),
                ActionType = "Added",
                IpAddress = "10.0.0.1",
                CreatedAt = now.AddMinutes(1)
            },
            new AuditLog
            {
                UserId = userId,
                TableName = "Missions",
                RecordId = Guid.NewGuid(),
                ActionType = "Modified",
                IpAddress = "10.0.0.2",
                CreatedAt = now
            });
        await db.SaveChangesAsync();

        var repo = new AuditLogRepository(db);
        var (items, totalCount) = await repo.GetAuditLogsPagedAsync(1, 10, "operator@uavpms.test", "missions", "added");

        totalCount.Should().Be(1);
        items.Should().ContainSingle();
        items[0].TableName.Should().Be("Missions");
        items[0].ActionType.Should().Be("Added");
    }
}

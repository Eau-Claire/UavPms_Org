using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Alerts.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Alerts;

public class EmergencyAlertServiceTests
{
    // Các test này kiểm tra cơ chế cảnh báo, không kiểm tra phạm vi vùng, nên chạy dưới quyền SystemAdmin.
    private static readonly ICurrentUserServices Admin = CreateAdmin();

    private static ICurrentUserServices CreateAdmin()
    {
        var userMock = new Mock<ICurrentUserServices>();
        userMock.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
        userMock.SetupGet(u => u.IsAuthenticated).Returns(true);
        userMock.SetupGet(u => u.Roles).Returns(new[] { UavPms.Shared.Contracts.Constants.UserRoles.SystemAdmin });
        return userMock.Object;
    }

    private static ApplicationDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new ApplicationDbContext(options, Admin);
    }

    [Fact]
    public async Task GetActiveAlertsAsync_ShouldReturnOnlyActiveAlerts()
    {
        // Arrange
        await using var db = CreateContext();
        var service = new EmergencyAlertService(db, NullLogger<EmergencyAlertService>.Instance, Admin);

        var activeAlert = new EmergencyAlert
        {
            Id = Guid.NewGuid(),
            Status = "Open",
            Priority = "Critical",
            TriggeredAt = DateTime.UtcNow
        };
        var confirmedAlert = new EmergencyAlert
        {
            Id = Guid.NewGuid(),
            Status = "Resolved",
            Priority = "Critical",
            TriggeredAt = DateTime.UtcNow.AddMinutes(-10)
        };
        db.EmergencyAlerts.AddRange(activeAlert, confirmedAlert);
        await db.SaveChangesAsync();

        // Act
        var result = await service.GetActiveAlertsAsync();

        // Assert
        result.Should().HaveCount(1);
        result[0].Id.Should().Be(activeAlert.Id);
        result[0].Status.Should().Be("Open");
    }

    [Fact]
    public async Task GetAlertHistoryAsync_ShouldSupportStatusFilterAndPagination()
    {
        // Arrange
        await using var db = CreateContext();
        var service = new EmergencyAlertService(db, NullLogger<EmergencyAlertService>.Instance, Admin);

        for (int i = 0; i < 5; i++)
        {
            db.EmergencyAlerts.Add(new EmergencyAlert
            {
                Id = Guid.NewGuid(),
                Status = "Confirmed",
                Priority = "Critical",
                TriggeredAt = DateTime.UtcNow.AddMinutes(-i)
            });
        }
        db.EmergencyAlerts.Add(new EmergencyAlert
        {
            Id = Guid.NewGuid(),
            Status = "Dismissed",
            Priority = "Low",
            TriggeredAt = DateTime.UtcNow.AddMinutes(-20)
        });
        await db.SaveChangesAsync();

        // Act
        var result = await service.GetAlertHistoryAsync("Confirmed", 1, 3);

        // Assert
        result.TotalCount.Should().Be(5);
        result.Page.Should().Be(1);
        result.PageSize.Should().Be(3);
        result.Items.Should().HaveCount(3);
        result.Items.Should().OnlyContain(x => x.Status == "Confirmed");
    }

    [Fact]
    public async Task ReviewAlertAsync_ShouldUpdateStatusAndReviewNotes()
    {
        // Arrange
        await using var db = CreateContext();
        var service = new EmergencyAlertService(db, NullLogger<EmergencyAlertService>.Instance, Admin);

        var alertId = Guid.NewGuid();
        var reviewerId = Guid.NewGuid();
        db.EmergencyAlerts.Add(new EmergencyAlert
        {
            Id = alertId,
            Status = "Open",
            Priority = "Critical",
            TriggeredAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var request = new ReviewEmergencyAlertRequest
        {
            Status = "Resolved",
            Notes = "Wildfire confirmed near tower base"
        };

        // Act
        var success = await service.ReviewAlertAsync(alertId, reviewerId, request);

        // Assert
        success.Should().BeTrue();
        var updated = await db.EmergencyAlerts.FindAsync(alertId);
        updated.Should().NotBeNull();
        updated!.Status.Should().Be("Resolved");
        updated.ReviewedById.Should().Be(reviewerId);
        updated.Notes.Should().Be("Wildfire confirmed near tower base");
        updated.ResolvedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task AiDetectionCompletedConsumer_EmergencyDetection_DoesNotCreateLegacyEmergencyAlert()
    {
        await using var db = CreateContext();
        var anomalyId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();

        db.DetectedAnomalies.Add(new DetectedAnomaly
        {
            Id = anomalyId,
            MediaId = mediaId,
            CategoryId = 1,
            ValidationStatus = "InReview",
            ConfidenceScore = 0.95
        });
        await db.SaveChangesAsync();

        var consumer = new UavPms.OperationsService.Infrastructure.Messaging.AiDetectionCompletedConsumer(
            NullLogger<UavPms.OperationsService.Infrastructure.Messaging.AiDetectionCompletedConsumer>.Instance,
            null!,
            null!);

        var detectionEvent = new AiDetectionCompletedEvent
        {
            EventId = Guid.NewGuid(),
            AnomalyId = anomalyId,
            MediaId = mediaId,
            CategoryCode = "WF",
            DefectType = "Wildfire / Flashover",
            Confidence = 0.95,
            Severity = "Critical",
            IsEmergencyClass = true,
            IsDefect = true,
            DetectedAt = DateTime.UtcNow
        };

        await consumer.ProcessDefectRecordAsync(db, detectionEvent, CancellationToken.None);

        // Spec §2 / FR-013: kết quả AI khẩn cấp không còn sinh EmergencyAlert legacy, kể cả khi nhận lại cùng sự kiện.
        await consumer.ProcessDefectRecordAsync(db, detectionEvent, CancellationToken.None);
        (await db.EmergencyAlerts.AnyAsync(a => a.AnomalyId == anomalyId)).Should().BeFalse();
    }
}

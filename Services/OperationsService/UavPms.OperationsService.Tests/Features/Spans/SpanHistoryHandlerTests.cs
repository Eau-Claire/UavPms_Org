using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Common.DTOs;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Spans.Queries;
using UavPms.OperationsService.Application.Features.Towers.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Repositories;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Tests.Features.Spans;

public class SpanHistoryHandlerTests
{
    private static Mock<ICurrentUserServices> CreateUserMock(string role = UserRoles.SystemAdmin)
    {
        var mock = new Mock<ICurrentUserServices>();
        mock.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
        mock.SetupGet(u => u.IsAuthenticated).Returns(true);
        mock.SetupGet(u => u.Roles).Returns(new[] { role });
        return mock;
    }

    private static ApplicationDbContext CreateContext(ICurrentUserServices user)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new ApplicationDbContext(options, user);
    }

    private static GetSpanHistoryQueryHandler CreateHandler(ApplicationDbContext db, ICurrentUserServices user)
        => new(
            new SpanRepository(db, new GeographicAccessFilter(db, user)),
            new AnomalyRepository(db),
            new MaintenanceTicketRepository(db),
            new InspectionMediaRepository(db));

    private static LineString Segment()
        => new(new[] { new Coordinate(106.70, 10.77), new Coordinate(106.71, 10.78) }) { SRID = 4326 };

    [Fact]
    public async Task GetSpanHistory_ReturnsOnlyCurrentAnomaliesAndTicketsOfSpan_WithStats()
    {
        var user = CreateUserMock();
        await using var db = CreateContext(user.Object);
        var region = new Region { Id = Guid.NewGuid(), Code = "REG-01", Name = "Region 1", Type = RegionTypes.Ward };
        var line = new TransmissionLine { Id = Guid.NewGuid(), RegionId = region.Id, LineCode = "L-01" };
        var from = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-1", TransmissionLineId = line.Id };
        var to = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = "T-2", TransmissionLineId = line.Id };
        var span = new Span { Id = Guid.NewGuid(), TransmissionLineId = line.Id, FromTowerId = from.Id, ToTowerId = to.Id, SpanCode = "L-01-S1", Geom = Segment() };
        var otherSpan = new Span { Id = Guid.NewGuid(), TransmissionLineId = line.Id, FromTowerId = to.Id, ToTowerId = from.Id, SpanCode = "L-01-S2", Geom = Segment() };
        db.Regions.Add(region);
        db.TransmissionLines.Add(line);
        db.Towers.AddRange(from, to);
        db.Spans.AddRange(span, otherSpan);
        var category = new DefectCategory { Id = 1, CategoryCode = "DEF", CategoryName = "Defect" };
        db.DefectCategories.Add(category);
        var mission = new Mission { Id = Guid.NewGuid(), Status = MissionStatus.Completed };
        db.Missions.Add(mission);
        var capturedAt = new DateTime(2026, 10, 20, 8, 0, 0, DateTimeKind.Utc);
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, MediaType = "Image", FileUrl = "/a.jpg", CapturedAt = capturedAt };
        var otherMedia = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, MediaType = "Image", FileUrl = "/b.jpg", CapturedAt = capturedAt.AddDays(3) };
        db.InspectionMedia.AddRange(media, otherMedia);

        DetectedAnomaly Anomaly(Guid spanId, Guid mediaId, string status, int day) => new()
        {
            Id = Guid.NewGuid(), MediaId = mediaId, SpanId = spanId, CategoryId = category.Id, ValidationStatus = status,
            CreatedAt = new DateTime(2026, 10, day, 0, 0, 0, DateTimeKind.Utc)
        };
        var pending = Anomaly(span.Id, media.Id, "Pending", 1);
        var confirmed = Anomaly(span.Id, media.Id, "Confirmed", 2);
        var superseded = Anomaly(span.Id, media.Id, "Pending", 3);
        superseded.SupersededById = confirmed.Id;
        var foreign = Anomaly(otherSpan.Id, otherMedia.Id, "Pending", 4);
        db.DetectedAnomalies.AddRange(pending, confirmed, superseded, foreign);
        var ticket = new MaintenanceTicket { Id = Guid.NewGuid(), TicketCode = "MT-1", AnomalyId = confirmed.Id, Status = TicketStatus.InProgress };
        db.MaintenanceTickets.AddRange(ticket,
            new MaintenanceTicket { Id = Guid.NewGuid(), TicketCode = "MT-2", AnomalyId = foreign.Id, Status = TicketStatus.Open });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var result = await CreateHandler(db, user.Object).Handle(new GetSpanHistoryQuery(span.Id), CancellationToken.None);

        result.Span.Id.Should().Be(span.Id);
        result.Anomalies.Select(a => a.Id).Should().Equal(confirmed.Id, pending.Id);
        result.MaintenanceHistory.Select(t => t.Id).Should().Equal(ticket.Id);
        result.AnomaliesPagination.Should().Be(new PaginationMetaData(1, 20, 2, 1));
        result.Stats.Should().Be(new TowerHistoryStatsDto(
            TotalAnomalies: 2, PendingAnomalies: 1, ConfirmedAnomalies: 1, OpenAnomalies: 2,
            TotalTickets: 1, OpenTickets: 0, InProgressTickets: 1, ActiveTickets: 1, LastInspectedAt: capturedAt));

        var confirmedOnly = await CreateHandler(db, user.Object).Handle(
            new GetSpanHistoryQuery(span.Id, ValidationStatus: "confirmed"), CancellationToken.None);
        confirmedOnly.Anomalies.Select(a => a.Id).Should().Equal(confirmed.Id);
    }

    [Fact]
    public async Task GetSpanHistory_UnknownSpan_ThrowsNotFound()
    {
        var user = CreateUserMock();
        await using var db = CreateContext(user.Object);

        var act = () => CreateHandler(db, user.Object).Handle(new GetSpanHistoryQuery(Guid.NewGuid()), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public void GetSpanHistoryValidator_RejectsUnknownStatusAndInvertedRange()
    {
        var validator = new GetSpanHistoryQueryValidator();
        var id = Guid.NewGuid();

        validator.Validate(new GetSpanHistoryQuery(id, ValidationStatus: "pending")).IsValid.Should().BeTrue();
        validator.Validate(new GetSpanHistoryQuery(id, ValidationStatus: "Approved")).IsValid.Should().BeFalse();
        validator.Validate(new GetSpanHistoryQuery(id, From: DateTime.UtcNow, To: DateTime.UtcNow.AddDays(-1))).IsValid.Should().BeFalse();
    }
}

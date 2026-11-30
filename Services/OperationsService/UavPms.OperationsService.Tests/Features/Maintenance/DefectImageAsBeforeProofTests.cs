using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Maintenance;

/// <summary>
/// FR-014 (đủ ảnh trước và sau khi sửa): với phiếu sinh từ khuyết tật, ảnh UAV chụp khuyết tật chính là ảnh "trước sửa
/// chữa", nên Technician chỉ cần tải ảnh sau. Phiếu không có ảnh khuyết tật gốc vẫn phải có ảnh Before do Technician tải.
/// </summary>
public class DefectImageAsBeforeProofTests
{
    [Fact]
    public async Task TicketFromDefectWithImage_OnlyNeedsAfterProof()
    {
        var (db, service, ticketId) = await SeedAsync(defectImageUrl: "uav-media/defect.jpg", withAfterProof: true);

        var ticket = await service.UpdateTicketStatusAsync(ticketId, "PendingVerification");

        ticket.Status.Should().Be("PendingVerification");
        await db.DisposeAsync();
    }

    [Fact]
    public async Task TicketFromDefectWithImage_StillNeedsAfterProof()
    {
        var (db, service, ticketId) = await SeedAsync(defectImageUrl: "uav-media/defect.jpg", withAfterProof: false);

        var act = () => service.UpdateTicketStatusAsync(ticketId, "PendingVerification");

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*REPAIR_PROOF_BEFORE_AFTER_REQUIRED*");
        await db.DisposeAsync();
    }

    [Fact]
    public async Task DefectWithoutImage_StillNeedsBeforeProof()
    {
        var (db, service, ticketId) = await SeedAsync(defectImageUrl: "", withAfterProof: true);

        var act = () => service.UpdateTicketStatusAsync(ticketId, "PendingVerification");

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*REPAIR_PROOF_BEFORE_AFTER_REQUIRED*");
        await db.DisposeAsync();
    }

    private static async Task<(ApplicationDbContext Db, MaintenanceTicketService Service, Guid TicketId)> SeedAsync(
        string defectImageUrl, bool withAfterProof)
    {
        var technicianId = Guid.NewGuid();
        var technician = new Mock<ICurrentUserServices>();
        technician.SetupGet(u => u.UserId).Returns(technicianId);
        technician.SetupGet(u => u.IsAuthenticated).Returns(true);
        technician.SetupGet(u => u.Roles).Returns(new[] { UserRoles.Technician });
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, technician.Object);

        db.Users.Add(new User { Id = technicianId, FullName = "Technician", Status = "Active" });
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = Guid.NewGuid(), MediaType = "Image", FileUrl = defectImageUrl, ValidationStatus = "PendingReview" };
        var category = new DefectCategory { Id = 79, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", SeverityWeight = 2 };
        var anomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = media.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusConfirmed
        };
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "TK-DEF-1", AnomalyId = anomaly.Id, ManagerId = Guid.NewGuid(),
            TechnicianId = technicianId, Status = TicketStatus.InProgress, Description = "Tổ chim"
        };
        db.AddRange(media, category, anomaly, ticket);
        if (withAfterProof)
            db.MaintenanceProofs.Add(new MaintenanceProof { TicketId = ticket.Id, UploadedBy = technicianId, ProofType = MaintenanceProof.ProofTypeAfter, FileUrl = "after.jpg", TechnicianNotes = "" });
        await db.SaveChangesAsync();

        return (db, new MaintenanceTicketService(db, technician.Object), ticket.Id);
    }
}

using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Maintenance.DTOs;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Maintenance;

/// <summary>
/// BE-REQ-204 (supersede FR-014): bãi bỏ quy tắc coi ảnh UAV chụp khuyết tật là ảnh trước sửa chữa.
/// Khi gửi nghiệm thu (PendingVerification), Technician luôn phải tải ít nhất 1 ảnh Before và 1 ảnh After.
/// </summary>
public class DefectImageAsBeforeProofTests
{
    private static UpdateTicketStatusRequest ValidSubmitRequest() => new()
    {
        Status = "PendingVerification",
        RootCause = "Sứ cách điện bị nứt rạn do phóng điện bề mặt lâu ngày",
        CorrectiveAction = "Thay thế chuỗi sứ cách điện mới đạt chuẩn kỹ thuật",
        ExecutionMethod = "PowerCut",
        ActualCompletedAt = DateTime.UtcNow
    };

    [Fact]
    public async Task TicketFromDefectWithImage_StillNeedsExplicitBeforeProof()
    {
        var (db, service, ticketId) = await SeedAsync(defectImageUrl: "uav-media/defect.jpg", withAfterProof: true);

        var act = () => service.UpdateTicketStatusAsync(ticketId, ValidSubmitRequest());

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*REPAIR_PROOF_BEFORE_AFTER_REQUIRED*");
        await db.DisposeAsync();
    }

    [Fact]
    public async Task TicketFromDefectWithImage_StillNeedsAfterProof()
    {
        var (db, service, ticketId) = await SeedAsync(defectImageUrl: "uav-media/defect.jpg", withAfterProof: false);

        var act = () => service.UpdateTicketStatusAsync(ticketId, ValidSubmitRequest());

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*REPAIR_PROOF_BEFORE_AFTER_REQUIRED*");
        await db.DisposeAsync();
    }

    [Fact]
    public async Task DefectWithoutImage_StillNeedsBeforeProof()
    {
        var (db, service, ticketId) = await SeedAsync(defectImageUrl: "", withAfterProof: true);

        var act = () => service.UpdateTicketStatusAsync(ticketId, ValidSubmitRequest());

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
        var regionId = Guid.NewGuid();
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = regionId, TowerCode = "T-PROOF" };
        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = technicianId, RegionId = regionId });
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = Guid.NewGuid(), MediaType = "Image", FileUrl = defectImageUrl, ValidationStatus = "PendingReview" };
        var category = new DefectCategory { Id = 79, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", SeverityWeight = 2 };
        var anomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = media.Id, TowerId = tower.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusConfirmed
        };
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "TK-DEF-1", AnomalyId = anomaly.Id, ManagerId = Guid.NewGuid(),
            TechnicianId = technicianId, Status = TicketStatus.InProgress, Description = "Tổ chim"
        };
        db.AddRange(tower, media, category, anomaly, ticket);
        if (withAfterProof)
            db.MaintenanceProofs.Add(new MaintenanceProof { TicketId = ticket.Id, UploadedBy = technicianId, ProofType = MaintenanceProof.ProofTypeAfter, FileUrl = "after.jpg", TechnicianNotes = "" });
        await db.SaveChangesAsync();

        return (db, new MaintenanceTicketService(db, technician.Object), ticket.Id);
    }
}

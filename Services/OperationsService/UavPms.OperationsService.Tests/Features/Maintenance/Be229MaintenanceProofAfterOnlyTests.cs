using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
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
/// BE-REQ-229: minh chứng phiếu bảo trì chỉ còn ảnh After; proofType gửi lên bị bỏ qua;
/// nghiệm thu / đóng phiếu chỉ cần >= 1 ảnh After (không còn đòi Before).
/// </summary>
public class Be229MaintenanceProofAfterOnlyTests
{
    private static UpdateTicketStatusRequest SubmitRequest() => new()
    {
        Status = "PendingVerification",
        RootCause = "Sứ cách điện bị nứt rạn do phóng điện bề mặt lâu ngày",
        CorrectiveAction = "Thay thế chuỗi sứ cách điện mới đạt chuẩn kỹ thuật",
        ExecutionMethod = "PowerCut",
        ActualCompletedAt = DateTime.UtcNow
    };

    [Theory]
    [InlineData(null)]
    [InlineData("Before")]
    [InlineData("abc")]
    public async Task FR001_Upload_AlwaysSavesAfter_IgnoringProofType(string? proofType)
    {
        var s = await SeedAsync(TicketStatus.InProgress);

        var dto = await s.Technician.UploadProofAsync(s.TicketId, Photo(), "xong", proofType);

        dto.ProofType.Should().Be(MaintenanceProof.ProofTypeAfter);
        dto.AfterRepairImageUrl.Should().NotBeNullOrEmpty();
        (await s.Db.MaintenanceProofs.SingleAsync()).ProofType.Should().Be(MaintenanceProof.ProofTypeAfter);
    }

    [Fact]
    public async Task FR002_Submit_WithOnlyAfterPhoto_GoesToPendingVerification()
    {
        var s = await SeedAsync(TicketStatus.InProgress, MaintenanceProof.ProofTypeAfter);

        var dto = await s.Technician.UpdateTicketStatusAsync(s.TicketId, SubmitRequest());

        dto.Status.Should().Be("PendingVerification");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Before")]
    public async Task FR002_Submit_WithoutAfterPhoto_Returns400AfterRequired(string? legacyProofType)
    {
        var s = await SeedAsync(TicketStatus.InProgress, legacyProofType);

        var act = () => s.Technician.UpdateTicketStatusAsync(s.TicketId, SubmitRequest());

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*REPAIR_PROOF_AFTER_REQUIRED*");
    }

    [Fact]
    public async Task FR003_Close_WithOnlyAfterPhoto_Closes()
    {
        var s = await SeedAsync(TicketStatus.PendingVerification, MaintenanceProof.ProofTypeAfter);

        var dto = await s.Admin.CloseTicketAsync(s.TicketId, new CloseMaintenanceTicketRequest { VerificationNotes = "Đã kiểm tra hiện trường, đạt yêu cầu" });

        dto.Status.Should().Be("Closed");
    }

    [Fact]
    public async Task FR003_Close_WithoutAfterPhoto_Returns400AfterRequired()
    {
        var s = await SeedAsync(TicketStatus.PendingVerification, MaintenanceProof.ProofTypeBefore);

        var act = () => s.Admin.CloseTicketAsync(s.TicketId, new CloseMaintenanceTicketRequest { VerificationNotes = "Đã kiểm tra hiện trường, đạt yêu cầu" });

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*REPAIR_PROOF_AFTER_REQUIRED*");
    }

    [Fact]
    public async Task FR004_LegacyBeforeProof_IsKeptInTicketDetail()
    {
        var s = await SeedAsync(TicketStatus.InProgress, MaintenanceProof.ProofTypeBefore);

        var detail = await s.Admin.GetTicketByIdAsync(s.TicketId);

        detail.MaintenanceProofs.Should().ContainSingle(p => p.ProofType == MaintenanceProof.ProofTypeBefore);
    }

    private sealed record Seeded(ApplicationDbContext Db, MaintenanceTicketService Technician, MaintenanceTicketService Admin, Guid TicketId);

    private static async Task<Seeded> SeedAsync(TicketStatus status, string? existingProofType = null)
    {
        var technicianId = Guid.NewGuid();
        var technician = User(technicianId, UserRoles.Technician);
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, technician);

        var regionId = Guid.NewGuid();
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = regionId, TowerCode = "T-229" };
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = Guid.NewGuid(), MediaType = "Image", FileUrl = "uav-media/d.jpg", ValidationStatus = "PendingReview" };
        var category = new DefectCategory { Id = 229, CategoryCode = "BIRD_NEST", CategoryName = "Tổ chim", SeverityWeight = 2 };
        var manager = new User { Id = Guid.NewGuid(), FullName = "Manager", Status = "Active" };
        var anomaly = new DetectedAnomaly
        {
            Id = Guid.NewGuid(), MediaId = media.Id, TowerId = tower.Id, CategoryId = category.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusConfirmed
        };
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "TK-229", AnomalyId = anomaly.Id, ManagerId = manager.Id,
            TechnicianId = technicianId, Status = status, Description = "Sửa sứ", StartedAt = DateTime.UtcNow.AddHours(-1)
        };
        db.Users.Add(new User { Id = technicianId, FullName = "Technician", Status = "Active" });
        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = technicianId, RegionId = regionId });
        db.AddRange(tower, media, category, manager, anomaly, ticket);
        if (existingProofType != null)
            db.MaintenanceProofs.Add(new MaintenanceProof { TicketId = ticket.Id, UploadedBy = technicianId, ProofType = existingProofType, FileUrl = "proof.jpg", TechnicianNotes = "" });
        await db.SaveChangesAsync();

        var admin = User(Guid.NewGuid(), UserRoles.SystemAdmin);
        return new Seeded(db, new MaintenanceTicketService(db, technician), new MaintenanceTicketService(db, admin), ticket.Id);
    }

    private static ICurrentUserServices User(Guid id, string role)
    {
        var user = new Mock<ICurrentUserServices>();
        user.SetupGet(u => u.UserId).Returns(id);
        user.SetupGet(u => u.IsAuthenticated).Returns(true);
        user.SetupGet(u => u.Roles).Returns(new[] { role });
        return user.Object;
    }

    private static IFormFile Photo() =>
        new FormFile(new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF }), 0, 3, "file", "photo.jpg")
        {
            Headers = new HeaderDictionary(), ContentType = "image/jpeg"
        };
}

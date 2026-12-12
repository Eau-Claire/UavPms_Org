using System;
using System.IO;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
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

/// <summary>Ảnh minh chứng bảo trì theo Media:MaxUploadSizeMb (không vượt trần Gateway), không hardcode 50 MB.</summary>
public class MaintenanceProofSizeLimitTests
{
    private const long OneMb = 1024L * 1024L;

    [Fact]
    public async Task Upload_LargerThanConfiguredLimit_IsRejected()
    {
        var (service, ticketId) = await SeedAsync(configuredMb: "1");

        var act = () => service.UploadProofAsync(ticketId, Photo(2 * OneMb), "xong");

        await act.Should().ThrowAsync<BusinessRuleException>().WithMessage("*1MB*");
    }

    [Fact]
    public async Task Upload_WithinConfiguredLimit_IsSaved()
    {
        var (service, ticketId) = await SeedAsync(configuredMb: "1");

        var dto = await service.UploadProofAsync(ticketId, Photo(OneMb / 2), "xong");

        dto.ProofType.Should().Be(MaintenanceProof.ProofTypeAfter);
    }

    private static async Task<(MaintenanceTicketService Service, Guid TicketId)> SeedAsync(string configuredMb)
    {
        var technicianId = Guid.NewGuid();
        var user = new Mock<ICurrentUserServices>();
        user.SetupGet(u => u.UserId).Returns(technicianId);
        user.SetupGet(u => u.IsAuthenticated).Returns(true);
        user.SetupGet(u => u.Roles).Returns(new[] { UserRoles.Technician });
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options, user.Object);

        var regionId = Guid.NewGuid();
        var tower = new Tower { Id = Guid.NewGuid(), RegionId = regionId, TowerCode = "T-SIZE" };
        var anomaly = new DetectedAnomaly { Id = Guid.NewGuid(), TowerId = tower.Id, BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusConfirmed };
        var ticket = new MaintenanceTicket
        {
            Id = Guid.NewGuid(), TicketCode = "TK-SIZE", AnomalyId = anomaly.Id, ManagerId = Guid.NewGuid(),
            TechnicianId = technicianId, Status = TicketStatus.InProgress, Description = "Sửa sứ"
        };
        db.Users.Add(new User { Id = technicianId, FullName = "Technician", Status = "Active" });
        db.UserGeographicScopes.Add(new UserGeographicScope { Id = Guid.NewGuid(), UserId = technicianId, RegionId = regionId });
        db.SystemSettings.Add(new SystemSetting { Id = Guid.NewGuid(), Key = SettingKeys.MediaMaxUploadSizeMb, Value = configuredMb });
        db.AddRange(tower, anomaly, ticket);
        await db.SaveChangesAsync();

        return (new MaintenanceTicketService(db, user.Object), ticket.Id);
    }

    private static IFormFile Photo(long length) =>
        new FormFile(new MemoryStream(new byte[length]), 0, length, "file", "photo.jpg")
        {
            Headers = new HeaderDictionary(), ContentType = "image/jpeg"
        };
}

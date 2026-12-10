using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using UavPms.AIInspectionService.Application.Common.Security;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.AIInspectionService.Infrastructure.Repositories;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.Security;

public class AnomalyVisibilityParityTests
{
    [Theory]
    [InlineData(UserRoles.Analyst, true, true, true)]
    [InlineData(UserRoles.Analyst, false, true, true)]
    [InlineData(UserRoles.Analyst, true, false, true)]
    [InlineData(UserRoles.Analyst, false, false, false)]
    [InlineData(UserRoles.Manager, true, false, true)]
    [InlineData(UserRoles.Manager, false, false, false)]
    public async Task OperationalList_MatchesMissionPolicy(string role, bool grantRegion, bool assigned, bool expected)
    {
        var userId = Guid.NewGuid();
        var regionId = Guid.NewGuid();
        var user = new Mock<ICurrentUserServices>();
        user.SetupGet(x => x.UserId).Returns(userId);
        user.SetupGet(x => x.Roles).Returns(new[] { role });
        await using var db = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
            user.Object);
        var mission = new Mission { Id = Guid.NewGuid(), MissionCode = "OP-1", RegionId = regionId, ManagerId = userId };
        db.Missions.Add(mission);
        if (grantRegion)
            db.UserGeographicScopes.Add(new() { UserId = userId, RegionId = regionId });
        if (assigned)
            db.MissionAssignments.Add(new() { MissionId = mission.Id, UserId = userId, AssignmentRole = MissionAssignment.AnalystRole });
        var category = new DefectCategory { Id = 1, CategoryCode = "BIRD_NEST", CategoryName = "Bird nest" };
        db.DefectCategories.Add(category);
        var media = new InspectionMedia { Id = Guid.NewGuid(), MissionId = mission.Id, Mission = mission, MediaType = "Image", FileUrl = "isolated-test-object" };
        db.InspectionMedia.Add(media);
        db.DetectedAnomalies.Add(new()
        {
            Id = Guid.NewGuid(), MediaId = media.Id, Media = media, CategoryId = category.Id,
            BoundingBox = "{}", ValidationStatus = DetectedAnomaly.StatusPending
        });
        await db.SaveChangesAsync();
        var policy = new MissionAccessPolicy(new GenericRepository<MissionAssignment>(db),
            new GenericRepository<UserGeographicScope>(db), new GenericRepository<Region>(db), user.Object);

        (await policy.CanViewAsync(mission)).Should().Be(expected);
        var rows = await new AnomalyRepository(db).GetAllWithDetailsAsync(await policy.GetVisibilityAsync());
        rows.Should().HaveCount(expected ? 1 : 0);
    }
}

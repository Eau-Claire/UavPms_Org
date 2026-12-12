using System;
using System.Collections.Generic;
using System.IO;
using UavPms.OperationsService.Application.Common.Exceptions;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Features.Inspections.Commands.UploadImage;
using UavPms.OperationsService.Domain.Contracts;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Inspections;

/// <summary>
/// Chỉ nhận media gốc khi nhiệm vụ InProgress hoặc Suspended.
/// Trước khi bay (Draft, PendingAcceptance, Confirmed, Ready, Postponed) bị chặn MISSION_NOT_EXECUTING_OR_COMPLETED;
/// BE-REQ-218 chặn upload gốc sau Complete.
/// </summary>
public class UploadMissionStateTests
{
    [Theory]
    [InlineData(MissionStatus.Confirmed)]
    [InlineData(MissionStatus.Ready)]
    [InlineData(MissionStatus.Postponed)]
    [InlineData(MissionStatus.Draft)]
    public async Task BeforeFlight_UploadIsRejected(MissionStatus status)
    {
        var act = () => UploadAsync(status);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("MISSION_NOT_EXECUTING_OR_COMPLETED");
    }

    [Theory]
    [InlineData(MissionStatus.InProgress)]
    [InlineData(MissionStatus.Suspended)]
    public async Task DuringOrAfterFlight_UploadIsSaved(MissionStatus status)
    {
        var saved = await UploadAsync(status);

        saved.Should().NotBeNull();
    }

    [Fact]
    public async Task FR001_Completed_RejectsOriginalUpload()
    {
        var act = () => UploadAsync(MissionStatus.Completed);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("MISSION_ORIGINAL_MEDIA_CLOSED");
    }

    private async Task<InspectionMedia?> UploadAsync(MissionStatus status)
    {
        var missionId = Guid.NewGuid();
        var inspectorId = Guid.NewGuid();
        var regionId = Guid.NewGuid();
        InspectionMedia? saved = null;
        var tower = new Tower { Id = Guid.NewGuid(), Geom = new Point(106.7, 10.77) { SRID = 4326 } };
        var towers = new List<Tower> { tower };
        var targets = new List<MissionTarget>
        {
            new() { MissionId = missionId, TowerId = tower.Id, Sequence = 1 }
        };

        var missions = new Mock<IGenericRepository<Mission>>();
        missions.Setup(r => r.GetByIdAsync(missionId, false)).ReturnsAsync(new Mission { Id = missionId, Status = status, RegionId = regionId });
        var towerRepo = new Mock<IGenericRepository<Tower>>();
        towerRepo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<Tower, bool>>>(), false))
            .ReturnsAsync((Expression<Func<Tower, bool>> f, bool _) => towers.Where(f.Compile()).ToList());
        var targetRepo = new Mock<IGenericRepository<MissionTarget>>();
        targetRepo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<MissionTarget, bool>>>(), false))
            .ReturnsAsync((Expression<Func<MissionTarget, bool>> f, bool _) => targets.Where(f.Compile()).ToList());
        var media = new Mock<IGenericRepository<InspectionMedia>>();
        media.Setup(r => r.FindAsync(It.IsAny<Expression<Func<InspectionMedia, bool>>>(), It.IsAny<bool>())).ReturnsAsync(new List<InspectionMedia>());
        media.Setup(r => r.AddAsync(It.IsAny<InspectionMedia>())).Callback<InspectionMedia>(m => saved = m).ReturnsAsync((InspectionMedia m) => m);
        var storage = new Mock<IFileStorageService>();
        storage.Setup(s => s.SaveImageAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync("uav-media/photo.jpg");
        var assignments = new Mock<IGenericRepository<MissionAssignment>>();
        assignments.Setup(r => r.FindAsync(It.IsAny<Expression<Func<MissionAssignment, bool>>>(), false))
            .ReturnsAsync(new List<MissionAssignment>
            {
                new() { MissionId = missionId, UserId = inspectorId, AssignmentRole = MissionAssignment.InspectorRole, Status = MissionAssignmentStatus.Active }
            });
        var scopes = new Mock<IGenericRepository<UserGeographicScope>>();
        scopes.Setup(r => r.FindAsync(It.IsAny<Expression<Func<UserGeographicScope, bool>>>(), false))
            .ReturnsAsync(new List<UserGeographicScope> { new() { UserId = inspectorId, RegionId = regionId } });
        var user = new Mock<ICurrentUserServices>();
        user.Setup(u => u.UserId).Returns(inspectorId);
        user.Setup(u => u.Roles).Returns(new[] { UserRoles.Inspector });

        var handler = new UploadInspectionImageCommandHandler(
            missions.Object, towerRepo.Object, media.Object, targetRepo.Object, Mock.Of<IUnitOfWork>(), storage.Object,
            Mock.Of<IGenericRepository<OutboxMessage>>(), user.Object, Mock.Of<ILogger<UploadInspectionImageCommandHandler>>(),
            assignments.Object, scopes.Object);

        await handler.Handle(new UploadInspectionImageCommand
        {
            MissionId = missionId, CapturedAt = DateTime.UtcNow, Latitude = 10.77, Longitude = 106.7,
            FileStream = new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }), FileName = "photo.jpg", ContentType = "image/jpeg"
        }, CancellationToken.None);
        return saved;
    }
}

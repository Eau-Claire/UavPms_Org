using System;
using System.Collections.Generic;
using System.IO;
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
/// Bug 02/12: ảnh có EXIF GPS (10.865208, 106.759666) nhưng FE gửi kèm latitude/longitude khác (vị trí thiết bị lúc
/// upload) thì BE dùng tọa độ FE và bỏ qua EXIF, gắn nhầm cột. GPS trong EXIF là nơi chụp ảnh nên luôn được ưu tiên;
/// tọa độ FE gửi chỉ dùng khi ảnh không có EXIF GPS.
/// </summary>
public class ExifGpsPriorityTests
{
    private static readonly string ExifPhoto = Path.Combine(AppContext.BaseDirectory, "TestData", "exif_gps.jpg");
    private readonly Tower _nearExif = new() { Id = Guid.NewGuid(), Geom = new Point(106.7597, 10.8652) { SRID = 4326 } };
    private readonly Tower _nearFrontend = new() { Id = Guid.NewGuid(), Geom = new Point(106.7008, 10.7769) { SRID = 4326 } };

    [Fact]
    public async Task ExifGps_WinsOverCoordinatesSentByFrontend()
    {
        var saved = await UploadAsync(await File.ReadAllBytesAsync(ExifPhoto), latitude: 10.776889, longitude: 106.700806);

        saved.CaptureLocation!.Coordinate.Y.Should().BeApproximately(10.865208, 1e-6);
        saved.CaptureLocation.Coordinate.X.Should().BeApproximately(106.759666, 1e-6);
        saved.TowerId.Should().Be(_nearExif.Id);
    }

    [Fact]
    public async Task FrontendCoordinates_AreUsedOnlyWhenPhotoHasNoExifGps()
    {
        var saved = await UploadAsync(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }, latitude: 10.776889, longitude: 106.700806);

        saved.CaptureLocation!.Coordinate.Y.Should().BeApproximately(10.776889, 1e-6);
        saved.TowerId.Should().Be(_nearFrontend.Id);
    }

    private async Task<InspectionMedia> UploadAsync(byte[] photo, double latitude, double longitude)
    {
        var missionId = Guid.NewGuid();
        var inspectorId = Guid.NewGuid();
        var regionId = Guid.NewGuid();
        InspectionMedia? saved = null;
        var towers = new List<Tower> { _nearExif, _nearFrontend };
        var targets = new List<MissionTarget>
        {
            new() { MissionId = missionId, TowerId = _nearExif.Id, Sequence = 1 },
            new() { MissionId = missionId, TowerId = _nearFrontend.Id, Sequence = 2 }
        };

        var missions = new Mock<IGenericRepository<Mission>>();
        missions.Setup(r => r.GetByIdAsync(missionId, false)).ReturnsAsync(new Mission { Id = missionId, Status = MissionStatus.InProgress, RegionId = regionId });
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
            MissionId = missionId, CapturedAt = DateTime.UtcNow, Latitude = latitude, Longitude = longitude,
            FileStream = new MemoryStream(photo), FileName = "photo.jpg", ContentType = "image/jpeg"
        }, CancellationToken.None);
        return saved!;
    }
}

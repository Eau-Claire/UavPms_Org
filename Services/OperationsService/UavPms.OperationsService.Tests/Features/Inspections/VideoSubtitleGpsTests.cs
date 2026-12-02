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
using UavPms.OperationsService.Application.Features.Inspections.Commands.UploadImage;
using UavPms.OperationsService.Domain.Contracts;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Media;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Inspections;

/// <summary>
/// GPS theo từng frame video (chốt 02/12): drone DJI ghi vị trí vào luồng phụ đề của MP4. Lúc upload, BE đọc luồng này
/// thành lộ trình GPS (mỗi giây một điểm) và lưu vào InspectionMedia.GpsTrackJson; khi AI trả lỗi kèm FrameTimeSeconds,
/// AI service tra lộ trình ra vị trí rồi gắn cột gần nhất (cùng quy tắc với ảnh).
/// </summary>
public class VideoSubtitleGpsTests
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "TestData", "dji_subtitle_gps.mp4");

    [Theory]
    [InlineData("[iso: 100] [shutter: 1/500.0] [latitude: 21.030120] [longitude: 105.850340] [rel_alt: 52.100 abs_alt: 60.000]", 21.030120, 105.850340)]
    [InlineData("[latitude : 21.03012] [longtitude : 105.85034] [altitude: 52.1]", 21.03012, 105.85034)]
    [InlineData("HOME(105.8400,21.0200) 2026.11.30 09:12:44\nGPS(105.850340,21.030120,19) BAROMETER:52.1", 21.030120, 105.850340)]
    [InlineData("[latitude: -33.868800] [longitude: 151.209300]", -33.8688, 151.2093)]
    public void Parser_ReadsDjiSubtitleFormats(string cue, double lat, double lng)
    {
        SubtitleGpsParser.TryParse(cue, out var parsedLat, out var parsedLng).Should().BeTrue();
        parsedLat.Should().BeApproximately(lat, 0.000001);
        parsedLng.Should().BeApproximately(lng, 0.000001);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("FrameCnt: 1, DiffTime: 33ms [iso: 100]")]
    [InlineData("[latitude: 0.000000] [longitude: 0.000000]")]
    [InlineData("[latitude: 95.000000] [longitude: 105.850340]")]
    public void Parser_RejectsCuesWithoutValidGps(string? cue)
    {
        SubtitleGpsParser.TryParse(cue, out _, out _).Should().BeFalse();
    }

    [Fact]
    public void Extract_ReadsOnePointPerSecondFromMp4SubtitleTrack()
    {
        using var video = File.OpenRead(Fixture);

        var track = VideoGpsTrack.Extract(video);

        track.Select(p => p.Seconds).Should().Equal(0, 1, 2, 3, 4);
        track[0].Latitude.Should().BeApproximately(21.030120, 0.000001);
        track[4].Longitude.Should().BeApproximately(105.850740, 0.000001);
    }

    [Fact]
    public void Extract_ReturnsEmpty_ForStreamsWithoutSubtitleGps()
    {
        VideoGpsTrack.Extract(new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 })).Should().BeEmpty();
        VideoGpsTrack.Extract(null).Should().BeEmpty();
    }

    [Theory]
    [InlineData(2.4, 21.030320)]
    [InlineData(4.9, 21.030520)]
    public void TryLocate_UsesClosestSampleInTime(double seconds, double expectedLat)
    {
        using var video = File.OpenRead(Fixture);
        var json = VideoGpsTrack.Serialize(VideoGpsTrack.Extract(video));

        VideoGpsTrack.TryLocate(json, seconds, out var lat, out _).Should().BeTrue();
        lat.Should().BeApproximately(expectedLat, 0.000001);
    }

    [Fact]
    public void TryLocate_RejectsFramesFarFromAnySample()
    {
        using var video = File.OpenRead(Fixture);
        var json = VideoGpsTrack.Serialize(VideoGpsTrack.Extract(video));

        VideoGpsTrack.TryLocate(json, 30, out _, out _).Should().BeFalse();
        VideoGpsTrack.TryLocate(null, 1, out _, out _).Should().BeFalse();
        VideoGpsTrack.Serialize(Array.Empty<GpsTrackPoint>()).Should().BeNull();
    }

    [Fact]
    public async Task UploadingVideo_StoresGpsTrack_AndLeavesTowerForEachDefect()
    {
        InspectionMedia? saved = null;
        var (handler, missionId) = Handler(m => saved = m);
        await using var video = new MemoryStream(await File.ReadAllBytesAsync(Fixture));

        await handler.Handle(new UploadInspectionImageCommand
        {
            MissionId = missionId, FileStream = video, FileName = "DJI_0001.mp4", ContentType = "video/mp4"
        }, CancellationToken.None);

        VideoGpsTrack.TryLocate(saved!.GpsTrackJson, 3, out var lat, out _).Should().BeTrue();
        lat.Should().BeApproximately(21.030420, 0.000001);
        // Video đi qua nhiều cột: cột gắn theo từng lỗi (frame), không gắn cả video vào một cột.
        saved.TowerId.Should().BeNull();
    }

    private static (UploadInspectionImageCommandHandler Handler, Guid MissionId) Handler(Action<InspectionMedia> onSaved)
    {
        var missionId = Guid.NewGuid();
        var inspectorId = Guid.NewGuid();
        var regionId = Guid.NewGuid();
        var mission = new Mission { Id = missionId, Status = MissionStatus.InProgress, RegionId = regionId };
        var missions = new Mock<IGenericRepository<Mission>>();
        missions.Setup(r => r.GetByIdAsync(missionId, false)).ReturnsAsync(mission);
        var media = new Mock<IGenericRepository<InspectionMedia>>();
        media.Setup(r => r.FindAsync(It.IsAny<Expression<Func<InspectionMedia, bool>>>(), It.IsAny<bool>())).ReturnsAsync(new List<InspectionMedia>());
        media.Setup(r => r.AddAsync(It.IsAny<InspectionMedia>())).Callback(onSaved).ReturnsAsync((InspectionMedia m) => m);
        var targets = new Mock<IGenericRepository<MissionTarget>>();
        targets.Setup(r => r.FindAsync(It.IsAny<Expression<Func<MissionTarget, bool>>>(), false)).ReturnsAsync(new List<MissionTarget>());
        var storage = new Mock<IFileStorageService>();
        storage.Setup(s => s.SaveImageAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync("uav-media/DJI_0001.mp4");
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
            missions.Object, Mock.Of<IGenericRepository<Tower>>(), media.Object, targets.Object, Mock.Of<IUnitOfWork>(), storage.Object,
            Mock.Of<IGenericRepository<OutboxMessage>>(), user.Object, Mock.Of<ILogger<UploadInspectionImageCommandHandler>>(),
            assignments.Object, scopes.Object);
        return (handler, missionId);
    }
}

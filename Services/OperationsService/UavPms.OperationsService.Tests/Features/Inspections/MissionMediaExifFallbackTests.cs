using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Http;
using Moq;
using UavPms.OperationsService.API.Controllers;
using UavPms.OperationsService.Application.Features.Inspections.Commands.UploadImage;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Inspections;

/// <summary>
/// FR-012: POST /missions/{id}/media không chọn cột / không gửi thời điểm chụp thì để handler đọc EXIF (GPS, DateTimeOriginal)
/// và gắn cột gần nhất. Controller không được tự điền cột đầu tiên hay giờ hiện tại thay cho EXIF.
/// </summary>
public class MissionMediaExifFallbackTests
{
    [Fact]
    public async Task UploadWithoutTowerOrCaptureTime_LeavesThemForExifInHandler()
    {
        var command = await SendAsync(towerId: null, capturedAt: null);

        command.TowerId.Should().BeNull();
        command.CapturedAt.Should().Be(default);
    }

    [Fact]
    public async Task ExplicitTowerAndCaptureTime_ArePassedThrough()
    {
        var towerId = Guid.NewGuid();
        var capturedAt = new DateTime(2026, 11, 30, 3, 0, 0, DateTimeKind.Utc);

        var command = await SendAsync(towerId, capturedAt);

        command.TowerId.Should().Be(towerId);
        command.CapturedAt.Should().Be(capturedAt);
    }

    [Fact]
    public void Validator_AcceptsMissingCaptureTime_ButRejectsFutureOne()
    {
        var validator = new UploadInspectionImageCommandValidator();

        validator.Validate(Command(default)).Errors.Should().NotContain(e => e.PropertyName == "CapturedAt");
        validator.Validate(Command(DateTime.UtcNow.AddHours(1))).Errors.Should().Contain(e => e.PropertyName == "CapturedAt");
    }

    private static UploadInspectionImageCommand Command(DateTime capturedAt) => new()
    {
        MissionId = Guid.NewGuid(),
        FileName = "a.jpg",
        ContentType = "image/jpeg",
        FileStream = new MemoryStream(new byte[] { 1, 2, 3 }),
        CapturedAt = capturedAt
    };

    private static async Task<UploadInspectionImageCommand> SendAsync(Guid? towerId, DateTime? capturedAt)
    {
        UploadInspectionImageCommand? sent = null;
        // Strict: controller gọi truy vấn khác (vd. chi tiết nhiệm vụ để tự chọn cột đầu tiên) sẽ ném lỗi.
        var mediator = new Mock<ISender>(MockBehavior.Strict);
        mediator.Setup(m => m.Send(It.IsAny<UploadInspectionImageCommand>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<UploadInspectionImageResult>, CancellationToken>((c, _) => sent = (UploadInspectionImageCommand)c)
            .ReturnsAsync(new UploadInspectionImageResult());
        var file = new FormFile(new MemoryStream(new byte[] { 1, 2, 3 }), 0, 3, "file", "a.jpg")
        {
            Headers = new HeaderDictionary(), ContentType = "image/jpeg"
        };

        await new MissionController(mediator.Object).UploadMedia(Guid.NewGuid(), towerId, capturedAt, null, null, file);
        return sent!;
    }
}

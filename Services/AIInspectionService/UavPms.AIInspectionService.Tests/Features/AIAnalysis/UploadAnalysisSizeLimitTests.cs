using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.UploadStandaloneAnalysis;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Tests.Common;
using UavPms.Shared.Contracts.Constants;
using UavPms.Shared.Contracts.Events;
using UavPms.Shared.Contracts.Interfaces;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// POST /ai-analysis/upload phải theo Media:MaxUploadSizeMb như các đường upload khác, không chỉ dựa vào trần Gateway.
/// </summary>
public sealed class UploadAnalysisSizeLimitTests
{
    private const long TwoMb = 2L * 1024 * 1024;

    [Fact]
    public async Task FileLargerThanSetting_IsRejected_BeforeStorage()
    {
        var (handler, storage) = CreateHandler(settingMb: 1);

        var act = () => handler.Handle(Command(TwoMb), CancellationToken.None);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("FILE_TOO_LARGE");
        storage.Verify(s => s.SaveImageAsync(It.IsAny<Stream>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task FileWithinSetting_IsStored()
    {
        var (handler, storage) = CreateHandler(settingMb: 5);

        await handler.Handle(Command(TwoMb), CancellationToken.None);

        storage.Verify(s => s.SaveImageAsync(It.IsAny<Stream>(), It.IsAny<string>()), Times.Once);
    }

    private static readonly Guid MissionId = Guid.NewGuid();

    private static UploadStandaloneAnalysisCommand Command(long length) => new()
    {
        MissionId = MissionId,
        Files = [new UploadedFileInput { Stream = new MemoryStream(new byte[16]), FileName = "tower.jpg", ContentType = "image/jpeg", Length = length }]
    };

    private static (UploadStandaloneAnalysisCommandHandler, Mock<IFileStorageService>) CreateHandler(int settingMb)
    {
        var missions = new Mock<IGenericRepository<Mission>>();
        missions.Setup(r => r.GetByIdAsync(MissionId, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Mission { Id = MissionId, Title = "Size limit", Status = "InProgress" });
        var media = new Mock<IGenericRepository<InspectionMedia>>();
        media.Setup(r => r.AddAsync(It.IsAny<InspectionMedia>())).ReturnsAsync((InspectionMedia m) => m);
        var runs = new Mock<IGenericRepository<AIAnalysisRun>>();
        runs.Setup(r => r.AddAsync(It.IsAny<AIAnalysisRun>())).ReturnsAsync((AIAnalysisRun r) => r);
        var storage = new Mock<IFileStorageService>();
        storage.Setup(s => s.SaveImageAsync(It.IsAny<Stream>(), It.IsAny<string>())).ReturnsAsync("uav-media/tower.jpg");
        var user = new Mock<ICurrentUserServices>();
        user.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
        user.SetupGet(u => u.IsAuthenticated).Returns(true);
        var settings = new Mock<ISystemSettingService>();
        settings.Setup(s => s.GetIntAsync(SettingKeys.MediaMaxUploadSizeMb, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(settingMb);

        var handler = new UploadStandaloneAnalysisCommandHandler(missions.Object, Mock.Of<IGenericRepository<Tower>>(),
            media.Object, runs.Object, storage.Object, Mock.Of<IEventPublisher>(), user.Object, AccessPolicyStub.AllowAll(),
            Mock.Of<IUnitOfWork>(), Mock.Of<ILogger<UploadStandaloneAnalysisCommandHandler>>(), settings: settings.Object);
        return (handler, storage);
    }
}

using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.UploadStandaloneAnalysis;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using UavPms.AIInspectionService.Infrastructure.Persistence;
using UavPms.AIInspectionService.Infrastructure.Repositories;
using UavPms.AIInspectionService.Tests.Common;
using UavPms.Shared.Contracts.Events;
using Xunit;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

/// <summary>
/// Standalone upload đã bỏ (FE gỡ màn hình, 30/11): mọi upload AI phải gắn với một nhiệm vụ. Không truyền missionId thì
/// trả MISSION_REQUIRED, không lưu file, không tạo nhiệm vụ STD- thay thế.
/// </summary>
public class UploadRequiresMissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UploadWithoutMission_IsRejected_AndCreatesNothing(bool sendEmptyGuid)
    {
        await using var context = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
            Mock.Of<ICurrentUserServices>());
        var userId = Guid.NewGuid();
        context.Missions.Add(new Mission { Id = Guid.NewGuid(), MissionCode = "MS-OWN", ManagerId = userId, CreatedAt = DateTime.UtcNow });
        await context.SaveChangesAsync();
        var currentUser = new Mock<ICurrentUserServices>();
        currentUser.Setup(u => u.UserId).Returns(userId);
        var fileStorage = new Mock<IFileStorageService>();
        var handler = new UploadStandaloneAnalysisCommandHandler(
            new GenericRepository<Mission>(context),
            new GenericRepository<Tower>(context),
            new GenericRepository<InspectionMedia>(context),
            new GenericRepository<AIAnalysisRun>(context),
            fileStorage.Object,
            Mock.Of<IEventPublisher>(),
            currentUser.Object,
            AccessPolicyStub.AllowAll(),
            new UnitOfWork(context),
            Mock.Of<ILogger<UploadStandaloneAnalysisCommandHandler>>(),
            new GenericRepository<OutboxMessage>(context));

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("image"));
        var act = () => handler.Handle(new UploadStandaloneAnalysisCommand
        {
            MissionId = sendEmptyGuid ? Guid.Empty : null,
            Files = new[] { new UploadedFileInput { Stream = stream, FileName = "a.jpg", ContentType = "image/jpeg", Length = stream.Length } }
        }, CancellationToken.None);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("MISSION_REQUIRED");
        (await context.Missions.CountAsync()).Should().Be(1, "no STD- mission is created");
        (await context.InspectionMedia.AnyAsync()).Should().BeFalse();
        fileStorage.Verify(s => s.SaveImageAsync(It.IsAny<Stream>(), It.IsAny<string>()), Times.Never);
    }
}

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using UavPms.AIInspectionService.Application.Common.Exceptions;
using UavPms.AIInspectionService.Application.Features.AIAnalysis.Commands.AnalyzeExistingMedia;
using UavPms.AIInspectionService.Domain.Contracts;
using UavPms.AIInspectionService.Domain.Entities;
using UavPms.AIInspectionService.Domain.Enums;
using UavPms.AIInspectionService.Domain.Interfaces.Repositories;
using UavPms.AIInspectionService.Domain.Interfaces.Services;
using Xunit;

using UavPms.AIInspectionService.Tests.Common;

namespace UavPms.AIInspectionService.Tests.Features.AIAnalysis;

public class AnalyzeExistingMediaCommandHandlerTests
{
    private readonly Mock<IGenericRepository<Mission>> _missionRepoMock;
    private readonly Mock<IGenericRepository<InspectionMedia>> _mediaRepoMock;
    private readonly Mock<IGenericRepository<AIAnalysisRun>> _aiRequestRepoMock;
    private readonly Mock<IUnitOfWork> _unitOfWorkMock;
    private readonly Mock<IEventPublisher> _eventPublisherMock;
    private readonly Mock<ICurrentUserServices> _currentUserMock;
    private readonly Mock<ILogger<AnalyzeExistingMediaCommandHandler>> _loggerMock;

    private readonly AnalyzeExistingMediaCommandHandler _handler;

    public AnalyzeExistingMediaCommandHandlerTests()
    {
        _missionRepoMock = new Mock<IGenericRepository<Mission>>();
        _mediaRepoMock = new Mock<IGenericRepository<InspectionMedia>>();
        _aiRequestRepoMock = new Mock<IGenericRepository<AIAnalysisRun>>();
        // Mặc định media chưa có lượt phân tích nào (FR-011: được chạy lần đầu / chạy lại khi lượt trước Failed).
        _aiRequestRepoMock
            .Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<AIAnalysisRun, bool>>>(), It.IsAny<bool>()))
            .ReturnsAsync(new List<AIAnalysisRun>());
        _unitOfWorkMock = new Mock<IUnitOfWork>();
        _eventPublisherMock = new Mock<IEventPublisher>();
        _currentUserMock = new Mock<ICurrentUserServices>();
        _loggerMock = new Mock<ILogger<AnalyzeExistingMediaCommandHandler>>();

        _missionRepoMock
            .Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns((Guid id, bool track, CancellationToken _) => _missionRepoMock.Object.GetByIdAsync(id, track));
        _mediaRepoMock
            .Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns((Guid id, bool track, CancellationToken _) => _mediaRepoMock.Object.GetByIdAsync(id, track));

        _handler = new AnalyzeExistingMediaCommandHandler(
            _missionRepoMock.Object,
            _mediaRepoMock.Object,
            _aiRequestRepoMock.Object,
            _unitOfWorkMock.Object,
            _eventPublisherMock.Object,
            _currentUserMock.Object,
            AccessPolicyStub.AllowAll(),
            _loggerMock.Object
        );
    }

    [Fact]
    public async Task Handle_ShouldThrowKeyNotFoundException_WhenMissionDoesNotExist()
    {
        // Arrange
        var command = new AnalyzeExistingMediaCommand
        {
            MissionId = Guid.NewGuid(),
            MediaId = Guid.NewGuid()
        };

        _missionRepoMock.Setup(r => r.GetByIdAsync(command.MissionId, false))
            .ReturnsAsync((Mission?)null);

        // Act
        Func<Task> act = async () => await _handler.Handle(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<KeyNotFoundException>()
            .WithMessage($"*{command.MissionId}*");
    }

    [Fact]
    public async Task Handle_ShouldThrowKeyNotFoundException_WhenMediaDoesNotExist()
    {
        // Arrange
        var missionId = Guid.NewGuid();
        var command = new AnalyzeExistingMediaCommand
        {
            MissionId = missionId,
            MediaId = Guid.NewGuid()
        };

        _missionRepoMock.Setup(r => r.GetByIdAsync(missionId, false))
            .ReturnsAsync(new Mission { Id = missionId });

        _mediaRepoMock.Setup(r => r.GetByIdAsync(command.MediaId, false))
            .ReturnsAsync((InspectionMedia?)null);

        // Act
        Func<Task> act = async () => await _handler.Handle(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<KeyNotFoundException>()
            .WithMessage($"*{command.MediaId}*");
    }

    [Fact]
    public async Task Handle_ShouldThrowBusinessRuleException_WhenMediaDoesNotBelongToMission()
    {
        // Arrange
        var missionId = Guid.NewGuid();
        var command = new AnalyzeExistingMediaCommand
        {
            MissionId = missionId,
            MediaId = Guid.NewGuid()
        };

        var media = new InspectionMedia
        {
            Id = command.MediaId,
            MissionId = Guid.NewGuid() // Different mission
        };

        _missionRepoMock.Setup(r => r.GetByIdAsync(missionId, false))
            .ReturnsAsync(new Mission { Id = missionId });

        _mediaRepoMock.Setup(r => r.GetByIdAsync(command.MediaId, false))
            .ReturnsAsync(media);

        // Act
        Func<Task> act = async () => await _handler.Handle(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<BusinessRuleException>()
            .WithMessage("*does not belong*");
    }

    [Theory]
    [InlineData(AIAnalysisStatus.Queued, "AI_RUN_ACTIVE")]
    [InlineData(AIAnalysisStatus.Processing, "AI_RUN_ACTIVE")]
    [InlineData(AIAnalysisStatus.Completed, "AI_RETRY_ONLY_FAILED")]
    public async Task Handle_Retry_IsRefusedWhileRunningOrAfterSuccess(AIAnalysisStatus latestStatus, string expectedCode)
    {
        // FR-011: chỉ chạy lại khi lượt gần nhất Failed; không chồng lên lượt đang chạy, không chạy lại lượt đã xong.
        var (command, _) = ArrangeExistingMedia();
        _aiRequestRepoMock
            .Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<AIAnalysisRun, bool>>>(), It.IsAny<bool>()))
            .ReturnsAsync(new List<AIAnalysisRun> { new() { Id = Guid.NewGuid(), MediaId = command.MediaId, Status = latestStatus, CreatedAt = DateTime.UtcNow } });

        var act = () => _handler.Handle(command, CancellationToken.None);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Message.Should().Contain(expectedCode);
        _aiRequestRepoMock.Verify(r => r.AddAsync(It.IsAny<AIAnalysisRun>()), Times.Never);
    }

    [Fact]
    public async Task Handle_Retry_IsAllowedAfterAFailedRun()
    {
        var (command, _) = ArrangeExistingMedia();
        _aiRequestRepoMock
            .Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<AIAnalysisRun, bool>>>(), It.IsAny<bool>()))
            .ReturnsAsync(new List<AIAnalysisRun> { new() { Id = Guid.NewGuid(), MediaId = command.MediaId, Status = AIAnalysisStatus.Failed, CreatedAt = DateTime.UtcNow } });

        await _handler.Handle(command, CancellationToken.None);

        _aiRequestRepoMock.Verify(r => r.AddAsync(It.Is<AIAnalysisRun>(run => run.Status == AIAnalysisStatus.Queued)), Times.Once);
    }

    /// <summary>Nhiệm vụ + media hợp lệ để test luật chạy lại (policy đã cho phép ở setup).</summary>
    private (AnalyzeExistingMediaCommand Command, InspectionMedia Media) ArrangeExistingMedia()
    {
        var missionId = Guid.NewGuid();
        var command = new AnalyzeExistingMediaCommand { MissionId = missionId, MediaId = Guid.NewGuid(), AnalysisType = AnalysisType.DefectDetection, PreferredModel = "SERVER" };
        var media = new InspectionMedia { Id = command.MediaId, MissionId = missionId, FileUrl = "http://storage/existing.jpg", MediaType = "Image" };
        _missionRepoMock.Setup(r => r.GetByIdAsync(missionId, false)).ReturnsAsync(new Mission { Id = missionId });
        _mediaRepoMock.Setup(r => r.GetByIdAsync(command.MediaId, false)).ReturnsAsync(media);
        return (command, media);
    }

    [Fact]
    public async Task Handle_ShouldSaveRequestAndPublishEvent_WhenRequestIsValid()
    {
        // Arrange
        var missionId = Guid.NewGuid();
        var towerId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var command = new AnalyzeExistingMediaCommand
        {
            MissionId = missionId,
            MediaId = Guid.NewGuid(),
            AnalysisType = AnalysisType.DefectDetection,
            PreferredModel = "YOLO11",
            Notes = "Analyze existing media note"
        };

        var mission = new Mission { Id = missionId };
        var media = new InspectionMedia
        {
            Id = command.MediaId,
            MissionId = missionId,
            TowerId = towerId,
            FileUrl = "http://storage/existing.jpg",
            MediaType = "Image"
        };

        _missionRepoMock.Setup(r => r.GetByIdAsync(missionId, false))
            .ReturnsAsync(mission);

        _mediaRepoMock.Setup(r => r.GetByIdAsync(command.MediaId, false))
            .ReturnsAsync(media);

        _currentUserMock.Setup(c => c.UserId).Returns(userId);

        // Act
        var result = await _handler.Handle(command, CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result.FileUrl.Should().Be("http://storage/existing.jpg");
        result.MediaType.Should().Be("Image");
        result.AnalysisType.Should().Be(AnalysisType.DefectDetection);
        result.Status.Should().Be(AIAnalysisStatus.Queued);
        result.TowerId.Should().Be(towerId);

        _aiRequestRepoMock.Verify(r => r.AddAsync(It.Is<AIAnalysisRun>(req =>
            req.RequestedBy == userId &&
            req.MediaId == media.Id &&
            req.ExecutionLocation == AIAnalysisRun.Cloud &&
            req.ModelName == "YOLO11" &&
            req.AnalysisType == AnalysisType.DefectDetection &&
            req.Status == AIAnalysisStatus.Queued
        )), Times.Once);

        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);

        _eventPublisherMock.Verify(e => e.PublishAsync(It.Is<AIAnalysisRequestedEvent>(evt =>
            evt.FileUrl == "http://storage/existing.jpg" &&
            evt.MediaId == media.Id &&
            evt.MissionId == missionId &&
            evt.AssetId == towerId &&
            evt.TowerId == towerId &&
            evt.PreferredModel == "YOLO11" &&
            evt.AnalysisType == "DefectDetection"
        )), Times.Once);
    }
}

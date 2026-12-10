using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Reports.Queries.DownloadReport;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Reports;

public class DownloadReportQueryHandlerTests
{
    private readonly Mock<IReportRepository> _reportRepositoryMock;
    private readonly Mock<IReportExportService> _reportExportServiceMock;
    private readonly Mock<ICurrentUserServices> _currentUserServicesMock;

    public DownloadReportQueryHandlerTests()
    {
        _reportRepositoryMock = new Mock<IReportRepository>();
        _reportExportServiceMock = new Mock<IReportExportService>();
        _currentUserServicesMock = new Mock<ICurrentUserServices>();
    }

    [Fact]
    public async Task LegacyWithoutSnapshotCannotRenderLiveData()
    {
        var report = new Report { Id = Guid.NewGuid(), Code = "BC-OLD", Status = ReportStatus.Approved };
        _reportRepositoryMock.Setup(r => r.GetReportByIdWithDetailsAsync(report.Id)).ReturnsAsync(report);
        var handler = new DownloadReportQueryHandler(_reportRepositoryMock.Object, _reportExportServiceMock.Object, _currentUserServicesMock.Object);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => handler.Handle(new DownloadReportQuery(report.Id), CancellationToken.None));
        error.Code.Should().Be(ConflictErrorCodes.ReportReadOnly);
        _reportExportServiceMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExcelIsRejectedBeforeFileProcessing()
    {
        var handler = new DownloadReportQueryHandler(_reportRepositoryMock.Object, _reportExportServiceMock.Object, _currentUserServicesMock.Object);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => handler.Handle(
            new DownloadReportQuery(Guid.NewGuid(), "xlsx"), CancellationToken.None));
        error.Code.Should().Be("REPORT_FORMAT_UNSUPPORTED");
        _reportExportServiceMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task V3DownloadReadsStoredPdfWithoutRenderingAgain()
    {
        var report = new Report { Id = Guid.NewGuid(), SourceId = Guid.NewGuid(), Code = "BC-V3", PdfBytes = "%PDF-frozen"u8.ToArray() };
        _reportRepositoryMock.Setup(r => r.GetReportByIdWithDetailsAsync(report.Id)).ReturnsAsync(report);
        var handler = new DownloadReportQueryHandler(_reportRepositoryMock.Object, _reportExportServiceMock.Object, _currentUserServicesMock.Object);
        var file = await handler.Handle(new DownloadReportQuery(report.Id, Generate: true), CancellationToken.None);
        file.FileName.Should().Be("BC-V3.pdf");
        file.FileStream.Length.Should().Be(report.PdfBytes.Length);
        _reportExportServiceMock.VerifyNoOtherCalls();
    }
    [Fact]
    public async Task DownloadReport_ShouldThrowNotFoundException_WhenReportDoesNotExist()
    {
        // Arrange
        var reportId = Guid.NewGuid();
        _reportRepositoryMock.Setup(r => r.GetReportByIdWithDetailsAsync(reportId)).ReturnsAsync((Report?)null);

        var handler = new DownloadReportQueryHandler(
            _reportRepositoryMock.Object,
            _reportExportServiceMock.Object,
            _currentUserServicesMock.Object
        );

        // Act
        Func<Task> act = async () => await handler.Handle(new DownloadReportQuery(reportId, "pdf"), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task DownloadReport_ShouldHideReport_WhenManagerIsOutOfGeographicScope()
    {
        // Arrange
        var reportId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var report = new Report
        {
            Id = reportId,
            Title = "Báo cáo ngoài vùng",
            Status = ReportStatus.Approved
        };
        _reportRepositoryMock.Setup(r => r.GetReportByIdWithDetailsAsync(reportId)).ReturnsAsync(report);
        _reportRepositoryMock.Setup(r => r.CanUserManageReportAsync(managerId, report)).ReturnsAsync(false);
        _currentUserServicesMock.Setup(c => c.UserId).Returns(managerId);
        _currentUserServicesMock.Setup(c => c.IsAuthenticated).Returns(true);
        _currentUserServicesMock.Setup(c => c.Roles).Returns(new List<string> { UserRoles.Manager });

        var handler = new DownloadReportQueryHandler(
            _reportRepositoryMock.Object,
            _reportExportServiceMock.Object,
            _currentUserServicesMock.Object
        );

        // Act
        Func<Task> act = async () => await handler.Handle(new DownloadReportQuery(reportId, "pdf"), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task DownloadReport_ShouldGenerateFromSnapshot_WhenReportIsApprovedAndHasSnapshot()
    {
        // Arrange
        var reportId = Guid.NewGuid();
        var snapshotJson = "{\"reportId\":\"" + reportId + "\",\"code\":\"BC-2026-0003\",\"title\":\"Báo cáo đã duyệt\",\"totalAnomalies\":2}";
        var report = new Report
        {
            Id = reportId,
            Code = "BC-2026-0003",
            Title = "Báo cáo đã duyệt",
            Status = ReportStatus.Approved,
            Snapshot = snapshotJson
        };
        _reportRepositoryMock.Setup(r => r.GetReportByIdWithDetailsAsync(reportId)).ReturnsAsync(report);

        _reportExportServiceMock.Setup(s => s.GenerateReportFileFromSnapshotAsync(snapshotJson, "pdf", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Encoding.UTF8.GetBytes("frozen snapshot pdf content"), "application/pdf", "BC-2026-0003.pdf"));

        _currentUserServicesMock.Setup(c => c.Roles).Returns(new List<string> { UserRoles.SystemAdmin });

        var handler = new DownloadReportQueryHandler(
            _reportRepositoryMock.Object,
            _reportExportServiceMock.Object,
            _currentUserServicesMock.Object
        );

        // Act
        var result = await handler.Handle(new DownloadReportQuery(reportId, "pdf"), CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result.ContentType.Should().Be("application/pdf");
        result.FileName.Should().Be("BC-2026-0003.pdf");
        result.FileStream.Should().NotBeNull();
        result.FileStream.Length.Should().BeGreaterThan(0);

        _reportExportServiceMock.Verify(s => s.GenerateReportFileFromSnapshotAsync(snapshotJson, "pdf", It.IsAny<CancellationToken>()), Times.Once);
        _reportRepositoryMock.Verify(r => r.GetAnomaliesForReportAsync(It.IsAny<Report>()), Times.Never);
    }
}

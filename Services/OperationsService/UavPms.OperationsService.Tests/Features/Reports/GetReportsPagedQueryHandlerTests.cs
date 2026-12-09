using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using UavPms.OperationsService.Application.Features.Reports.Queries.GetReportsPaged;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using Xunit;

namespace UavPms.OperationsService.Tests.Features.Reports;

public class GetReportsPagedQueryHandlerTests
{
    private readonly Mock<IReportRepository> _reportRepositoryMock;

    public GetReportsPagedQueryHandlerTests()
    {
        _reportRepositoryMock = new Mock<IReportRepository>();
    }

    [Fact]
    public async Task GetReportsPaged_ShouldNormalizePageAndPageSize_WhenValuesAreOutOfBounds()
    {
        // Arrange
        int capturedPage = 0;
        int capturedPageSize = 0;

        _reportRepositoryMock.Setup(r => r.GetReportsPagedAsync(
            It.IsAny<int>(),
            It.IsAny<int>(),
            It.IsAny<ReportType?>(),
            It.IsAny<ReportStatus?>(),
            It.IsAny<Guid?>(),
            It.IsAny<string?>(),
            It.IsAny<string?>(),
            It.IsAny<string?>()
        ))
        .Callback<int, int, ReportType?, ReportStatus?, Guid?, string?, string?, string?>(
            (p, ps, t, s, region, q, sb, so) =>
            {
                capturedPage = p;
                capturedPageSize = ps;
            }
        )
        .ReturnsAsync((new List<Report>(), 0));

        var handler = new GetReportsPagedQueryHandler(_reportRepositoryMock.Object);

        // Act - Truyền page = -5 và pageSize = 999
        var query = new GetReportsPagedQuery(-5, 999);
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        capturedPage.Should().Be(1);
        capturedPageSize.Should().Be(100);
        result.Pagination.Page.Should().Be(1);
        result.Pagination.PageSize.Should().Be(100);
    }

    [Fact]
    public async Task GetReportsPaged_ShouldReturnEmptyListAndZeroTotalPages_WhenNoDataMatches()
    {
        // Arrange
        _reportRepositoryMock.Setup(r => r.GetReportsPagedAsync(
            It.IsAny<int>(),
            It.IsAny<int>(),
            It.IsAny<ReportType?>(),
            It.IsAny<ReportStatus?>(),
            It.IsAny<Guid?>(),
            It.IsAny<string?>(),
            It.IsAny<string?>(),
            It.IsAny<string?>()
        )).ReturnsAsync((new List<Report>(), 0));

        var handler = new GetReportsPagedQueryHandler(_reportRepositoryMock.Object);

        // Act
        var result = await handler.Handle(new GetReportsPagedQuery(1, 10), CancellationToken.None);

        // Assert
        result.Items.Should().BeEmpty();
        result.Pagination.TotalItems.Should().Be(0);
        result.Pagination.TotalPages.Should().Be(0);
    }

    [Fact]
    public async Task GetReportsPaged_ShouldParseFiltersGracefully_WhenValidFilterStringsPassed()
    {
        // Arrange
        ReportType? capturedType = null;
        ReportStatus? capturedStatus = null;

        _reportRepositoryMock.Setup(r => r.GetReportsPagedAsync(
            It.IsAny<int>(),
            It.IsAny<int>(),
            It.IsAny<ReportType?>(),
            It.IsAny<ReportStatus?>(),
            It.IsAny<Guid?>(),
            It.IsAny<string?>(),
            It.IsAny<string?>(),
            It.IsAny<string?>()
        ))
        .Callback<int, int, ReportType?, ReportStatus?, Guid?, string?, string?, string?>(
            (p, ps, t, s, region, q, sb, so) =>
            {
                capturedType = t;
                capturedStatus = s;
            }
        )
        .ReturnsAsync((new List<Report>(), 0));

        var handler = new GetReportsPagedQueryHandler(_reportRepositoryMock.Object);

        // Act
        var query = new GetReportsPagedQuery(1, 10, Type: "thermal", Status: "approved");
        await handler.Handle(query, CancellationToken.None);

        // Assert
        capturedType.Should().Be(ReportType.Thermal);
        capturedStatus.Should().Be(ReportStatus.Approved);
    }

    [Theory]
    [InlineData("invalid_type", null, "REPORT_TYPE_UNSUPPORTED")]
    [InlineData(null, "invalid_status", "REPORT_STATUS_UNSUPPORTED")]
    public async Task GetReportsPaged_RejectsInvalidFilters(string? type, string? status, string code)
    {
        var handler = new GetReportsPagedQueryHandler(_reportRepositoryMock.Object);
        var error = await Assert.ThrowsAsync<UavPms.OperationsService.Application.Common.Exceptions.BusinessRuleException>(
            () => handler.Handle(new GetReportsPagedQuery(Type: type, Status: status), CancellationToken.None));
        error.Code.Should().Be(code);
        _reportRepositoryMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetReportsPaged_UsesServerSideSourceFilter()
    {
        var source = Guid.NewGuid();
        _reportRepositoryMock.Setup(r => r.GetReportsBySourcePagedAsync(source, 1, 10,
            ReportType.MissionAudit, null, null, null, null, null))
            .ReturnsAsync((new List<Report>(), 0));
        var handler = new GetReportsPagedQueryHandler(_reportRepositoryMock.Object);
        var response = await handler.Handle(new GetReportsPagedQuery(Type: "missionaudit", SourceId: source), CancellationToken.None);
        response.Items.Should().BeEmpty();
        _reportRepositoryMock.VerifyAll();
    }
}
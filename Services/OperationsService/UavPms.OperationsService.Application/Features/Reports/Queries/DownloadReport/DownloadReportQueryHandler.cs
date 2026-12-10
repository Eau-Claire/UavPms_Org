using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Reports.DTOs;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Application.Features.Reports.Queries.DownloadReport;

public sealed class DownloadReportQueryHandler(
    IReportRepository reports,
    IReportExportService export,
    ICurrentUserServices current) : IRequestHandler<DownloadReportQuery, ReportFileDownloadDto>
{
    public async Task<ReportFileDownloadDto> Handle(DownloadReportQuery request, CancellationToken ct)
    {
        if (!string.Equals(request.Format?.Trim(), "pdf", StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("REPORT_FORMAT_UNSUPPORTED", "Chỉ hỗ trợ định dạng PDF.");

        var report = await reports.GetReportByIdWithDetailsAsync(request.Id);
        if (report == null || report.IsDeleted)
            throw new NotFoundException("Report", request.Id);
        if (current.IsAuthenticated && !current.Roles.Contains(UserRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase) &&
            !await reports.CanUserManageReportAsync(current.UserId, report))
            throw new NotFoundException("Report", request.Id);

        if (report.SourceId == null)
        {
            if (request.Generate || string.IsNullOrWhiteSpace(report.Snapshot))
                throw new BusinessRuleException(ConflictErrorCodes.ReportReadOnly, "Báo cáo lịch sử chỉ đọc và chỉ tải được nếu có bản chụp.");
            var (legacyPdf, contentType, legacyName) = await export.GenerateReportFileFromSnapshotAsync(report.Snapshot, "pdf", ct);
            return new ReportFileDownloadDto(new MemoryStream(legacyPdf), contentType, legacyName);
        }

        if (!request.Generate && report.PdfBytes is not { Length: > 0 })
            throw new BusinessRuleException(ConflictErrorCodes.ReportPdfNotGenerated, "Chưa xuất tệp PDF cho phiên bản này.");

        var pdf = report.PdfBytes is { Length: > 0 } ? report.PdfBytes
            : await reports.GetOrPersistPdfAsync(report.Id, async (snapshot, token) =>
            {
                var (bytes, _, _) = await export.GenerateReportFileFromSnapshotAsync(snapshot, "pdf", token);
                if (!bytes.AsSpan().StartsWith("%PDF-"u8))
                    throw new InvalidDataException("Report renderer did not return a complete PDF.");
                return bytes;
            }, ct);
        if (pdf == null)
            throw new NotFoundException("Report", request.Id);
        return new ReportFileDownloadDto(new MemoryStream(pdf), "application/pdf", $"{report.Code}.pdf");
    }
}
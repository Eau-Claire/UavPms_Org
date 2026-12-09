using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.DTOs;
using UavPms.OperationsService.Application.Features.Reports.DTOs;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;

namespace UavPms.OperationsService.Application.Features.Reports.Queries.GetReportsPaged;

public class GetReportsPagedQueryHandler : IRequestHandler<GetReportsPagedQuery, PaginatedReportsResponse>
{
    private readonly IReportRepository _reportRepository;

    public GetReportsPagedQueryHandler(IReportRepository reportRepository)
    {
        _reportRepository = reportRepository;
    }

    public async Task<PaginatedReportsResponse> Handle(GetReportsPagedQuery request, CancellationToken cancellationToken)
    {
        int page = request.Page < 1 ? 1 : request.Page;
        int pageSize = request.PageSize <= 0 ? 10 : (request.PageSize > 100 ? 100 : request.PageSize);

        var reportType = Parse<ReportType>(request.Type, "REPORT_TYPE_UNSUPPORTED");
        var reportStatus = Parse<ReportStatus>(request.Status, "REPORT_STATUS_UNSUPPORTED");
        var (items, totalCount) = request.SourceId.HasValue
            ? await _reportRepository.GetReportsBySourcePagedAsync(request.SourceId.Value, page, pageSize, reportType,
                reportStatus, request.RegionId, request.Search, request.SortBy, request.SortOrder)
            : await _reportRepository.GetReportsPagedAsync(page, pageSize, reportType, reportStatus,
                request.RegionId, request.Search, request.SortBy, request.SortOrder);
        int totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling((double)totalCount / pageSize);

        var dtos = new List<ReportDto>(items.Count);
        foreach (var r in items)
        {
            dtos.Add(r.ToDto(await _reportRepository.CountAnomaliesForReportAsync(r)));
        }

        var pagination = new PaginationMetaData(page, pageSize, totalCount, totalPages);

        return new PaginatedReportsResponse(dtos, pagination);
    }

    private static T? Parse<T>(string? value, string code) where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (!Enum.TryParse<T>(value, true, out var parsed) || !Enum.IsDefined(parsed))
            throw new BusinessRuleException(code, "Bộ lọc báo cáo không hợp lệ.");
        return parsed;
    }
}

using System;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Features.Reports.DTOs;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Repositories;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.Application.Features.Reports.Commands;

public sealed record CreateMissionReportRevision(Guid MissionId) : IRequest<ReportDetailDto>;
public sealed record DenyReportMutation(Guid ReportId) : IRequest;

public sealed class CreateMissionReportRevisionHandler(IReportRepository reports)
    : IRequestHandler<CreateMissionReportRevision, ReportDetailDto>
{
    public async Task<ReportDetailDto> Handle(CreateMissionReportRevision request, CancellationToken ct)
    {
        if (request.MissionId == Guid.Empty)
            throw new BusinessRuleException("REPORT_SOURCE_REQUIRED", "Cần chỉ định nhiệm vụ.");

        var report = await reports.CreateMissionRevisionAsync(request.MissionId, ct);
        return report.ToDetailDto(await reports.CountAnomaliesForReportAsync(report));
    }
}

public sealed class DenyReportMutationHandler(IReportRepository reports) : IRequestHandler<DenyReportMutation>
{
    public async Task Handle(DenyReportMutation request, CancellationToken ct)
    {
        if (await reports.GetReportByIdWithDetailsAsync(request.ReportId) == null)
            throw new NotFoundException("Report", request.ReportId);

        throw new BusinessRuleException(ConflictErrorCodes.ReportReadOnly, "Biên bản đã khóa hoặc là báo cáo lịch sử chỉ đọc.");
    }
}
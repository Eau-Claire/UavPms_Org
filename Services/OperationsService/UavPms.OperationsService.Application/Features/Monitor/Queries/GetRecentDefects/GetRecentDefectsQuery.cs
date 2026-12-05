using MediatR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UavPms.OperationsService.Application.Features.Monitor.DTOs;
using UavPms.OperationsService.Application.Common.DTOs;

namespace UavPms.OperationsService.Application.Features.Monitor.Queries.GetRecentDefects;

public record GetRecentDefectsQuery(int Page, int PageSize) : IRequest<RecentDefectsResponse>;

/// <param name="InspectionId">ID defect, dùng để mở /ai-review/{id} (tên cũ giữ cho FE).</param>
/// <param name="AnomalyId">Cùng giá trị với InspectionId, đặt tên rõ nghĩa cho client mới.</param>
/// <param name="MediaId">ID media chứa defect.</param>
public record RecentDefectDto(
    Guid InspectionId,
    Guid MissionId,
    string MissionTitle,
    string ImageUrl,
    string DefectType,
    DateTime DetectedAt,
    Guid AnomalyId,
    Guid MediaId
);

public record RecentDefectsResponse(
    List<RecentDefectDto> Items,
    PaginationMetaData Pagination
);

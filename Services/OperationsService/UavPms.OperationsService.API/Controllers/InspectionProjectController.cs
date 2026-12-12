using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UavPms.OperationsService.Application.Features.Projects.Commands;
using UavPms.OperationsService.Application.Features.Projects.DTOs;
using UavPms.OperationsService.Application.Features.Projects.Queries;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.API.Controllers;

/// <summary>
/// Tầng Dự án kiểm tra (InspectionProject): chỉ SystemAdmin và Manager trong vùng quản lý (BE-REQ-202).
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/projects")]
[ApiVersion("1.0")]
[Authorize(Roles = UserRoles.AdminAndManager)]
public class InspectionProjectController : ControllerBase
{
    private readonly ISender _mediator;

    public InspectionProjectController(ISender mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PaginatedProjectsResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] Guid? regionId = null,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetInspectionProjectsQuery(page, pageSize, regionId, status, search), ct);
        return Ok(new ApiResponse<PaginatedProjectsResponse>(true, "Lấy danh sách dự án thành công.", result));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<InspectionProjectDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetInspectionProjectByIdQuery(id), ct);
        return Ok(new ApiResponse<InspectionProjectDetailDto>(true, "Lấy chi tiết dự án thành công.", result));
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] CreateInspectionProjectRequest request, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new CreateInspectionProjectCommand(
            request.ProjectCode,
            request.Name,
            request.Description,
            request.RegionId,
            request.StartDate,
            request.EndDate,
            request.TransmissionLineIds,
            request.TowerIds), ct);

        return CreatedAtAction(nameof(GetById), new { id = result.Id }, new ApiResponse(true, "Tạo dự án thành công.", result));
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateInspectionProjectRequest request, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new UpdateInspectionProjectCommand(
            id,
            request.ProjectCode,
            request.Name,
            request.Description,
            request.RegionId,
            request.StartDate,
            request.EndDate), ct);

        return Ok(new ApiResponse(true, "Cập nhật dự án thành công.", result));
    }

    [HttpPut("{id:guid}/towers")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateTowers(Guid id, [FromBody] UpdateProjectTowersRequest request, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new UpdateProjectTowersCommand(id, request.TransmissionLineIds, request.TowerIds), ct);
        return Ok(new ApiResponse(true, "Cập nhật phạm vi cột dự án thành công.", result));
    }

    [HttpPost("{id:guid}/activate")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Activate(Guid id, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ActivateInspectionProjectCommand(id), ct);
        return Ok(new ApiResponse(true, "Kích hoạt dự án thành công.", result));
    }

    [HttpPost("{id:guid}/complete")]
    [ProducesResponseType(typeof(ApiResponse<InspectionProjectDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Complete(Guid id, [FromBody] CompleteInspectionProjectRequest? request = null, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new CompleteInspectionProjectCommand(id, request?.EarlyCloseReason), ct);
        return Ok(new ApiResponse<InspectionProjectDto>(true, "Đóng dự án thành công.", result));
    }

    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(Guid id, [FromBody] CancelInspectionProjectRequest? request = null, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new CancelInspectionProjectCommand(id, request?.Reason), ct);
        return Ok(new ApiResponse(true, "Hủy dự án thành công.", result));
    }

    [HttpGet("{id:guid}/makeup-towers")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMakeupTowers(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetProjectMakeupTowersQuery(id, page, pageSize), ct);
        return Ok(new ApiResponse(true, "Lấy danh sách cột chờ bay bù thành công.", result));
    }
}

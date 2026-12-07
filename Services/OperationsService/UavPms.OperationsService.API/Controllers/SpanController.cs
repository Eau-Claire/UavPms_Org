using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UavPms.OperationsService.Application.Features.Spans.Queries;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.API.Controllers;

/// <summary>
/// Khoảng cột 110kV (Span): chỉ đọc; vòng đời tự sinh và đồng bộ qua tuyến/cột (BE-REQ-201).
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/spans")]
[ApiVersion("1.0")]
[Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
public class SpanController : ControllerBase
{
    private readonly ISender _mediator;

    public SpanController(ISender mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] Guid? regionId = null,
        [FromQuery] Guid? transmissionLineId = null,
        [FromQuery] bool includeInactive = false,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortOrder = null)
    {
        var result = await _mediator.Send(new GetSpansQuery(
            page,
            pageSize,
            regionId,
            transmissionLineId,
            includeInactive,
            search,
            sortBy,
            sortOrder));
        return Ok(new ApiResponse(true, "Lấy danh sách khoảng cột thành công.", result));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var result = await _mediator.Send(new GetSpanByIdQuery(id));
        return Ok(new ApiResponse(true, "Lấy thông tin khoảng cột thành công.", result));
    }
}

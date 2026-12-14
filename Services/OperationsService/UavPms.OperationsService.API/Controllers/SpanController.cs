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

    /// <summary>
    /// Trang chi tiết khoảng cột: bất thường gắn khoảng cột và lịch sử bảo trì, có phân trang,
    /// lọc theo validationStatus và khoảng thời gian tạo, kèm thống kê (cùng hình dạng với towers/{id}/history).
    /// </summary>
    [HttpGet("{id:guid}/history")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetHistory(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? validationStatus = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null)
    {
        var result = await _mediator.Send(new GetSpanHistoryQuery(id, page, pageSize, validationStatus, from, to));
        return Ok(new ApiResponse(true, "Lấy lịch sử khoảng cột thành công.", result));
    }
}

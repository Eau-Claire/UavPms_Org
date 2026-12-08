using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UavPms.OperationsService.Application.Features.TransmissionLines.Commands;
using UavPms.OperationsService.Application.Features.TransmissionLines.Queries;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.API.Controllers;

/// <summary>
/// Tuyến dây 110kV: phân cấp Region → TransmissionLine → Tower &amp; Span (BE-REQ-201).
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/lines")]
[ApiVersion("1.0")]
[Authorize(Roles = UserRoles.AllAuthenticatedRoles)]
public class TransmissionLineController : ControllerBase
{
    private readonly ISender _mediator;

    public TransmissionLineController(ISender mediator)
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
        [FromQuery] bool? isActive = null,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortOrder = null,
        [FromQuery] bool includeInactive = false)
    {
        var result = await _mediator.Send(new GetTransmissionLinesQuery(
            page, pageSize, regionId, isActive, search, sortBy, sortOrder, includeInactive));
        return Ok(new ApiResponse(true, "Lấy danh sách tuyến dây 110kV thành công.", result));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, [FromQuery] bool includeInactive = false)
    {
        var result = await _mediator.Send(new GetTransmissionLineByIdQuery(id, includeInactive));
        return Ok(new ApiResponse(true, "Lấy thông tin tuyến dây 110kV thành công.", result));
    }

    [HttpPost]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] CreateTransmissionLineRequest request)
    {
        var result = await _mediator.Send(new CreateTransmissionLineCommand(
            request.RegionId,
            request.LineCode,
            request.Name,
            request.VoltageKv,
            request.Description));
        return CreatedAtAction(nameof(GetById), new { id = result.Id }, new ApiResponse(true, "Tạo tuyến dây 110kV thành công.", result));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateTransmissionLineRequest request)
    {
        var result = await _mediator.Send(new UpdateTransmissionLineCommand(
            id,
            request.RegionId,
            request.LineCode,
            request.Name,
            request.VoltageKv,
            request.Description,
            request.IsActive));
        return Ok(new ApiResponse(true, "Cập nhật tuyến dây 110kV thành công.", result));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id)
    {
        await _mediator.Send(new DeleteTransmissionLineCommand(id));
        return Ok(new ApiResponse(true, "Đã ngừng hoạt động tuyến dây 110kV (deprecated, dùng PUT/PATCH isActive)."));
    }

    [HttpPut("{id:guid}/towers/reorder")]
    [Authorize(Roles = UserRoles.AdminAndManager)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ReorderTowers(Guid id, [FromBody] ReorderLineTowersRequest request)
    {
        var result = await _mediator.Send(new ReorderLineTowersCommand(id, request.OrderedTowerIds));
        return Ok(new ApiResponse(true, "Cập nhật thứ tự cột trên tuyến thành công.", result));
    }
}

public record CreateTransmissionLineRequest(
    Guid RegionId,
    string LineCode,
    string Name,
    int VoltageKv = 110,
    string? Description = null
);

public record UpdateTransmissionLineRequest(
    Guid RegionId,
    string LineCode,
    string Name,
    int VoltageKv = 110,
    string? Description = null,
    bool IsActive = true
);

public record ReorderLineTowersRequest(IReadOnlyList<Guid>? OrderedTowerIds = null);
